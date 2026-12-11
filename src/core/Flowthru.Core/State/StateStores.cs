using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Validation.PreFlight;

namespace Flowthru.State;

/// <summary>
/// What Core asks of a store before it holds Flowthru's state there: that the
/// recorded metadata persists, that the store can hold that state in this
/// host, and that it can hold a state lock. All of it is read from the
/// bindings, with no I/O.
/// </summary>
internal static class StateStores
{
  /// <summary>
  /// Why each of <paramref name="documents"/> can't hold recorded metadata:
  /// FT3033 for an item not declared <c>.Persistent()</c>, FT3034 for a store
  /// that says it can't keep it here (<see cref="ISupportsStateStoreCheck"/>), and FT3031 for a
  /// store that can't hold a state lock. Each document is judged once, by
  /// its first refusal kind found in that order.
  /// </summary>
  public static async Task<IReadOnlyList<PreFlightError>> RefusalsAsync(
    IEnumerable<IItem<RecordedMetadata>> documents,
    CancellationToken cancellationToken
  )
  {
    var refusals = new List<PreFlightError>();
    foreach (var document in documents.Distinct())
    {
      if (!IsPersistent(document))
      {
        refusals.Add(
          new PreFlightError.RecordedMetadataNotPersistent(
            await StoredDocuments
              .LocationOfAsync(document, cancellationToken)
              .ConfigureAwait(false),
            document.Label
          )
        );
        continue;
      }
      var checks = ChecksOf(document);
      if (checks.Count > 0)
      {
        refusals.AddRange(checks);
        continue;
      }
      if (StateLocking.LockOf(document) is null)
        refusals.Add(
          new PreFlightError.StateStoreCannotLock(
            await StoredDocuments.LocationOfAsync(document, cancellationToken).ConfigureAwait(false)
          )
        );
    }
    return refusals.Distinct().ToList();
  }

  /// <summary>
  /// What the store under <paramref name="item"/> says keeps it from holding
  /// Flowthru's state here (<see cref="ISupportsStateStoreCheck"/>); empty
  /// when it can, or can't tell.
  /// </summary>
  public static IReadOnlyList<PreFlightError> ChecksOf<T>(IItem<T> item) =>
    StoreOf(item) is ISupportsStateStoreCheck check
      ? check
        .CheckStateStore()
        .Select(detail => (PreFlightError)new PreFlightError.StateStoreUnusable(item.Label, detail))
        .ToList()
      : [];

  /// <summary>
  /// <c>true</c> when <paramref name="item"/>'s declaration carries the
  /// <c>.Persistent()</c> evidence: declared so in a catalog, or bound
  /// through a recorded-metadata binding overload, whose type demands it.
  /// </summary>
  public static bool IsPersistent<T>(IItem<T> item) =>
    item is IDeclaredItem declared
    && declared.Capabilities.Names.Contains(ItemCapability.Persistent);

  /// <summary>
  /// The store an item's adapter keeps its data in: the adapter's medium when
  /// it reads and writes through one, else the adapter itself.
  /// </summary>
  public static object? StoreOf<T>(IItem<T> item) =>
    item switch
    {
      Item<T> { Storage: IHasStorageMedium { Medium: var medium } } => medium,
      Item<T> { Storage: var storage } => storage,
      _ => null,
    };
}
