using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Validation.PreFlight;

namespace Flowthru.State;

/// <summary>
/// Provisioning for the stores Flowthru keeps its own state in: before an
/// operation that writes state takes its first lock, each recorded-metadata
/// document's store that can provision (<see cref="ISupportsProvisioning"/>)
/// creates what it is missing, such as the table its documents and lock
/// records live in. A namespace or table it created is recorded in that
/// document, so <c>flowthru clean</c> may drop it like any a run created.
/// </summary>
/// <remarks>
/// Only operations that take the state lock provision: a run that isn't a
/// dry run, <c>flowthru check</c>, <c>migrate --apply</c>, <c>clean --apply</c>
/// and <c>clean adopt</c>. Plans and dry runs create nothing. Like any
/// provisioning, it only adds.
/// </remarks>
internal static class StateStoreProvisioning
{
  /// <summary>
  /// What a state store created, and the document it holds: the namespace
  /// (<c>null</c> when it created none) and each table.
  /// </summary>
  internal sealed record Created(
    IItem<RecordedMetadata> Document,
    StorageNamespace? Namespace,
    string? ObjectId,
    string StoreName
  )
  {
    public IReadOnlyList<ProvisionedTable> Tables { get; init; } = [];
  }

  /// <summary>
  /// Provision the store of each of <paramref name="documents"/> once.
  /// Returns the failures (FT3024) and what each store created.
  /// </summary>
  public static async Task<(
    IReadOnlyList<PreFlightError> Failures,
    IReadOnlyList<Created> Created
  )> ProvisionAsync(
    IReadOnlyList<IItem<RecordedMetadata>> documents,
    CancellationToken cancellationToken
  )
  {
    var failures = new List<PreFlightError>();
    var created = new List<Created>();
    var provisioned = new HashSet<ISupportsProvisioning>(ReferenceEqualityComparer.Instance);
    foreach (var document in documents)
    {
      if (ProvisioningOf(document) is not { } store || !provisioned.Add(store))
        continue;
      var outcome = await store.Provision().Run(cancellationToken).ConfigureAwait(false);
      if (outcome is EffResult<ProvisionResult>.Failure failed)
      {
        failures.Add(new PreFlightError.ProvisioningFailed(document.Label, failed.Error.Message));
        continue;
      }
      var result = ((EffResult<ProvisionResult>.Success)outcome).Value;
      var ns = result.CreatedNamespaceObjectId is null ? null : store.Namespace;
      if (ns is not null || result.CreatedTables.Count > 0)
        created.Add(
          new Created(
            document,
            ns,
            ns is null ? null : result.CreatedNamespaceObjectId,
            store.GetType().Name
          )
          {
            Tables = result.CreatedTables,
          }
        );
    }
    return (failures, created);
  }

  /// <summary>
  /// Record each namespace and table in <paramref name="created"/> as Flowthru's, in the
  /// document its store holds, under <paramref name="session"/>'s lock. A
  /// record that can't be written is left for <c>flowthru clean adopt</c>.
  /// </summary>
  public static async Task RecordAsync(
    StateLockSession session,
    IReadOnlyList<Created> created,
    CancellationToken cancellationToken
  )
  {
    if (created.Count == 0)
      return;
    foreach (var namespaceCreated in created)
    {
      var now = session.Clock.GetUtcNow();
      var namespaces = new Dictionary<string, OwnershipChange>(StringComparer.Ordinal);
      if (namespaceCreated is { Namespace: { } ns, ObjectId: { } id })
        namespaces[ns.Key] = new(
          new OwnershipRecord(
            ns.Display,
            id,
            StateCatalogLabel,
            namespaceCreated.Document.Label,
            namespaceCreated.StoreName,
            null,
            OwnershipOrigin.Created,
            now
          ),
          now
        );
      await RecordedMetadataStore
        .SaveOwnershipAsync(
          namespaceCreated.Document,
          namespaces,
          namespaceCreated.Tables.ToDictionary(
            t => t.Table.Key,
            t => new TableOwnershipChange(
              RunProvisioning.TableRecord(
                t,
                StateCatalogLabel,
                namespaceCreated.Document.Label,
                namespaceCreated.StoreName,
                null,
                now
              ),
              now
            ),
            StringComparer.Ordinal
          ),
          StateWriteLock.Holding(session),
          cancellationToken
        )
        .ConfigureAwait(false);
    }
  }

  /// <summary>The catalog an ownership record of a state store's namespace or table names.</summary>
  public const string StateCatalogLabel = "(state)";

  /// <summary>
  /// The provisioning of <paramref name="item"/>'s store: its adapter's, or
  /// its medium's when it reads and writes through one.
  /// </summary>
  public static ISupportsProvisioning? ProvisioningOf<T>(IItem<T> item) =>
    item switch
    {
      Item<T> { Storage: ISupportsProvisioning direct } => direct,
      Item<T> { Storage: IHasStorageMedium { Medium: ISupportsProvisioning medium } } => medium,
      _ => null,
    };
}
