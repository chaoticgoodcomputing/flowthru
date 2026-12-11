using Flowthru.Data.Storage;
using Flowthru.Hosting;

namespace Flowthru.State;

/// <summary>
/// The engine behind <c>flowthru unlock</c>: lists who holds the state lock
/// of each recorded-metadata document, and breaks a lock whose holder is
/// gone.
/// </summary>
/// <remarks>
/// A lock nobody renews frees itself when its lease expires, so breaking one
/// is only for not waiting that long, or for a lock record that can't be
/// read. Breaking a live holder's lock makes it lose its lease: it still
/// saves its state, and reports that it lost the lock (FT4011).
/// </remarks>
public sealed class StateLocks
{
  private readonly IServiceProvider _services;
  private readonly FlowthruServiceBuilder _registry;

  internal StateLocks(IServiceProvider services, FlowthruServiceBuilder registry)
  {
    _services = services;
    _registry = registry;
  }

  private StateLocking Locking =>
    _services.GetService(typeof(StateLocking)) as StateLocking ?? new StateLocking();

  /// <summary>Each recorded-metadata document's lock and who holds it. Writes nothing.</summary>
  public async Task<IReadOnlyList<StateLockStatus>> ListAsync(
    CancellationToken cancellationToken = default
  )
  {
    var statuses = new List<StateLockStatus>();
    foreach (var (location, store) in Stores())
    {
      if (store is null)
      {
        statuses.Add(new StateLockStatus(location, [], null, CanLock: false, Problem: null));
        continue;
      }
      var read = await store.ReadLock().Run(cancellationToken).ConfigureAwait(false);
      if (read is EffResult<StateLockRecord?>.Failure failed)
      {
        statuses.Add(
          new StateLockStatus(
            location,
            [],
            null,
            true,
            $"reading it failed: {failed.Error.Message}"
          )
        );
        continue;
      }
      var content = StateLockContent.Parse(
        ((EffResult<StateLockRecord?>.Success)read).Value,
        out var problem
      );
      statuses.Add(
        new StateLockStatus(location, content?.Holders ?? [], content?.Writer, true, problem)
      );
    }
    return statuses;
  }

  /// <summary>
  /// Remove the holders <paramref name="holderIds"/> names from every
  /// document's lock (with the writer slot, when one of them holds it); with
  /// <paramref name="all"/>, reset every lock record, an unreadable one
  /// included.
  /// </summary>
  /// <returns>Each document's lock after the change, with the holders removed from it.</returns>
  public async Task<IReadOnlyList<StateLockStatus>> BreakAsync(
    IReadOnlyCollection<string> holderIds,
    bool all = false,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(holderIds);
    var ids = holderIds.ToHashSet(StringComparer.Ordinal);
    var statuses = new List<StateLockStatus>();
    foreach (var (location, store) in Stores())
    {
      if (store is null)
      {
        statuses.Add(new StateLockStatus(location, [], null, CanLock: false, Problem: null));
        continue;
      }
      var (removed, failure) = await Locking
        .UpdateAsync<IReadOnlyList<StateLockHolder>>(
          store,
          (content, _) =>
          {
            var breaking = content.Holders.Where(h => all || ids.Contains(h.Id)).ToList();
            var writerBroken = content.Writer is { } w && (all || ids.Contains(w.Id));
            return breaking.Count == 0 && !writerBroken
              ? (null, [])
              : (
                content with
                {
                  Holders = content.Holders.Except(breaking).ToList(),
                  Writer = writerBroken ? null : content.Writer,
                },
                breaking
              );
          },
          cancellationToken,
          resetUnreadable: all
        )
        .ConfigureAwait(false);
      var after = (
        await ListOneAsync(location, store, cancellationToken).ConfigureAwait(false)
      ) with
      {
        Removed = removed ?? [],
      };
      statuses.Add(failure is null ? after : after with { Problem = failure });
    }
    return statuses;
  }

  private async Task<StateLockStatus> ListOneAsync(
    string location,
    ISupportsStateLock store,
    CancellationToken cancellationToken
  )
  {
    var read = await store.ReadLock().Run(cancellationToken).ConfigureAwait(false);
    if (read is EffResult<StateLockRecord?>.Failure failed)
      return new StateLockStatus(location, [], null, true, failed.Error.Message);
    var content = StateLockContent.Parse(
      ((EffResult<StateLockRecord?>.Success)read).Value,
      out var problem
    );
    return new StateLockStatus(location, content?.Holders ?? [], content?.Writer, true, problem);
  }

  private IEnumerable<(string Location, ISupportsStateLock? Store)> Stores()
  {
    var routing =
      RecordedMetadataRouting.Build(_services, _registry.CatalogTypes, declareAll: true)
      ?? throw new InvalidOperationException(
        "No recorded-metadata item is registered. Call services.AddFlowthru(…) first."
      );
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var item in routing.Items)
    {
      var store = StateLocking.LockOf(item);
      var location = store?.LockLocation ?? item.Label;
      if (seen.Add(location))
        yield return (location, store);
    }
  }
}

/// <summary>A recorded-metadata document's state lock, as <c>flowthru unlock</c> shows it.</summary>
/// <param name="Location">Where the lock record lives; the document's label when its store can't hold one.</param>
/// <param name="Holders">Who holds it, live or past their expiry (which the next operation drops).</param>
/// <param name="Writer">The shared holder saving the document now; <c>null</c> when none is.</param>
/// <param name="CanLock"><c>false</c> when the document's store can't hold a lock (FT3031).</param>
/// <param name="Problem">Why the record couldn't be read or written; <c>null</c> when it could.</param>
public sealed record StateLockStatus(
  string Location,
  IReadOnlyList<StateLockHolder> Holders,
  StateLockWriter? Writer,
  bool CanLock,
  string? Problem
)
{
  /// <summary>The holders <see cref="StateLocks.BreakAsync"/> removed; empty otherwise.</summary>
  public IReadOnlyList<StateLockHolder> Removed { get; init; } = [];
}
