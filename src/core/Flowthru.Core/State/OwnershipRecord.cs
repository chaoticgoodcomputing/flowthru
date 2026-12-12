using Flowthru.Data.Schema;

namespace Flowthru.State;

/// <summary>
/// Flowthru's claim on a namespace (a Postgres schema) that
/// <c>flowthru clean</c> may drop once it is empty: which namespace, the
/// object ID the provider gave it, and who created or adopted it. Kept in the
/// recorded metadata, keyed by
/// <see cref="Flowthru.Data.Storage.StorageNamespace.Key"/>.
/// </summary>
/// <remarks>
/// <c>flowthru clean</c> drops a namespace only when its object ID is still
/// <see cref="ObjectId"/> and nothing is left in it once the tables Flowthru
/// owns are dropped: a namespace dropped and created again by someone else
/// has a new object ID, and is never dropped. A namespace with no record is
/// never dropped either. Owning a namespace never makes Flowthru own the
/// tables in it; each table it created has a <see cref="TableOwnershipRecord"/>.
/// </remarks>
/// <param name="Namespace">How messages name the namespace.</param>
/// <param name="ObjectId">The provider's object ID for the namespace when the record was made.</param>
/// <param name="Catalog">The label of the catalog whose item it was provisioned for.</param>
/// <param name="Item">The label of the item it was provisioned for, or adopted through.</param>
/// <param name="Store">The store that provisioned it.</param>
/// <param name="Environment">The catalog's selected environment; <c>null</c> for a single-environment catalog.</param>
/// <param name="Origin">Whether Flowthru created it or a user adopted it.</param>
/// <param name="RecordedAt">When the record was made; saves keep the later of two records.</param>
public sealed record OwnershipRecord(
  string Namespace,
  string ObjectId,
  string Catalog,
  string Item,
  string Store,
  string? Environment,
  OwnershipOrigin Origin,
  DateTimeOffset RecordedAt
)
{
  /// <summary>
  /// <c>true</c> for a namespace Flowthru created before it recorded the
  /// tables it creates (recorded metadata version 3 or older). Its tables
  /// were never recorded, so <c>flowthru clean</c> treats the table of each
  /// declared item living in it as Flowthru's, as long as the namespace's
  /// object ID still matches; every other table in it survives.
  /// </summary>
  public bool TablesUnrecorded { get; init; }
}

/// <summary>How Flowthru came to own a namespace.</summary>
public enum OwnershipOrigin
{
  /// <summary>Provisioning created it, before a run's first write.</summary>
  [SerializedEnum("Created")]
  Created,

  /// <summary><c>flowthru clean adopt</c> claimed a namespace that already existed.</summary>
  [SerializedEnum("Adopted")]
  Adopted,
}

/// <summary>
/// Flowthru's claim on a table it created, which <c>flowthru clean</c> may
/// drop: which table, the object ID the provider gave it, and what it was
/// provisioned for. Kept in the recorded metadata, keyed by
/// <see cref="Flowthru.Data.Storage.StorageTable.Key"/>.
/// </summary>
/// <remarks>
/// Only a table provisioning created is recorded, wherever it lives: a
/// Postgres schema Flowthru created, one it adopted, <c>public</c>, or a
/// SQLite file. <c>flowthru clean</c> drops it only while its object ID is
/// still <see cref="ObjectId"/>. A table nobody recorded is never dropped.
/// </remarks>
/// <param name="Table">How messages name the table.</param>
/// <param name="Schema">The schema it lives in; <c>null</c> for the database's default.</param>
/// <param name="Name">Its name in that schema.</param>
/// <param name="ObjectId">The provider's object ID for the table when it was created.</param>
/// <param name="Catalog">The label of the catalog whose item it was provisioned for.</param>
/// <param name="Item">The label of the item it was provisioned for.</param>
/// <param name="Store">The store that provisioned it.</param>
/// <param name="Environment">The catalog's selected environment; <c>null</c> for a single-environment catalog.</param>
/// <param name="RecordedAt">When the record was made; saves keep the later of two records.</param>
public sealed record TableOwnershipRecord(
  string Table,
  string? Schema,
  string Name,
  string ObjectId,
  string Catalog,
  string Item,
  string Store,
  string? Environment,
  DateTimeOffset RecordedAt
);
