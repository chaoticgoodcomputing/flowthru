using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.State;

/// <summary>
/// The state locks one operation holds, from acquiring them until it is
/// disposed: it renews their leases in the background, gives a shared
/// holder's saves the writer slot, and releases every lock when disposed.
/// </summary>
/// <remarks>
/// While in use (<see cref="Use"/>), every recorded-metadata and cache
/// manifest save in the operation's async flow goes through
/// <see cref="WritingAsync"/>. The stores saved alongside the recorded
/// metadata (the cache manifest's) are held shared whatever the session's
/// mode, so their saves always take the writer slot; an entry of this holder
/// missing from one of them is put back rather than counted as lost, since
/// nothing there excludes anyone.
/// </remarks>
internal sealed class StateLockSession : IAsyncDisposable
{
  private static readonly AsyncLocal<StateLockSession?> s_current = new();

  private readonly StateLocking _locking;
  private readonly IReadOnlyList<ISupportsStateLock> _stores;
  private readonly HashSet<string> _locations;
  private readonly HashSet<string> _alongside;
  private readonly CancellationTokenSource _stop;
  private readonly Task _renewing;
  private RuntimeError.StateLockLost? _lost;
  private int _disposed;

  internal StateLockSession(
    StateLocking locking,
    string id,
    StateLockMode mode,
    IReadOnlyList<ISupportsStateLock> stores,
    IReadOnlyList<ISupportsStateLock> alongside,
    CancellationToken cancellationToken
  )
  {
    _locking = locking;
    Id = id;
    Mode = mode;
    _stores = [.. stores, .. alongside];
    _locations = _stores.Select(s => s.LockLocation).ToHashSet(StringComparer.Ordinal);
    _alongside = alongside.Select(s => s.LockLocation).ToHashSet(StringComparer.Ordinal);
    _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    _renewing = Task.Run(() => RenewAsync(_stop.Token));
  }

  /// <summary>The session in use in this async flow; <c>null</c> when none is.</summary>
  public static StateLockSession? Current => s_current.Value;

  /// <summary>The holder id this operation holds its locks under.</summary>
  public string Id { get; }

  /// <summary>Shared or exclusive.</summary>
  public StateLockMode Mode { get; }

  /// <summary>
  /// How the operation lost a lock it held; <c>null</c> while it holds them
  /// all.
  /// </summary>
  public RuntimeError.StateLockLost? Lost => Volatile.Read(ref _lost);

  /// <summary>Make this the session saves in this async flow go through, until disposed.</summary>
  public IDisposable Use()
  {
    var prior = s_current.Value;
    s_current.Value = this;
    return new Restore(prior);
  }

  /// <summary>
  /// Run <paramref name="save"/>, the re-load, merge and write of
  /// <paramref name="document"/>, holding the document's writer slot when
  /// this session holds its lock shared.
  /// </summary>
  public async Task<T> WritingAsync<TDocument, T>(
    IItem<TDocument> document,
    Func<Task<T>> save,
    CancellationToken cancellationToken
  )
  {
    if (
      StateLocking.LockOf(document) is not { } store
      || !_locations.Contains(store.LockLocation)
      || (Mode == StateLockMode.Exclusive && !_alongside.Contains(store.LockLocation))
    )
      return await save().ConfigureAwait(false);

    var holding = await TakeWriterAsync(store, cancellationToken).ConfigureAwait(false);
    try
    {
      return await save().ConfigureAwait(false);
    }
    finally
    {
      if (holding)
        await _locking
          .UpdateAsync<bool>(
            store,
            (content, _) =>
              content.Writer?.Id == Id
                ? (content with { Writer = null }, true)
                : ((StateLockContent?)null, false),
            CancellationToken.None
          )
          .ConfigureAwait(false);
    }
  }

  private async Task<bool> TakeWriterAsync(
    ISupportsStateLock store,
    CancellationToken cancellationToken
  )
  {
    while (true)
    {
      var (outcome, failure) = await _locking
        .UpdateAsync<WriterOutcome>(
          store,
          (content, now) =>
          {
            // An entry of this holder's still in the record, even past its
            // expiry, means nobody took over: it is renewed here. Where the
            // record excludes no one, a missing entry is put back.
            if (
              (content.Holders.FirstOrDefault(h => h.Id == Id) ?? Restored(store, now))
              is not { } mine
            )
              return (null, WriterOutcome.Lost);
            var live = content.LiveAt(now).Where(h => h.Id != Id).ToList();
            live.Add(mine with { ExpiresAt = now + _locking.Lease });
            if (content.WriterAt(now, live) is { } writer && writer.Id != Id)
              return (null, WriterOutcome.Busy);
            return (
              content with
              {
                Holders = live,
                Writer = new StateLockWriter(Id, now + _locking.Lease),
              },
              WriterOutcome.Taken
            );
          },
          cancellationToken
        )
        .ConfigureAwait(false);
      switch (outcome)
      {
        case WriterOutcome.Taken:
          return true;
        case WriterOutcome.Lost:
          MarkLost(
            store,
            "its lease lapsed before the run saved its state, and another operation took over."
          );
          return false;
        case WriterOutcome.Busy:
          await Task.Delay(Random.Shared.Next(50, 250), cancellationToken).ConfigureAwait(false);
          continue;
        default:
          // The lock record couldn't be read or written: save anyway, as an
          // unlocked run would, since a lost invalid mark is worse.
          MarkLost(store, $"taking its writer slot failed: {failure}");
          return false;
      }
    }
  }

  private enum WriterOutcome
  {
    Failed,
    Taken,
    Busy,
    Lost,
  }

  private async Task RenewAsync(CancellationToken stop)
  {
    try
    {
      while (!stop.IsCancellationRequested)
      {
        await Task.Delay(_locking.Renewal, _locking.Clock, stop).ConfigureAwait(false);
        foreach (var store in _stores)
        {
          var (found, _) = await _locking
            .UpdateAsync<bool?>(
              store,
              (content, now) =>
              {
                if (
                  (content.Holders.FirstOrDefault(h => h.Id == Id) ?? Restored(store, now))
                  is not { } mine
                )
                  return (null, false);
                var renewed = mine with { ExpiresAt = now + _locking.Lease };
                // A save in progress keeps its writer slot as long as the
                // holder lives, or a save that outlives a lease would let
                // another run's save in mid-write.
                return (
                  content with
                  {
                    Holders = [.. content.Holders.Where(h => h.Id != Id), renewed],
                    Writer =
                      content.Writer?.Id == Id
                        ? content.Writer with
                        {
                          ExpiresAt = now + _locking.Lease,
                        }
                        : content.Writer,
                  },
                  true
                );
              },
              stop
            )
            .ConfigureAwait(false);
          // A renewal that couldn't read or write the record is tried again
          // next time; only a record without this holder means it was lost.
          if (found == false)
            MarkLost(
              store,
              "its lease lapsed before it was renewed and another operation took over, or "
                + "`flowthru unlock` broke it."
            );
        }
      }
    }
    catch (OperationCanceledException) { }
  }

  /// <summary>
  /// Read every lock this session holds, and record it as lost
  /// (<see cref="Lost"/>) when this holder is no longer in it. An operation
  /// calls this before it reports, since a lock broken after the last renewal
  /// or save would otherwise go unnoticed.
  /// </summary>
  public async Task VerifyAsync(CancellationToken cancellationToken)
  {
    foreach (var store in _stores.Where(s => !_alongside.Contains(s.LockLocation)))
    {
      var (found, _) = await _locking
        .UpdateAsync<bool?>(
          store,
          (content, _) => (null, content.Holders.Any(h => h.Id == Id)),
          cancellationToken
        )
        .ConfigureAwait(false);
      if (found == false)
        MarkLost(
          store,
          "its lease lapsed and another operation took over, or `flowthru unlock` broke it, "
            + "while it ran."
        );
    }
  }

  /// <summary>
  /// The time before which no other live holder of this session's locks
  /// wrote anything, less one lease for the clocks to differ by: staging
  /// written before it belongs to no running operation that holds these
  /// locks, so a sweep may remove it. <see cref="DateTimeOffset.MinValue"/>
  /// (remove nothing) when a lock record can't be read.
  /// </summary>
  /// <remarks>
  /// Every holder writes only after it took its lock, so staging last written
  /// before the earliest live holder's <see cref="StateLockHolder.AcquiredAt"/>
  /// is no live holder's. An operation that joins after this read writes after
  /// it too, so the cutoff never reaches its staging either.
  /// </remarks>
  public async Task<DateTimeOffset> SweepCutoffAsync(CancellationToken cancellationToken)
  {
    var earliest = _locking.Clock.GetUtcNow();
    foreach (var store in _stores)
    {
      var (others, failure) = await _locking
        .UpdateAsync<IReadOnlyList<StateLockHolder>>(
          store,
          (content, now) => (null, content.LiveAt(now).Where(h => h.Id != Id).ToList()),
          cancellationToken
        )
        .ConfigureAwait(false);
      if (failure is not null || others is null)
        return DateTimeOffset.MinValue;
      foreach (var holder in others)
      {
        if (holder.AcquiredAt < earliest)
          earliest = holder.AcquiredAt;
      }
    }
    return earliest - _locking.Lease;
  }

  /// <summary>
  /// This holder's entry, to put back into the record of
  /// <paramref name="store"/> when it is held only alongside; <c>null</c>
  /// otherwise.
  /// </summary>
  private StateLockHolder? Restored(ISupportsStateLock store, DateTimeOffset now) =>
    _alongside.Contains(store.LockLocation)
      ? new StateLockHolder(
        Id,
        StateLockMode.Shared,
        "save",
        Environment.MachineName,
        Environment.ProcessId,
        now,
        now + _locking.Lease
      )
      : null;

  private void MarkLost(ISupportsStateLock store, string detail) =>
    Interlocked.CompareExchange(
      ref _lost,
      new RuntimeError.StateLockLost(store.LockLocation, detail),
      null
    );

  /// <summary>Stop renewing and release every lock this session holds.</summary>
  public async ValueTask DisposeAsync()
  {
    if (Interlocked.Exchange(ref _disposed, 1) == 1)
      return;
    await _stop.CancelAsync().ConfigureAwait(false);
    try
    {
      await _renewing.ConfigureAwait(false);
    }
    catch (OperationCanceledException) { }
    await _locking.ReleaseAllAsync(_stores, Id).ConfigureAwait(false);
    _stop.Dispose();
  }

  private sealed class Restore(StateLockSession? prior) : IDisposable
  {
    public void Dispose() => s_current.Value = prior;
  }
}
