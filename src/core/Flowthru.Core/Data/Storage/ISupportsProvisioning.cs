namespace Flowthru.Data.Storage;

/// <summary>
/// Optional capability of a live store: create what an item needs before it
/// is first written (the namespace it lives in, such as a Postgres schema,
/// and its own table there) when that is missing, and identify and drop the
/// namespace for <c>flowthru clean</c>.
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
/// <strong>Ownership.</strong> When <see cref="Provision"/> creates the
/// namespace it returns the namespace's object ID, as the provider assigns
/// it (a Postgres OID). Core records it in the recorded metadata as an
/// ownership record. <c>flowthru clean</c> drops only a namespace whose
/// record's object ID still matches, through <see cref="DropNamespace"/>,
/// which checks it again.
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
  /// Create what's missing: the namespace, then the item's own container in
  /// it. Never drops, alters or empties anything.
  /// </summary>
  /// <returns>
  /// The namespace's object ID when this call created it
  /// (<see cref="ProvisionResult.CreatedNamespace"/>);
  /// <see cref="ProvisionResult.NothingCreated"/> when it already existed or
  /// the store has no namespace.
  /// </returns>
  FlowIO<ProvisionResult> Provision();

  /// <summary>
  /// The namespace's object ID as the provider reports it now; <c>null</c>
  /// when it doesn't exist or the store has no namespace.
  /// </summary>
  FlowIO<string?> IdentifyNamespace();

  /// <summary>
  /// Drop the namespace and everything in it, only when its object ID is
  /// still <paramref name="expectedObjectId"/>. When it isn't, or the
  /// namespace doesn't exist, fail and drop nothing.
  /// </summary>
  /// <param name="expectedObjectId">The object ID the ownership record holds.</param>
  FlowIO<FlowUnit> DropNamespace(string expectedObjectId);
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

/// <summary>What <see cref="ISupportsProvisioning.Provision"/> created.</summary>
/// <param name="CreatedNamespaceObjectId">
/// The namespace's object ID when the call created it; <c>null</c> when it
/// created no namespace.
/// </param>
public sealed record ProvisionResult(string? CreatedNamespaceObjectId)
{
  /// <summary>The call created no namespace (it may still have created the item's table).</summary>
  public static ProvisionResult NothingCreated { get; } = new((string?)null);

  /// <summary>The call created the namespace, which has <paramref name="objectId"/>.</summary>
  public static ProvisionResult CreatedNamespace(string objectId)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(objectId);
    return new(objectId);
  }
}
