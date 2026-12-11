using Flowthru.Data.Schema;

namespace Flowthru.State;

/// <summary>
/// Flowthru's claim on a namespace (a Postgres schema) that
/// <c>flowthru clean</c> may drop: which namespace, the object ID the
/// provider gave it, and who created or adopted it. Kept in the recorded
/// metadata, keyed by <see cref="Flowthru.Data.Storage.StorageNamespace.Key"/>.
/// </summary>
/// <remarks>
/// <c>flowthru clean</c> drops a namespace only when its object ID is still
/// <see cref="ObjectId"/>: a namespace dropped and created again by someone
/// else has a new one, and is never dropped. A namespace with no record is
/// never dropped either.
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
);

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
