namespace Flowthru.Data.Storage;

/// <summary>
/// What an item's storage can do beyond loading and saving, as data: each
/// slot holds the facet when the storage has it, <c>null</c> otherwise. Core
/// reads it during pre-flight (cache fingerprints, bulk-transfer negotiation,
/// leftover staging cleanup) and metadata providers read it (row counts,
/// storage kind).
/// </summary>
/// <remarks>
/// An item built over an adapter gives <see cref="Of"/> of that adapter. A view
/// gives its origin item's facets. An item with no storage of its own gives
/// <see cref="None"/>.
/// </remarks>
public sealed record StorageFacets
{
  /// <summary>No facets: the storage can only load and save.</summary>
  public static StorageFacets None { get; } = new();

  /// <summary>
  /// A fingerprint of the stored data, so a step reading it can be cached and
  /// a check's pass reused. <c>null</c>: the item can't take part in the cache
  /// plan.
  /// </summary>
  public ISupportsFingerprint? Fingerprint { get; init; }

  /// <summary>
  /// A row count without loading the data (a SQL <c>COUNT(*)</c>, a
  /// directory's file count). <c>null</c>: counting would need a full load.
  /// </summary>
  public IHasEfficientCount? Count { get; init; }

  /// <summary>
  /// The provider-native export channel, so the item can be the source of a
  /// native bulk transfer. Metadata only; no channel is opened until the
  /// transfer runs.
  /// </summary>
  public ISupportsBulkExport? BulkExport { get; init; }

  /// <summary>
  /// The provider-native import channel, so the item can be the target of a
  /// native bulk transfer. <c>null</c> as well when the item can't be written.
  /// </summary>
  public ISupportsBulkImport? BulkImport { get; init; }

  /// <summary>
  /// Removes staging a crashed run left behind (file storage's hidden staging
  /// files). Pre-flight calls it on every output before the run writes.
  /// </summary>
  public ISupportsStagedLeftoverCleanup? LeftoverCleanup { get; init; }

  /// <summary>
  /// Canonical lowercase name of the storage backend (<c>"gql"</c>,
  /// <c>"http"</c>, <c>"database"</c>, <c>"configuration"</c>); <c>null</c>
  /// for the default file-backed case. Metadata providers pick a shape by it.
  /// </summary>
  public string? Kind { get; init; }

  /// <summary>
  /// The facets <paramref name="adapter"/> implements:
  /// <see cref="ISupportsFingerprint"/>, <see cref="IHasEfficientCount"/>,
  /// <see cref="ISupportsBulkExport"/>, <see cref="ISupportsBulkImport"/>,
  /// <see cref="ISupportsStagedLeftoverCleanup"/> and
  /// <see cref="IHasStorageKind"/>.
  /// </summary>
  public static StorageFacets Of(object adapter)
  {
    ArgumentNullException.ThrowIfNull(adapter);
    return new StorageFacets
    {
      Fingerprint = adapter as ISupportsFingerprint,
      Count = adapter as IHasEfficientCount,
      BulkExport = adapter as ISupportsBulkExport,
      BulkImport = adapter as ISupportsBulkImport,
      LeftoverCleanup = adapter as ISupportsStagedLeftoverCleanup,
      Kind = (adapter as IHasStorageKind)?.StorageKind,
    };
  }
}
