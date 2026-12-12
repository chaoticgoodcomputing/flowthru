using System.Collections.Concurrent;
using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Validation.PreFlight;

namespace Flowthru.State;

/// <summary>
/// The state lock's record, as Core writes it into a store's lock record
/// (<see cref="ISupportsStateLock"/>). It describes live operations only, so
/// it is never migrated: a newer one is refused until its holders finish.
/// </summary>
/// <param name="SchemaVersion">The record's shape version.</param>
/// <param name="Holders">Who holds the lock; an entry past its expiry no longer counts.</param>
/// <param name="Writer">The shared holder saving the document now; <c>null</c> when none is.</param>
internal sealed record StateLockContent(
  int SchemaVersion,
  IReadOnlyList<StateLockHolder> Holders,
  StateLockWriter? Writer
)
{
  public const int CurrentVersion = 1;

  public static StateLockContent Empty { get; } = new(CurrentVersion, [], null);

  private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

  public string Serialize() => JsonSerializer.Serialize(this, Options);

  /// <summary>
  /// The record held in <paramref name="record"/>; <c>null</c> with
  /// <paramref name="problem"/> saying why when it can't be read.
  /// </summary>
  public static StateLockContent? Parse(StateLockRecord? record, out string? problem)
  {
    problem = null;
    if (record is null || string.IsNullOrWhiteSpace(record.Content))
      return Empty;
    try
    {
      var content = JsonSerializer.Deserialize<StateLockContent>(record.Content, Options);
      if (content is null)
        problem = "the lock record is empty JSON";
      else if (content.SchemaVersion > CurrentVersion)
        problem =
          $"the lock record is at version {content.SchemaVersion}, written by a newer Flowthru "
          + $"(this one reads version {CurrentVersion}). Let that version's operations "
          + "finish, or reset the lock with `flowthru unlock --all --apply`.";
      else
        return content with { Holders = content.Holders ?? [] };
    }
    catch (JsonException ex)
    {
      problem =
        $"the lock record isn't valid JSON ({ex.Message.TrimEnd('.')}). Reset it with "
        + "`flowthru unlock --all --apply`.";
    }
    return null;
  }

  /// <summary>The holders whose lease hasn't lapsed at <paramref name="now"/>.</summary>
  public List<StateLockHolder> LiveAt(DateTimeOffset now) =>
    Holders.Where(h => h.ExpiresAt > now).ToList();

  /// <summary>The writer slot at <paramref name="now"/>, when its holder is live and it hasn't lapsed.</summary>
  public StateLockWriter? WriterAt(DateTimeOffset now, IReadOnlyList<StateLockHolder> live) =>
    Writer is { } writer && writer.ExpiresAt > now && live.Any(h => h.Id == writer.Id)
      ? writer
      : null;
}

/// <summary>What trying to take one state lock found.</summary>
internal abstract record StateLockAttempt
{
  private StateLockAttempt() { }

  /// <summary>Taken (or already held by this holder).</summary>
  public sealed record Taken : StateLockAttempt;

  /// <summary>Held by <paramref name="Holders"/>, which this holder can't share it with.</summary>
  public sealed record Held(IReadOnlyList<StateLockHolder> Holders) : StateLockAttempt;

  /// <summary>The lock couldn't be read or written: <paramref name="Detail"/> says why.</summary>
  public sealed record Failed(string Detail) : StateLockAttempt;
}

/// <summary>What acquiring the state locks of several documents came to.</summary>
internal abstract record StateLockAcquisition
{
  private StateLockAcquisition() { }

  /// <summary>Every lock is held, for as long as <paramref name="Session"/> lives.</summary>
  public sealed record Acquired(StateLockSession Session) : StateLockAcquisition;

  /// <summary>No lock is held: <paramref name="Errors"/> say why.</summary>
  public sealed record Refused(IReadOnlyList<PreFlightError> Errors) : StateLockAcquisition;
}

/// <summary>
/// Core's state-lock protocol over the stores' lock records: shared and
/// exclusive holders with leases, a writer slot for shared holders' saves,
/// renewal, release, and breaking.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Modes.</strong> Runs hold a document's lock shared;
/// <c>flowthru check</c>, <c>migrate --apply</c> and <c>clean</c> hold it
/// exclusively. A shared holder's save takes the writer slot, so the
/// document's re-load, merge and write is atomic between runs.
/// </para>
/// <para>
/// <strong>Leases.</strong> Each holder's entry expires <see cref="Lease"/>
/// after it was last renewed; a live holder renews it every
/// <see cref="Renewal"/>. An entry past its expiry is dropped by the next
/// operation that writes the record, so a process that died blocks the
/// document for at most one lease.
/// </para>
/// <para>
/// <strong>Stores that ignore conditional writes.</strong> The first time a
/// lock record is taken, it is probed: a write expecting a version the record
/// isn't at, and a create over the record that exists, must both change
/// nothing. A store that lets either through (an S3-compatible store that
/// ignores <c>If-Match</c> or <c>If-None-Match</c>) is refused (FT3040). The
/// probe writes back only the content it read, so it leaves nothing behind.
/// It can't show that a store applies the condition atomically under
/// concurrent writers; the laws kit tests that.
/// </para>
/// <para>
/// <strong>Saved alongside.</strong> The cache manifest is saved by
/// re-loading, merging and writing too. Its store's lock record is held
/// shared by every operation that saves it, whatever the operation's mode,
/// and each save takes its writer slot. It never refuses an operation; when
/// it can't be taken, the cache is saved without it, since a lost cache
/// entry costs only a re-run.
/// </para>
/// <para>
/// <strong>No deadlock.</strong> Several documents are taken in
/// <see cref="ISupportsStateLock.LockLocation"/> order, all or nothing: an
/// operation that finds one held lets go of those it took before it waits.
/// </para>
/// </remarks>
internal sealed class StateLocking
{
  public static readonly TimeSpan DefaultLease = TimeSpan.FromSeconds(30);
  public static readonly TimeSpan DefaultRenewal = TimeSpan.FromSeconds(10);
  public static readonly TimeSpan DefaultPoll = TimeSpan.FromSeconds(1);

  private const int ContentionAttempts = 64;

  private readonly ConcurrentDictionary<string, string?> _probed = new(StringComparer.Ordinal);

  /// <param name="clock">The clock leases are stamped and judged by.</param>
  /// <param name="lease">How long an entry lasts unrenewed; 30 seconds by default.</param>
  /// <param name="renewal">How often a holder renews; a third of the lease by default.</param>
  /// <param name="poll">How often a waiting operation tries again.</param>
  public StateLocking(
    TimeProvider? clock = null,
    TimeSpan? lease = null,
    TimeSpan? renewal = null,
    TimeSpan? poll = null
  )
  {
    Clock = clock ?? TimeProvider.System;
    Lease = lease ?? DefaultLease;
    Renewal = renewal ?? (lease is { } l ? l / 3 : DefaultRenewal);
    Poll = poll ?? DefaultPoll;
  }

  public TimeProvider Clock { get; }

  public TimeSpan Lease { get; }

  public TimeSpan Renewal { get; }

  public TimeSpan Poll { get; }

  /// <summary>
  /// The lock record of <paramref name="item"/>'s store; <c>null</c> when its
  /// store can't hold one.
  /// </summary>
  public static ISupportsStateLock? LockOf<T>(IItem<T>? item) =>
    item switch
    {
      Item<T> { Storage: ISupportsStateLock direct } => direct,
      Item<T> { Storage: IHasStorageMedium { Medium: ISupportsStateLock medium } } => medium,
      _ => null,
    };

  /// <summary>
  /// Take the lock of every one of <paramref name="documents"/> in
  /// <paramref name="mode"/>, waiting up to <paramref name="wait"/> while
  /// another operation holds one.
  /// </summary>
  /// <remarks>
  /// Every operation that takes the lock writes state, so this is also where
  /// a document whose store can't hold it is refused (FT3033, a store's own
  /// refusal, FT3031), and where a store that provisions
  /// (<see cref="ISupportsProvisioning"/>) creates what it is missing, such as
  /// the table it keeps documents and lock records in, before the first lock
  /// record is written. A namespace it created is recorded in the document
  /// once the lock is held, so <c>flowthru clean</c> may drop it.
  /// </remarks>
  /// <param name="documents">The recorded-metadata documents to lock.</param>
  /// <param name="mode">Shared for a run, exclusive for check, migrate and clean.</param>
  /// <param name="operation">What the operation is, as holders are named.</param>
  /// <param name="wait">How long to wait while another operation holds a lock.</param>
  /// <param name="cancellationToken">Cancellation.</param>
  /// <param name="savedAlongside">
  /// The lock records of other documents the operation saves by re-loading,
  /// merging and writing (the cache manifest's): held shared whatever
  /// <paramref name="mode"/> is, so each save takes their writer slot. One
  /// that can't be taken is left out, and refuses nothing.
  /// </param>
  public async Task<StateLockAcquisition> AcquireAsync(
    IEnumerable<IItem<RecordedMetadata>> documents,
    StateLockMode mode,
    string operation,
    TimeSpan wait,
    CancellationToken cancellationToken,
    IEnumerable<ISupportsStateLock>? savedAlongside = null
  )
  {
    var all = documents.Distinct().ToList();
    var errors = await StateStores.RefusalsAsync(all, cancellationToken).ConfigureAwait(false);
    if (errors.Count > 0)
      return new StateLockAcquisition.Refused(errors);
    var stores = new Dictionary<string, ISupportsStateLock>(StringComparer.Ordinal);
    foreach (var document in all)
      stores.TryAdd(LockOf(document)!.LockLocation, LockOf(document)!);
    var (provisioningFailures, created) = await StateStoreProvisioning
      .ProvisionAsync(all, cancellationToken)
      .ConfigureAwait(false);
    if (provisioningFailures.Count > 0)
      return new StateLockAcquisition.Refused(provisioningFailures);

    var ordered = stores.OrderBy(s => s.Key, StringComparer.Ordinal).Select(s => s.Value).ToList();
    var id = Guid.NewGuid().ToString("N")[..12];
    var started = Clock.GetUtcNow();
    // Whatever this holder has written into a lock record is taken back if
    // acquiring throws (cancellation included) before the session that
    // would release it exists; once it does, disposing it releases them.
    var taken = new List<ISupportsStateLock>();
    IReadOnlyList<ISupportsStateLock> alongside = [];
    StateLockSession? session = null;
    try
    {
      while (true)
      {
        taken.Clear();
        (ISupportsStateLock Store, IReadOnlyList<StateLockHolder> Holders)? blocked = null;
        foreach (var store in ordered)
        {
          var attempt = await TryTakeAsync(store, id, mode, operation, cancellationToken)
            .ConfigureAwait(false);
          if (attempt is StateLockAttempt.Taken)
          {
            taken.Add(store);
            continue;
          }
          await ReleaseAllAsync(taken, id).ConfigureAwait(false);
          taken.Clear();
          if (attempt is StateLockAttempt.Failed failed)
            return new StateLockAcquisition.Refused(
              [new PreFlightError.StateLockFailed(store.LockLocation, failed.Detail)]
            );
          blocked = (store, ((StateLockAttempt.Held)attempt).Holders);
          break;
        }
        if (blocked is null)
        {
          foreach (var store in ordered)
          {
            if (await ProbeAsync(store, cancellationToken).ConfigureAwait(false) is { } ignored)
            {
              await ReleaseAllAsync(ordered, id).ConfigureAwait(false);
              taken.Clear();
              return new StateLockAcquisition.Refused(
                [new PreFlightError.StateLockUnsafe(store.LockLocation, ignored)]
              );
            }
          }
          alongside = await TakeAlongsideAsync(
              savedAlongside,
              stores.Keys,
              id,
              operation,
              cancellationToken
            )
            .ConfigureAwait(false);
          session = new StateLockSession(this, id, mode, ordered, alongside, cancellationToken);
          await StateStoreProvisioning
            .RecordAsync(session, created, cancellationToken)
            .ConfigureAwait(false);
          var acquired = new StateLockAcquisition.Acquired(session);
          session = null;
          taken.Clear();
          return acquired;
        }

        var waited = Clock.GetUtcNow() - started;
        if (waited >= wait)
          return new StateLockAcquisition.Refused(
            [
              new PreFlightError.StateLocked(
                blocked.Value.Store.LockLocation,
                blocked.Value.Holders,
                wait > TimeSpan.Zero ? waited : TimeSpan.Zero
              ),
            ]
          );
        var remaining = wait - waited;
        await Task.Delay(remaining < Poll ? remaining : Poll, Clock, cancellationToken)
          .ConfigureAwait(false);
      }
    }
    catch
    {
      if (session is not null)
        await session.DisposeAsync().ConfigureAwait(false);
      else
        await ReleaseAllAsync([.. taken, .. alongside], id).ConfigureAwait(false);
      throw;
    }
  }

  /// <summary>
  /// <see cref="AcquireAsync"/>, for an operation that can't go ahead
  /// without the locks: the session, or a <see cref="PreFlightFailedException"/>
  /// with why they weren't taken.
  /// </summary>
  public async Task<StateLockSession> HoldAsync(
    IEnumerable<IItem<RecordedMetadata>> documents,
    StateLockMode mode,
    string operation,
    TimeSpan wait,
    CancellationToken cancellationToken,
    IEnumerable<ISupportsStateLock>? savedAlongside = null
  ) =>
    await AcquireAsync(documents, mode, operation, wait, cancellationToken, savedAlongside)
      .ConfigureAwait(false) switch
    {
      StateLockAcquisition.Acquired acquired => acquired.Session,
      StateLockAcquisition.Refused refused => throw new PreFlightFailedException(refused.Errors),
      _ => throw new InvalidOperationException("Unreachable: StateLockAcquisition is a closed sum"),
    };

  /// <summary>
  /// Take each of <paramref name="candidates"/> shared, leaving out those
  /// already among <paramref name="locked"/>, and those that can't be taken
  /// or ignore conditional writes.
  /// </summary>
  private async Task<IReadOnlyList<ISupportsStateLock>> TakeAlongsideAsync(
    IEnumerable<ISupportsStateLock>? candidates,
    IEnumerable<string> locked,
    string id,
    string operation,
    CancellationToken cancellationToken
  )
  {
    var taken = new List<ISupportsStateLock>();
    if (candidates is null)
      return taken;
    var seen = new HashSet<string>(locked, StringComparer.Ordinal);
    foreach (var store in candidates)
    {
      if (!seen.Add(store.LockLocation))
        continue;
      try
      {
        var attempt = await TryTakeAsync(
            store,
            id,
            StateLockMode.Shared,
            operation,
            cancellationToken
          )
          .ConfigureAwait(false);
        if (attempt is not StateLockAttempt.Taken)
          continue;
        if (await ProbeAsync(store, cancellationToken).ConfigureAwait(false) is not null)
        {
          await ReleaseAllAsync([store], id).ConfigureAwait(false);
          continue;
        }
        taken.Add(store);
      }
      catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
      {
        // Saved without it, as before there was one: the cache is rebuildable.
      }
      catch (OperationCanceledException)
      {
        await ReleaseAllAsync([.. taken, store], id).ConfigureAwait(false);
        throw;
      }
    }
    return taken;
  }

  /// <summary>A version no lock record is ever at.</summary>
  internal const string ProbeVersion = "flowthru-probe-never";

  /// <summary>
  /// Whether <paramref name="store"/> ignores a conditional write's
  /// precondition: <c>null</c> when it honors both, else which one it
  /// ignored, as the end of a sentence. Probed once per lock location, on a
  /// record this holder has just written (so it exists); only the content
  /// just read is written back.
  /// </summary>
  internal async Task<string?> ProbeAsync(
    ISupportsStateLock store,
    CancellationToken cancellationToken
  )
  {
    if (_probed.TryGetValue(store.LockLocation, out var known))
      return known;
    var read = await store.ReadLock().Run(cancellationToken).ConfigureAwait(false);
    if (read is not EffResult<StateLockRecord?>.Success { Value: { } record })
      return null;
    string? ignored = null;
    if (
      await store
        .WriteLock(record.Content, ProbeVersion)
        .Run(cancellationToken)
        .ConfigureAwait(false)
      is EffResult<bool>.Success { Value: true }
    )
      ignored =
        "wrote the lock record although it wasn't at the version the write expected (it ignored "
        + "an `If-Match` precondition)";
    else if (
      await store.WriteLock(record.Content, null).Run(cancellationToken).ConfigureAwait(false)
      is EffResult<bool>.Success { Value: true }
    )
      ignored =
        "created the lock record over one that exists (it ignored an `If-None-Match: *` "
        + "precondition)";
    _probed[store.LockLocation] = ignored;
    return ignored;
  }

  private async Task<StateLockAttempt> TryTakeAsync(
    ISupportsStateLock store,
    string id,
    StateLockMode mode,
    string operation,
    CancellationToken cancellationToken
  )
  {
    for (var attempt = 0; attempt < ContentionAttempts; attempt++)
    {
      var read = await store.ReadLock().Run(cancellationToken).ConfigureAwait(false);
      if (read is EffResult<StateLockRecord?>.Failure readFailed)
        return new StateLockAttempt.Failed(
          $"reading it failed: {readFailed.Error.Message.TrimEnd('.')}."
        );
      var record = ((EffResult<StateLockRecord?>.Success)read).Value;
      if (StateLockContent.Parse(record, out var problem) is not { } content)
        return new StateLockAttempt.Failed(problem!);

      var now = Clock.GetUtcNow();
      var live = content.LiveAt(now);
      if (live.Any(h => h.Id == id))
        return new StateLockAttempt.Taken();
      var conflicting =
        mode == StateLockMode.Exclusive
          ? live
          : live.Where(h => h.Mode == StateLockMode.Exclusive).ToList();
      if (conflicting.Count > 0)
        return new StateLockAttempt.Held(conflicting);

      var holder = new StateLockHolder(
        id,
        mode,
        operation,
        Environment.MachineName,
        Environment.ProcessId,
        now,
        now + Lease
      );
      var next = content with
      {
        SchemaVersion = StateLockContent.CurrentVersion,
        Holders = [.. live, holder],
        Writer = content.WriterAt(now, live),
      };
      var written = await store
        .WriteLock(next.Serialize(), record?.Version)
        .Run(cancellationToken)
        .ConfigureAwait(false);
      switch (written)
      {
        case EffResult<bool>.Failure writeFailed:
          return new StateLockAttempt.Failed(
            $"writing it failed: {writeFailed.Error.Message.TrimEnd('.')}."
          );
        case EffResult<bool>.Success { Value: true }:
          return new StateLockAttempt.Taken();
      }
      await Jitter(cancellationToken).ConfigureAwait(false);
    }
    return new StateLockAttempt.Failed(
      "too many other operations were writing it at once; try again."
    );
  }

  /// <summary>
  /// Apply <paramref name="change"/> to the record of <paramref name="store"/>
  /// until it is written over the version it read, or
  /// <paramref name="change"/> returns <c>null</c> (nothing to write).
  /// </summary>
  /// <returns>
  /// What <paramref name="change"/> made of the record last read; the
  /// failure's detail when the record couldn't be read or written.
  /// </returns>
  internal async Task<(T? Outcome, string? Failure)> UpdateAsync<T>(
    ISupportsStateLock store,
    Func<StateLockContent, DateTimeOffset, (StateLockContent? Next, T Outcome)> change,
    CancellationToken cancellationToken,
    bool resetUnreadable = false
  )
  {
    for (var attempt = 0; attempt < ContentionAttempts; attempt++)
    {
      var read = await store.ReadLock().Run(cancellationToken).ConfigureAwait(false);
      if (read is EffResult<StateLockRecord?>.Failure readFailed)
        return (default, $"reading it failed: {readFailed.Error.Message.TrimEnd('.')}.");
      var record = ((EffResult<StateLockRecord?>.Success)read).Value;
      var content = StateLockContent.Parse(record, out var problem);
      if (content is null && !resetUnreadable)
        return (default, problem);
      var (next, outcome) = change(content ?? StateLockContent.Empty, Clock.GetUtcNow());
      if (next is null && content is not null)
        return (outcome, null);
      var written = await store
        .WriteLock((next ?? StateLockContent.Empty).Serialize(), record?.Version)
        .Run(cancellationToken)
        .ConfigureAwait(false);
      switch (written)
      {
        case EffResult<bool>.Failure writeFailed:
          return (default, $"writing it failed: {writeFailed.Error.Message.TrimEnd('.')}.");
        case EffResult<bool>.Success { Value: true }:
          return (outcome, null);
      }
      await Jitter(cancellationToken).ConfigureAwait(false);
    }
    return (default, "too many other operations were writing it at once.");
  }

  /// <summary>Remove holder <paramref name="id"/> (and its writer slot) from each store. Best effort.</summary>
  internal async Task ReleaseAllAsync(IEnumerable<ISupportsStateLock> stores, string id)
  {
    foreach (var store in stores)
    {
      try
      {
        await UpdateAsync<bool>(
            store,
            (content, _) =>
              content.Holders.Any(h => h.Id == id) || content.Writer?.Id == id
                ? (
                  content with
                  {
                    Holders = content.Holders.Where(h => h.Id != id).ToList(),
                    Writer = content.Writer?.Id == id ? null : content.Writer,
                  },
                  true
                )
                : (null, false),
            CancellationToken.None
          )
          .ConfigureAwait(false);
      }
      catch (Exception ex) when (ex is not OutOfMemoryException)
      {
        // Releasing is best effort: an entry left behind expires with its lease.
      }
    }
  }

  /// <summary>
  /// A short random pause on <see cref="Clock"/> before trying a contended
  /// lock record again, so writers that collided don't collide again in step.
  /// </summary>
  internal Task Jitter(CancellationToken cancellationToken) =>
    Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 40)), Clock, cancellationToken);
}
