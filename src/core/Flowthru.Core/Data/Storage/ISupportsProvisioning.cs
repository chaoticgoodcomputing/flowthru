namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability of a live store: create what an item needs before it
/// is first written (the namespace it lives in, such as a Postgres schema,
/// and its own table there) when that is missing, and identify and drop what
/// it created for <c>flowthru clean</c>.
/// </summary>
/// <remarks>
/// <para>
/// <strong>Provisioning only adds.</strong> Core calls
/// <see cref="Provision"/> before pre-flight on every run that writes, never
/// on a dry run. It creates what's missing and never drops, alters or
/// empties anything, so it is safe to repeat and safe before pre-flight's
/// probes.
/// </para>
/// <para>
/// <strong>Ownership.</strong> <see cref="Provision"/> reports each table it
/// created, and the namespace when it created that, with the object ID the
/// provider gave it (a Postgres OID). Core records each as Flowthru's in the
/// recorded metadata. <c>flowthru clean</c> drops a table only through
/// <see cref="DropTable"/> and a namespace only through
/// <see cref="DropNamespace"/>; both check the object ID again, and neither
/// ever drops anything else: a namespace is dropped only once it is empty.
/// </para>
/// </remarks>
public interface ISupportsProvisioning
{
  /// <summary>
  /// The namespace the item lives in, which <c>flowthru clean</c> can drop;
  /// <c>null</c> when the store has none of its own it can identify (a
  /// SQLite database, a provider without object IDs, a system schema).
  /// Decided from the store's description, with no I/O.
  /// </summary>
  StorageNamespace? Namespace { get; }

  /// <summary>
  /// The table the item writes, as <see cref="Provision"/> would report it
  /// when it creates it; <c>null</c> when the store has none it can identify
  /// (a read-only view, a provider without a table identity). Decided from
  /// the store's description, with no I/O.
  /// </summary>
  StorageTable? Table { get; }

  /// <summary>
  /// Create what's missing: the namespace, then the item's own table in it
  /// (and the tables it needs). Never drops, alters or empties anything.
  /// </summary>
  /// <returns>
  /// What this call created: the namespace's object ID when it created the
  /// namespace, and each table it created with its object ID. A table that
  /// already existed, or one the store can't identify, isn't reported.
  /// </returns>
  FlowIO<ProvisionResult> Provision();

  /// <summary>
  /// The namespace's object ID as the provider reports it now; <c>null</c>
  /// when it doesn't exist or the store has no namespace.
  /// </summary>
  FlowIO<string?> IdentifyNamespace();

  /// <summary>
  /// What the namespace holds now: its tables, keyed as
  /// <see cref="StorageTable.Key"/> keys them, and every other object a
  /// drop without its contents would leave behind (views, sequences of their
  /// own, functions, types). Empty when it doesn't exist or the store has no
  /// namespace.
  /// </summary>
  FlowIO<IReadOnlyList<StorageObject>> ListNamespace();

  /// <summary>
  /// Drop the namespace, only when its object ID is still
  /// <paramref name="expectedObjectId"/> and it is empty. Never drops what
  /// it holds: when it isn't empty, its object ID changed, or it doesn't
  /// exist, fail and drop nothing.
  /// </summary>
  /// <param name="expectedObjectId">The object ID the ownership record holds.</param>
  FlowIO<FlowUnit> DropNamespace(string expectedObjectId);

  /// <summary>
  /// <paramref name="table"/>'s object ID as the provider reports it now;
  /// <c>null</c> when it doesn't exist. Fails when the table isn't one this
  /// store can reach (another database).
  /// </summary>
  /// <param name="table">A table this store reported, from <see cref="Table"/> or <see cref="Provision"/>.</param>
  FlowIO<string?> IdentifyTable(StorageTable table);

  /// <summary>
  /// Drop <paramref name="table"/>, only when its object ID is still
  /// <paramref name="expectedObjectId"/>. Never drops what depends on it:
  /// when another object needs it (a foreign key, a view), its object ID
  /// changed, or it doesn't exist, fail and drop nothing.
  /// </summary>
  /// <param name="table">A table this store reported, from <see cref="Table"/> or <see cref="Provision"/>.</param>
  /// <param name="expectedObjectId">The object ID the ownership record holds.</param>
  FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId);
}

/// <summary>
/// A namespace a store provisions: a Postgres schema, a database.
/// </summary>
/// <param name="Key">
/// Identifies the namespace across stores: the provider, the server and
/// database (never credentials) and the namespace's name. Ownership records
/// are keyed by it.
/// </param>
/// <param name="Display">How messages name it, e.g. <c>schema "staging" on tcp://db:5432/warehouse</c>.</param>
public sealed record StorageNamespace(string Key, string Display)
{
  /// <inheritdoc/>
  public override string ToString() => Display;
}

/// <summary>A table a store provisions, and can identify and drop.</summary>
/// <param name="Key">
/// Identifies the table across stores: the provider, the server and
/// database (never credentials), the schema and the table's name. Ownership
/// records are keyed by it.
/// </param>
/// <param name="Display">How messages name it, e.g. <c>table "staging"."orders" on tcp://db:5432/warehouse</c>.</param>
/// <param name="Schema">The schema it lives in; <c>null</c> for the database's default.</param>
/// <param name="Name">Its name in that schema.</param>
public sealed record StorageTable(string Key, string Display, string? Schema, string Name)
{
  /// <inheritdoc/>
  public override string ToString() => Display;
}

/// <summary>
/// Something a namespace holds (<see cref="ISupportsProvisioning.ListNamespace"/>).
/// </summary>
/// <param name="Key">Its key: a table's <see cref="StorageTable.Key"/>, or a key of the store's own for anything else.</param>
/// <param name="Display">How messages name it, e.g. <c>view "staging"."recent"</c>.</param>
public sealed record StorageObject(string Key, string Display)
{
  /// <inheritdoc/>
  public override string ToString() => Display;
}

/// <summary>A table <see cref="ISupportsProvisioning.Provision"/> created.</summary>
/// <param name="Table">The table.</param>
/// <param name="ObjectId">The provider's object ID for it when it was created.</param>
public sealed record ProvisionedTable(StorageTable Table, string ObjectId);

/// <summary>What <see cref="ISupportsProvisioning.Provision"/> created.</summary>
/// <param name="CreatedNamespaceObjectId">
/// The namespace's object ID when the call created it; <c>null</c> when it
/// created no namespace.
/// </param>
public sealed record ProvisionResult(string? CreatedNamespaceObjectId)
{
  /// <summary>Each table the call created, with its object ID; empty when it created none.</summary>
  public IReadOnlyList<ProvisionedTable> CreatedTables { get; init; } = [];

  /// <summary>The call created nothing.</summary>
  public static ProvisionResult NothingCreated { get; } = new((string?)null);

  /// <summary>The call created the namespace, which has <paramref name="objectId"/>.</summary>
  public static ProvisionResult CreatedNamespace(string objectId)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
    return new(objectId);
  }

  /// <summary>This result, with <paramref name="tables"/> as the tables the call created.</summary>
  public ProvisionResult WithTables(IReadOnlyList<ProvisionedTable> tables)
  {
    ArgumentNullException.ThrowIfNull(tables);
    return this with { CreatedTables = tables };
  }

  /// <summary><c>true</c> when the call created nothing at all.</summary>
  public bool CreatedNothing => CreatedNamespaceObjectId is null && CreatedTables.Count == 0;
}
