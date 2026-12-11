using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.State;

namespace Flowthru.Caching;

/// <summary>
/// The check results of a run, cached inside each item's
/// <see cref="CacheManifest"/> entry. Decides whether a cached
/// outcome can stand in for running a check, records new outcomes, and holds
/// the run's view of the invalid-item marks, which are durable
/// state: loaded from and saved to the recorded metadata
/// (<see cref="RecordedMetadata"/>), never the cache manifest.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Re-run rules.</strong> A cached outcome stands in for a check only
/// when it passed, was recorded against the check's current
/// <see cref="ItemCheck{T}.DefinitionHash"/> and the item's current
/// fingerprint, and is younger than the check's <c>ttl:</c>. Failures are
/// recorded for reports but always re-evaluated. An item without a
/// fingerprint (<see cref="Data.Storage.ISupportsFingerprint"/>) always re-runs
/// its checks; a resource check, which has no fingerprint, always runs unless
/// it has a <c>ttl:</c>.
/// </para>
/// <para>
/// <strong>Blind spot.</strong> The definition hash covers the label and the
/// condition's source text, not code the condition calls. After editing such
/// code, <c>flowthru check --force</c> (a cache built with <c>force</c>)
/// re-runs everything.
/// </para>
/// <para>
/// <strong>Ambient.</strong> The host opens one per run with <see cref="Use"/>;
/// item loads and saves inside steps read it through <see cref="Current"/>.
/// Outside any scope nothing is cached. FUnit never opens one: item tests
/// always evaluate fresh.
/// </para>
/// <para>
/// <strong>Thread safety.</strong> Steps run in parallel, so every member
/// locks.
/// </para>
/// </remarks>
public sealed class CheckCache
{
  private static readonly AsyncLocal<CheckCache?> Ambient = new();

  private readonly object _gate = new();
  private readonly TimeProvider _clock;
  private readonly Dictionary<string, NodeFingerprint> _items;
  private readonly Dictionary<string, NodeFingerprint> _resources;
  private readonly List<(
    bool Resource,
    string Key,
    string CheckId,
    CheckCacheEntry Entry
  )> _recorded = [];
  private readonly List<(
    string Item,
    string ObservationId,
    ObservationCacheEntry Entry
  )> _observed = [];
  private readonly Dictionary<string, InvalidItemMark> _marks;
  private readonly Dictionary<string, InvalidityChange> _invalidity = new(StringComparer.Ordinal);

  /// <summary>A cache over the check entries of <paramref name="manifest"/>.</summary>
  /// <param name="manifest">
  /// The manifest to start from (<see cref="CacheManifestLoad.TryGetManifest"/>);
  /// one at another schema version counts as empty.
  /// </param>
  /// <param name="clock">The time that ttls count against; the system clock by default.</param>
  /// <param name="force">
  /// Re-run every check (<c>--force</c>); outcomes are still recorded and
  /// invalid marks still honored.
  /// </param>
  public CheckCache(CacheManifest manifest, TimeProvider? clock = null, bool force = false)
    : this(manifest, invalidMarks: null, clock, force) { }

  /// <summary>
  /// A cache over the check entries of <paramref name="manifest"/> that starts
  /// from the invalid marks recorded in <paramref name="invalidMarks"/>.
  /// </summary>
  /// <param name="manifest">
  /// The manifest to start from (<see cref="CacheManifestLoad.TryGetManifest"/>);
  /// one at another schema version counts as empty.
  /// </param>
  /// <param name="invalidMarks">
  /// Each invalid item's mark, by item label, from the recorded metadata of the
  /// catalogs the run uses; <c>null</c> for none.
  /// </param>
  /// <param name="clock">The time that ttls count against; the system clock by default.</param>
  /// <param name="force">
  /// Re-run every check (<c>--force</c>); outcomes are still recorded and
  /// invalid marks still honored.
  /// </param>
  public CheckCache(
    CacheManifest manifest,
    IReadOnlyDictionary<string, InvalidItemMark>? invalidMarks,
    TimeProvider? clock = null,
    bool force = false
  )
  {
    ArgumentNullException.ThrowIfNull(manifest);
    _marks = invalidMarks is null
      ? new Dictionary<string, InvalidItemMark>(StringComparer.Ordinal)
      : new Dictionary<string, InvalidItemMark>(invalidMarks, StringComparer.Ordinal);
    var current = manifest.IsCurrentSchema() ? manifest : CacheManifest.Empty;
    _items = new Dictionary<string, NodeFingerprint>(current.Items, StringComparer.Ordinal);
    _resources = new Dictionary<string, NodeFingerprint>(current.Resources, StringComparer.Ordinal);
    _clock = clock ?? TimeProvider.System;
    Force = force;
  }

  /// <summary>The cache of the run executing on this logical call context, if any.</summary>
  public static CheckCache? Current => Ambient.Value;

  /// <summary>
  /// Make <paramref name="cache"/> the <see cref="Current"/> one; disposing
  /// the result restores the previous one.
  /// </summary>
  public static IDisposable Use(CheckCache? cache)
  {
    var previous = Ambient.Value;
    Ambient.Value = cache;
    return new Restore(previous);
  }

  /// <summary><c>true</c> when no cached outcome is reused (<c>--force</c>).</summary>
  public bool Force { get; }

  /// <summary>
  /// <c>true</c> when a cached pass can stand in for running the check
  /// <paramref name="checkId"/> on <paramref name="itemLabel"/>.
  /// </summary>
  /// <param name="itemLabel">The item's label.</param>
  /// <param name="checkId">The check's id.</param>
  /// <param name="definitionHash">The check's current definition hash.</param>
  /// <param name="itemFingerprint">The item's current fingerprint; <c>null</c> when it has none.</param>
  /// <param name="ttl">The check's <c>ttl:</c>.</param>
  public bool CanReuse(
    string itemLabel,
    string checkId,
    string definitionHash,
    string? itemFingerprint,
    TimeSpan? ttl
  )
  {
    if (Force || itemFingerprint is null)
      return false;
    lock (_gate)
    {
      return _items.TryGetValue(itemLabel, out var item)
        && item.Checks.TryGetValue(checkId, out var entry)
        && entry.ItemFingerprint == itemFingerprint
        && Holds(entry, definitionHash, ttl);
    }
  }

  /// <summary>
  /// <c>true</c> when a cached pass can stand in for running a resource
  /// check: only with a <paramref name="ttl"/>, since a resource has no
  /// fingerprint.
  /// </summary>
  /// <param name="resource">The resource's display name.</param>
  /// <param name="checkId">The check's id.</param>
  /// <param name="definitionHash">The check's current definition hash.</param>
  /// <param name="ttl">The check's <c>ttl:</c>.</param>
  public bool CanReuseResource(
    string resource,
    string checkId,
    string definitionHash,
    TimeSpan? ttl
  )
  {
    if (Force || ttl is null)
      return false;
    lock (_gate)
    {
      return _resources.TryGetValue(resource, out var entry)
        && entry.Checks.TryGetValue(checkId, out var check)
        && Holds(check, definitionHash, ttl);
    }
  }

  private bool Holds(CheckCacheEntry entry, string definitionHash, TimeSpan? ttl) =>
    entry.Outcome == CheckOutcome.Passed
    && entry.DefinitionHash == definitionHash
    && (ttl is not { } t || _clock.GetUtcNow() - entry.RecordedAt < t);

  /// <summary>
  /// Record how the check <paramref name="checkId"/> came out on
  /// <paramref name="itemLabel"/>. A skipped check records nothing.
  /// </summary>
  public void Record(
    string itemLabel,
    string checkId,
    string definitionHash,
    string? itemFingerprint,
    CheckOutcome outcome
  )
  {
    if (outcome == CheckOutcome.Skipped)
      return;
    var entry = new CheckCacheEntry(definitionHash, itemFingerprint, outcome, _clock.GetUtcNow());
    lock (_gate)
    {
      WithCheck(_items, itemLabel, checkId, entry);
      _recorded.Add((false, itemLabel, checkId, entry));
    }
  }

  /// <summary>Record how a resource check came out.</summary>
  public void RecordResource(
    string resource,
    string checkId,
    string definitionHash,
    CheckOutcome outcome
  )
  {
    if (outcome == CheckOutcome.Skipped)
      return;
    var entry = new CheckCacheEntry(definitionHash, null, outcome, _clock.GetUtcNow());
    lock (_gate)
    {
      WithCheck(_resources, resource, checkId, entry);
      _recorded.Add((true, resource, checkId, entry));
    }
  }

  /// <summary>
  /// Record every result of <paramref name="report"/> against
  /// <paramref name="itemFingerprint"/>, taking each check's definition hash
  /// from <paramref name="checks"/>.
  /// </summary>
  internal void Record<T>(ItemReport report, ItemChecks<T> checks, string? itemFingerprint)
  {
    foreach (var result in report.Results)
    {
      if (checks.FirstOrDefault(c => c.Id == result.Id) is { } check)
        Record(report.ItemLabel, check.Id, check.DefinitionHash, itemFingerprint, result.Outcome);
    }
  }

  /// <summary>
  /// The value of observation <paramref name="observationId"/> on
  /// <paramref name="itemLabel"/> recorded against the item's current
  /// fingerprint and the observation's current definition;
  /// <c>null</c> when it must be computed.
  /// </summary>
  public ObservationCacheEntry? ReusableObservation(
    string itemLabel,
    string observationId,
    string definitionHash,
    string? itemFingerprint
  )
  {
    if (Force || itemFingerprint is null)
      return null;
    lock (_gate)
    {
      return
        _items.TryGetValue(itemLabel, out var item)
        && item.Observations.TryGetValue(observationId, out var entry)
        && entry.ItemFingerprint == itemFingerprint
        && entry.DefinitionHash == definitionHash
        ? entry
        : null;
    }
  }

  /// <summary>
  /// Record an observed value of <paramref name="itemLabel"/>, computed at
  /// <paramref name="recordedAt"/> from data with <paramref name="itemFingerprint"/>.
  /// </summary>
  public void RecordObservation(
    string itemLabel,
    string observationId,
    string definitionHash,
    string itemFingerprint,
    string value,
    DateTimeOffset recordedAt
  )
  {
    var entry = new ObservationCacheEntry(definitionHash, itemFingerprint, value, recordedAt);
    lock (_gate)
    {
      WithObservation(_items, itemLabel, observationId, entry);
      _observed.Add((itemLabel, observationId, entry));
    }
  }

  /// <summary>
  /// Replace the mark of <paramref name="itemLabel"/> with
  /// <paramref name="failures"/>: a step rewrote it, and these are the checks
  /// the stored data failed. Readers refuse it until a step rewrites it and
  /// its checks pass (<see cref="ClearInvalid"/>).
  /// </summary>
  /// <param name="itemLabel">The item's label.</param>
  /// <param name="failures">Each failed check, by check id.</param>
  /// <exception cref="ArgumentException"><paramref name="failures"/> is empty.</exception>
  public void MarkInvalid(string itemLabel, IReadOnlyDictionary<string, MarkedFailure> failures)
  {
    ArgumentNullException.ThrowIfNull(failures);
    if (failures.Count == 0)
      throw new ArgumentException(
        "A mark records at least one failed check; a rewrite that passes clears it instead.",
        nameof(failures)
      );
    var now = _clock.GetUtcNow();
    var mark = new InvalidItemMark(
      new Dictionary<string, MarkedFailure>(failures, StringComparer.Ordinal),
      now
    );
    lock (_gate)
    {
      _marks[itemLabel] = mark;
      _invalidity[itemLabel] = new InvalidityChange(mark, now);
    }
  }

  /// <summary>
  /// Add <paramref name="failures"/> to the mark of
  /// <paramref name="itemLabel"/>, marking it invalid if it isn't: checks
  /// failed on its stored data outside a write (<c>flowthru check</c>). Each
  /// replaces the entry its check had; no entry is removed.
  /// </summary>
  /// <param name="itemLabel">The item's label.</param>
  /// <param name="failures">Each failed check, by check id; nothing changes when empty.</param>
  public void AddToMark(string itemLabel, IReadOnlyDictionary<string, MarkedFailure> failures)
  {
    ArgumentNullException.ThrowIfNull(failures);
    if (failures.Count == 0)
      return;
    var now = _clock.GetUtcNow();
    lock (_gate)
    {
      var merged = _marks.TryGetValue(itemLabel, out var prior)
        ? new Dictionary<string, MarkedFailure>(prior.Failures, StringComparer.Ordinal)
        : new Dictionary<string, MarkedFailure>(StringComparer.Ordinal);
      foreach (var (checkId, failure) in failures)
        merged[checkId] = failure;
      var mark = new InvalidItemMark(merged, now);
      _marks[itemLabel] = mark;
      _invalidity[itemLabel] = new InvalidityChange(mark, now);
    }
  }

  /// <summary>
  /// <see cref="MarkInvalid(string, IReadOnlyDictionary{string, MarkedFailure})"/>
  /// with the failed Error checks of <paramref name="report"/>, judged at
  /// <paramref name="timing"/> on data with <paramref name="itemFingerprint"/>.
  /// </summary>
  internal void MarkInvalid(
    string itemLabel,
    ItemReport report,
    CheckAt timing,
    string? itemFingerprint
  ) =>
    MarkInvalid(
      itemLabel,
      InvalidItemMark.FailuresOf(report, timing, itemFingerprint, _clock.GetUtcNow())
    );

  /// <summary>
  /// <see cref="AddToMark(string, IReadOnlyDictionary{string, MarkedFailure})"/>
  /// with the failed Error checks of <paramref name="report"/>, judged at
  /// <paramref name="timing"/> on data with <paramref name="itemFingerprint"/>.
  /// </summary>
  internal void AddToMark(
    string itemLabel,
    ItemReport report,
    CheckAt timing,
    string? itemFingerprint
  ) =>
    AddToMark(
      itemLabel,
      InvalidItemMark.FailuresOf(report, timing, itemFingerprint, _clock.GetUtcNow())
    );

  /// <summary>
  /// The current time on this cache's clock, for entries built outside it.
  /// </summary>
  internal DateTimeOffset Now => _clock.GetUtcNow();

  /// <summary>Why <paramref name="itemLabel"/> is invalid; <c>null</c> when it's valid.</summary>
  public InvalidItemMark? InvalidMark(string itemLabel)
  {
    lock (_gate)
    {
      return _marks.TryGetValue(itemLabel, out var mark) ? mark : null;
    }
  }

  /// <summary>
  /// Clear the invalid mark of <paramref name="itemLabel"/>: a step rewrote
  /// it and its checks passed. Nothing else clears a mark.
  /// </summary>
  public void ClearInvalid(string itemLabel)
  {
    lock (_gate)
    {
      _marks.Remove(itemLabel);
      _invalidity[itemLabel] = new InvalidityChange(null, _clock.GetUtcNow());
    }
  }

  /// <summary>
  /// Each invalid mark this cache set or cleared, by item label, for the
  /// recorded metadata (<see cref="RecordedMetadataStore.SaveAsync"/>).
  /// </summary>
  public IReadOnlyDictionary<string, InvalidityChange> InvalidityChanges()
  {
    lock (_gate)
    {
      return new Dictionary<string, InvalidityChange>(_invalidity, StringComparer.Ordinal);
    }
  }

  /// <summary>
  /// <paramref name="onDisk"/> with what this cache recorded merged in: each
  /// check entry and observation last-write-wins by its timestamp, so
  /// concurrent runs keep each other's disjoint results. An older
  /// <paramref name="onDisk"/> counts as empty.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="onDisk"/> is at a newer schema version than this Flowthru
  /// understands: what it holds would be lost.
  /// </exception>
  public CacheManifest ApplyTo(CacheManifest onDisk)
  {
    ArgumentNullException.ThrowIfNull(onDisk);
    if (onDisk.SchemaVersion > CacheManifestSchema.CurrentVersion)
      throw new ArgumentException(
        $"The manifest is at schema version {onDisk.SchemaVersion}, newer than the "
          + $"version {CacheManifestSchema.CurrentVersion} this Flowthru understands; "
          + "merging into it would drop what it holds.",
        nameof(onDisk)
      );
    var current = onDisk.IsCurrentSchema() ? onDisk : CacheManifest.Empty;
    var items = new Dictionary<string, NodeFingerprint>(current.Items, StringComparer.Ordinal);
    var resources = new Dictionary<string, NodeFingerprint>(
      current.Resources,
      StringComparer.Ordinal
    );
    lock (_gate)
    {
      foreach (var (isResource, key, checkId, entry) in _recorded)
      {
        var target = isResource ? resources : items;
        var existing = EntryOf(target, key);
        if (
          !existing.Checks.TryGetValue(checkId, out var prior)
          || entry.RecordedAt >= prior.RecordedAt
        )
          WithCheck(target, key, checkId, entry);
      }
      foreach (var (key, observationId, entry) in _observed)
      {
        var existing = EntryOf(items, key);
        if (
          !existing.Observations.TryGetValue(observationId, out var prior)
          || entry.RecordedAt >= prior.RecordedAt
        )
          WithObservation(items, key, observationId, entry);
      }
    }
    return current with
    {
      SchemaVersion = CacheManifestSchema.CurrentVersion,
      Items = items,
      Resources = resources,
    };
  }

  /// <summary>
  /// Merge what this cache recorded into the stored manifest (re-loaded just
  /// before saving, like <see cref="CacheManifestStore.UpsertEntriesAsync"/>).
  /// A failed save is not fatal: at worst the checks run again next time. A
  /// refused manifest (<see cref="CacheManifestLoad"/>) is left as it is.
  /// Invalid marks aren't cache: they're saved to the recorded metadata
  /// (<see cref="InvalidityChanges"/>).
  /// </summary>
  /// <returns>
  /// The save's error when the write failed; <c>null</c> when it was saved, or
  /// when there was nothing to save or the stored manifest is refused.
  /// </returns>
  public async Task<RuntimeError?> SaveAsync(
    IItem<CacheManifest> item,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(item);
    lock (_gate)
    {
      if (_recorded.Count == 0 && _observed.Count == 0)
        return null;
    }
    return await CacheManifestStore
      .WritingAsync(
        item,
        async () =>
        {
          var load = await CacheManifestStore
            .LoadAsync(item, cancellationToken)
            .ConfigureAwait(false);
          if (!load.TryGetManifest(out var onDisk))
            return null;
          return
            await item.Save(ApplyTo(onDisk)).Run(cancellationToken).ConfigureAwait(false)
              is EffResult<FlowUnit>.Failure failure
            ? failure.Error
            : null;
        },
        cancellationToken
      )
      .ConfigureAwait(false);
  }

  private static NodeFingerprint EntryOf(Dictionary<string, NodeFingerprint> entries, string key) =>
    entries.TryGetValue(key, out var existing)
      ? existing
      : new NodeFingerprint(string.Empty, DateTimeOffset.MinValue);

  private static void WithCheck(
    Dictionary<string, NodeFingerprint> entries,
    string key,
    string checkId,
    CheckCacheEntry entry
  )
  {
    var existing = EntryOf(entries, key);
    var checks = new Dictionary<string, CheckCacheEntry>(existing.Checks, StringComparer.Ordinal)
    {
      [checkId] = entry,
    };
    entries[key] = existing with { Checks = checks };
  }

  private static void WithObservation(
    Dictionary<string, NodeFingerprint> entries,
    string key,
    string observationId,
    ObservationCacheEntry entry
  )
  {
    var existing = EntryOf(entries, key);
    var observations = new Dictionary<string, ObservationCacheEntry>(
      existing.Observations,
      StringComparer.Ordinal
    )
    {
      [observationId] = entry,
    };
    entries[key] = existing with { Observations = observations };
  }

  private sealed class Restore(CheckCache? previous) : IDisposable
  {
    public void Dispose() => Ambient.Value = previous;
  }
}
