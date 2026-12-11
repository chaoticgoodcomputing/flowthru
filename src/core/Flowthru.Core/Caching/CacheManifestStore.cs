using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.State;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.Caching;

/// <summary>
/// Load + upsert helpers for the framework-managed
/// <see cref="IItem{T}"/> over <see cref="CacheManifest"/>. Bridges
/// pre-flight and post-run paths in <c>FlowthruService</c> without
/// scattering raw <c>FlowIO</c> handling across the host.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Schema mismatch.</strong> A manifest at an older schema
/// version is discarded: every cacheable step re-records on the first
/// run after a schema bump. One at a newer version, or one that can't
/// be read, is refused (<see cref="CacheManifestLoad"/>), and neither
/// save path writes over it. Nor does either write over a version 3
/// manifest still holding invalid-item marks, which wait for
/// <c>flowthru migrate</c>.
/// </para>
/// <para>
/// <strong>Concurrent runs.</strong>
/// <see cref="UpsertEntriesAsync"/> re-loads the on-disk manifest at
/// save time and merges per-entry by greater
/// <see cref="NodeFingerprint.RecordedAt"/> before writing. Two
/// concurrent processes recording disjoint steps both have their
/// writes preserved; overlapping writes resolve to the later
/// timestamp. No file-locking required.
/// </para>
/// </remarks>
public static class CacheManifestStore
{
  /// <summary>
  /// Load the manifest and say what was found: missing, current, older
  /// (discarded), holding invalid marks (waits for <c>flowthru migrate</c>),
  /// newer or unreadable (both refused). Never throws on a storage or parse
  /// failure; that's <see cref="CacheManifestLoad.Unreadable"/>.
  /// </summary>
  /// <param name="item">The manifest item.</param>
  /// <param name="cancellationToken">Cancellation.</param>
  public static async Task<CacheManifestLoad> LoadAsync(
    IItem<CacheManifest> item,
    CancellationToken cancellationToken = default
  )
  {
    if (item is null)
      throw new ArgumentNullException(nameof(item));

    var existsResult = await item.Exists().Run(cancellationToken).ConfigureAwait(false);
    switch (existsResult)
    {
      case EffResult<bool>.Success { Value: false }:
        return new CacheManifestLoad.Missing();
      case EffResult<bool>.Failure existsFailed:
        return new CacheManifestLoad.Unreadable(
          $"its storage couldn't be reached: {existsFailed.Error.Message}",
          await StoredDocuments.LocationOfAsync(item, cancellationToken).ConfigureAwait(false)
        );
    }

    var loadResult = await item.Load().Run(cancellationToken).ConfigureAwait(false);
    if (loadResult is EffResult<CacheManifest>.Failure loadFailed)
    {
      var location = await StoredDocuments
        .LocationOfAsync(item, cancellationToken)
        .ConfigureAwait(false);
      // A newer Flowthru may have changed the shape this one binds; its raw
      // JSON still says which version it is, and "newer" is the better answer.
      return
        await StoredDocuments.ReadRawAsync(item, cancellationToken).ConfigureAwait(false)
          is RawRead.Read raw
        && StoredDocuments.VersionOf(raw.Document) is var rawVersion
        && rawVersion > CacheManifestSchema.CurrentVersion
        ? new CacheManifestLoad.Newer(rawVersion, location)
        : new CacheManifestLoad.Unreadable(loadFailed.Error.Message, location);
    }
    var manifest = ((EffResult<CacheManifest>.Success)loadResult).Value;
    var version = manifest?.SchemaVersion ?? 0;
    return version switch
    {
      CacheManifestSchema.CurrentVersion => new CacheManifestLoad.Current(manifest!),
      > CacheManifestSchema.CurrentVersion => new CacheManifestLoad.Newer(
        version,
        await StoredDocuments.LocationOfAsync(item, cancellationToken).ConfigureAwait(false)
      ),
      CacheManifestSchema.LastVersionWithInvalidMarks => await OlderWithMarksAsync(
          item,
          version,
          cancellationToken
        )
        .ConfigureAwait(false),
      >= 1 => new CacheManifestLoad.Older(version),
      _ => new CacheManifestLoad.Unreadable(
        "it has no schema version",
        await StoredDocuments.LocationOfAsync(item, cancellationToken).ConfigureAwait(false)
      ),
    };
  }

  /// <summary>
  /// A version 3 manifest: discarded like any older cache unless its raw JSON
  /// holds invalid-item marks. One whose raw JSON can't be read is kept, since
  /// it may hold some.
  /// </summary>
  private static async Task<CacheManifestLoad> OlderWithMarksAsync(
    IItem<CacheManifest> item,
    int version,
    CancellationToken cancellationToken
  )
  {
    var raw = await StoredDocuments.ReadRawAsync(item, cancellationToken).ConfigureAwait(false);
    var marks = raw switch
    {
      RawRead.Read read => CacheManifestUpgrader.InvalidMarksOf(read.Document).Count,
      RawRead.Missing => 0,
      RawRead.Failed => -1,
    };
    return marks == 0
      ? new CacheManifestLoad.Older(version)
      : new CacheManifestLoad.HoldsInvalidMarks(
        version,
        Math.Max(marks, 0),
        await StoredDocuments.LocationOfAsync(item, cancellationToken).ConfigureAwait(false)
      );
  }

  /// <summary>
  /// The pre-flight error a manifest a run can't use fails it with;
  /// <c>null</c> when <paramref name="load"/> is one a run can start from.
  /// </summary>
  internal static PreFlightError? RefusalOf(CacheManifestLoad load) =>
    load switch
    {
      CacheManifestLoad.Missing or CacheManifestLoad.Current or CacheManifestLoad.Older => null,
      CacheManifestLoad.HoldsInvalidMarks marks => new PreFlightError.StateNeedsMigration(
        "cache manifest",
        marks.Location,
        marks.FoundVersion,
        CacheManifestSchema.CurrentVersion
      ),
      CacheManifestLoad.Newer newer => new PreFlightError.CacheManifestRefused(
        newer.Location,
        newer.FoundVersion,
        "It was written by a newer Flowthru: run that version, or upgrade this one."
      ),
      CacheManifestLoad.Unreadable unreadable => new PreFlightError.CacheManifestRefused(
        unreadable.Location,
        null,
        $"Reading it failed: {unreadable.Detail.TrimEnd('.')}."
      ),
      _ => throw new InvalidOperationException("Unreachable: CacheManifestLoad is a closed sum"),
    };

  /// <summary>
  /// Upsert <paramref name="newStepEntries"/> and <paramref name="newItemEntries"/> into the on-disk manifest
  /// with last-write-wins per <see cref="NodeFingerprint.RecordedAt"/>.
  /// Re-loads the manifest immediately before saving so concurrent
  /// runs never drop disjoint entries. Writes nothing over a refused
  /// manifest (<see cref="CacheManifestLoad"/>).
  /// </summary>
  /// <param name="item">The framework-registered manifest item.</param>
  /// <param name="newStepEntries">
  /// New step label → fingerprint pairs to record. Timestamps are stamped
  /// at <paramref name="recordedAt"/>; callers typically pass
  /// <see cref="DateTimeOffset.UtcNow"/>.
  /// </param>
  /// <param name="newItemEntries">New item label → fingerprint pairs to record, stamped the same way.</param>
  /// <param name="recordedAt">Timestamp to apply to every new entry.</param>
  /// <param name="cancellationToken">Cancellation.</param>
  /// <returns>
  /// The save's error when the write failed; <c>null</c> when it was saved, or
  /// when there was nothing to save or the stored manifest is refused.
  /// </returns>
  public static async Task<RuntimeError?> UpsertEntriesAsync(
    IItem<CacheManifest> item,
    IReadOnlyDictionary<string, string> newStepEntries,
    IReadOnlyDictionary<string, string> newItemEntries,
    DateTimeOffset recordedAt,
    CancellationToken cancellationToken = default
  )
  {
    if (item is null)
      throw new ArgumentNullException(nameof(item));
    if (newStepEntries is null)
      throw new ArgumentNullException(nameof(newStepEntries));
    if (newItemEntries is null)
      throw new ArgumentNullException(nameof(newItemEntries));
    if (newStepEntries.Count == 0 && newItemEntries.Count == 0)
      return null;

    return await WritingAsync(
        item,
        () =>
          UpsertUnderSlotAsync(item, newStepEntries, newItemEntries, recordedAt, cancellationToken),
        cancellationToken
      )
      .ConfigureAwait(false);
  }

  /// <summary>
  /// Run <paramref name="save"/>, a re-load, merge and write of
  /// <paramref name="item"/>, under its store's writer slot when the
  /// operation in this async flow holds the state lock, so concurrent runs
  /// never lose each other's cache entries.
  /// </summary>
  internal static Task<RuntimeError?> WritingAsync(
    IItem<CacheManifest> item,
    Func<Task<RuntimeError?>> save,
    CancellationToken cancellationToken
  ) =>
    StateLockSession.Current is { } session
      ? session.WritingAsync(item, save, cancellationToken)
      : save();

  private static async Task<RuntimeError?> UpsertUnderSlotAsync(
    IItem<CacheManifest> item,
    IReadOnlyDictionary<string, string> newStepEntries,
    IReadOnlyDictionary<string, string> newItemEntries,
    DateTimeOffset recordedAt,
    CancellationToken cancellationToken
  )
  {
    var load = await LoadAsync(item, cancellationToken).ConfigureAwait(false);
    if (!load.TryGetManifest(out var current))
      return null;
    var mergedSteps = MergeWithLww(current.Steps, newStepEntries, recordedAt);
    var mergedItems = MergeWithLww(current.Items, newItemEntries, recordedAt);

    // Built from the loaded manifest, so what this method doesn't merge
    // (resource-check outcomes, any later field) is carried forward.
    var updated = current with
    {
      SchemaVersion = CacheManifestSchema.CurrentVersion,
      Steps = mergedSteps,
      Items = mergedItems,
    };
    // Save failures are non-fatal — the run already succeeded; a missed
    // cache write is at worst a redundant rerun next time. The caller says so.
    return
      await item.Save(updated).Run(cancellationToken).ConfigureAwait(false)
        is EffResult<FlowUnit>.Failure failure
      ? failure.Error
      : null;
  }

  /// <summary>
  /// Per-entry last-write-wins merge: each incoming pair replaces the
  /// existing entry iff its timestamp is greater (or no entry exists).
  /// Disjoint keys from the existing dict are preserved unchanged.
  /// </summary>
  private static Dictionary<string, NodeFingerprint> MergeWithLww(
    IReadOnlyDictionary<string, NodeFingerprint> existing,
    IReadOnlyDictionary<string, string> incoming,
    DateTimeOffset recordedAt
  )
  {
    var merged = new Dictionary<string, NodeFingerprint>(existing, StringComparer.Ordinal);
    foreach (var (label, value) in incoming)
    {
      if (!merged.TryGetValue(label, out var prior))
      {
        merged[label] = new NodeFingerprint(value, recordedAt);
      }
      else if (recordedAt > prior.RecordedAt)
      {
        // The fingerprint moves on; the item's check entries are merged
        // separately (CheckCache.ApplyTo) and kept here.
        merged[label] = prior with
        {
          Value = value,
          RecordedAt = recordedAt,
        };
      }
    }
    return merged;
  }

  /// <summary>
  /// Walk <paramref name="flow"/> in topological order, computing the
  /// post-run per-step composite fingerprint and per-item leaf
  /// fingerprint for every eligible node touched by the run. Returns
  /// two maps — one for <c>manifest.Steps</c>, one for
  /// <c>manifest.Items</c> — that the caller passes to
  /// <see cref="UpsertEntriesAsync"/>.
  /// </summary>
  /// <remarks>
  /// <para>
  /// This is the post-run twin of
  /// <see cref="CachePlanBuilder.BuildAsync"/>: same eligibility rules,
  /// same composite derivation (Phase 8: input <em>item</em>
  /// fingerprints, not parent step composites), but no manifest
  /// comparison and no output-existence check — every item touched by
  /// the run has its current fingerprint read fresh from disk.
  /// </para>
  /// <para>
  /// Only entries for steps that appear in
  /// <paramref name="succeededStepLabels"/> are surfaced; failed or
  /// skipped steps contribute nothing. Items consumed by succeeded
  /// steps are also captured (and any output of a succeeded step), so
  /// the manifest fully describes the post-run node state.
  /// </para>
  /// </remarks>
  public static async Task<PostRunFingerprints> ComputePostRunFingerprintsAsync(
    BuiltFlow flow,
    IReadOnlySet<string> succeededStepLabels,
    IServiceProfileProvider? profiles = null,
    CancellationToken cancellationToken = default
  )
  {
    if (flow is null)
      throw new ArgumentNullException(nameof(flow));
    if (succeededStepLabels is null)
      throw new ArgumentNullException(nameof(succeededStepLabels));

    var serviceProfiles = profiles ?? new DefaultServiceProfileProvider();

    var producerByItemLabel = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var step in flow.Steps)
    {
      foreach (var output in step.Outputs)
      {
        producerByItemLabel[output.Label] = step.Label;
      }
    }

    var stepComposites = new Dictionary<string, string>(StringComparer.Ordinal);
    var itemFingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
    var ineligibleStepLabels = new HashSet<string>(StringComparer.Ordinal);
    var itemFingerprintCache = new Dictionary<string, string?>(StringComparer.Ordinal);

    async Task<string?> FingerprintOnce(IItem item)
    {
      if (itemFingerprintCache.TryGetValue(item.Label, out var cached))
        return cached;
      var fp = await TryReadFingerprintAsync(item, cancellationToken).ConfigureAwait(false);
      itemFingerprintCache[item.Label] = fp;
      if (fp is not null)
        itemFingerprints[item.Label] = fp;
      return fp;
    }

    foreach (var step in flow.Steps)
    {
      cancellationToken.ThrowIfCancellationRequested();

      // Eligibility mirrors CachePlanBuilder: a step-declared opt-out
      // wins outright, and a dep is cache-neutral when it's
      // CacheNeutral or its profile declares AffectsOutputs=false.
      if (
        step.DeclaredUncacheableReason is not null
        || step.CodeVersion is null
        || step.ServiceDependencies.Any(r =>
          r is not ServiceDependency.CacheNeutral && serviceProfiles.Resolve(r).AffectsOutputs
        )
      )
      {
        ineligibleStepLabels.Add(step.Label);
        continue;
      }

      var inputContributions = new List<(string Label, string Value)>(step.Inputs.Count);
      var blocked = false;

      foreach (var input in step.Inputs)
      {
        // Cascade rule: if a parent step is ineligible and we don't
        // already have a fingerprint for the item, treat the step as
        // ineligible. The item-fingerprint path handles every other
        // case uniformly.
        var fp = await FingerprintOnce(input).ConfigureAwait(false);
        if (fp is null)
        {
          blocked = true;
          break;
        }
        if (
          producerByItemLabel.TryGetValue(input.Label, out var parentLabel)
          && ineligibleStepLabels.Contains(parentLabel)
        )
        {
          blocked = true;
          break;
        }
        inputContributions.Add((input.Label, fp));
      }

      if (blocked)
      {
        ineligibleStepLabels.Add(step.Label);
        continue;
      }

      stepComposites[step.Label] = CachePlanBuilder.ComposeStepFingerprint(
        step.CodeVersion!,
        inputContributions,
        step.DeclaredCacheIdentity
      );

      // Also fingerprint outputs — fresh on disk now that the step ran.
      foreach (var output in step.Outputs)
      {
        await FingerprintOnce(output).ConfigureAwait(false);
      }
    }

    var stepResult = new Dictionary<string, string>(StringComparer.Ordinal);
    foreach (var (label, composite) in stepComposites)
    {
      if (succeededStepLabels.Contains(label))
        stepResult[label] = composite;
    }
    return new PostRunFingerprints(stepResult, itemFingerprints);
  }

  /// <summary>
  /// Result shape for
  /// <see cref="ComputePostRunFingerprintsAsync"/>: per-step composite
  /// hashes plus per-item leaf fingerprints, both keyed by label and
  /// ready to pass into <see cref="UpsertEntriesAsync"/>.
  /// </summary>
  public sealed record PostRunFingerprints(
    IReadOnlyDictionary<string, string> Steps,
    IReadOnlyDictionary<string, string> Items
  );

  private static async Task<string?> TryReadFingerprintAsync(
    IItem input,
    CancellationToken cancellationToken
  )
  {
    var fingerprintIO = input.TryGetFingerprint();
    if (fingerprintIO is null)
      return null;
    var result = await fingerprintIO.Run(cancellationToken).ConfigureAwait(false);
    return result switch
    {
      EffResult<string>.Success ok => ok.Value,
      EffResult<string>.Failure => null,
    };
  }
}
