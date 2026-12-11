using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Conveniences over <see cref="IItem"/>: each reads one slot of the item's
/// <see cref="IItem.StorageFacets"/>, or its catalog metadata.
/// </summary>
public static class ItemExtensions
{
  /// <summary>
  /// The stored data's fingerprint, when the item's storage has one;
  /// otherwise <c>null</c>, and the item can't take part in the cache plan.
  /// The effect fails, rather than throwing, when the fingerprint is
  /// transiently unavailable.
  /// </summary>
  public static FlowIO<string>? TryGetFingerprint(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.Fingerprint?.Fingerprint();
  }

  /// <summary>
  /// The provider-native export channel, when the item can be the source of a
  /// native bulk transfer; otherwise <c>null</c>.
  /// </summary>
  public static ISupportsBulkExport? TryGetBulkExport(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.BulkExport;
  }

  /// <summary>
  /// The provider-native import channel, when the item can be the target of a
  /// native bulk transfer; otherwise <c>null</c>.
  /// </summary>
  public static ISupportsBulkImport? TryGetBulkImport(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.BulkImport;
  }

  /// <summary>
  /// The cleanup for staging a crashed run left behind, when the item's
  /// storage stages through hidden files; otherwise <c>null</c>.
  /// </summary>
  public static ISupportsStagedLeftoverCleanup? TryGetStagedLeftoverCleanup(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.LeftoverCleanup;
  }

  /// <summary>
  /// <c>true</c> when a row count is available without loading the data.
  /// Check it before <see cref="GetCountAsync"/>.
  /// </summary>
  public static bool HasEfficientCount(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.Count is not null;
  }

  /// <summary>
  /// The row count, without loading the data. Fails through the effect when
  /// the item has no efficient count (<see cref="HasEfficientCount"/> is
  /// <c>false</c>).
  /// </summary>
  public static FlowIO<int> GetCountAsync(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.Count is { } counter
      ? counter.GetCountAsync()
      : FlowIO.Fail<int>(
        new Validation.Runtime.RuntimeError.External(
          $"Item[{item.Label}].GetCountAsync",
          new InvalidOperationException(
            $"Item '{item.Label}' has no efficient count: its storage doesn't implement "
              + "IHasEfficientCount. Check HasEfficientCount() before calling GetCountAsync()."
          )
        )
      );
  }

  /// <summary>
  /// Canonical lowercase name of the item's storage backend (<c>"gql"</c>,
  /// <c>"http"</c>, <c>"database"</c>, <c>"configuration"</c>); <c>null</c>
  /// for the default file-backed case.
  /// </summary>
  public static string? StorageKind(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return item.StorageFacets.Kind;
  }

  /// <summary>
  /// Catalog metadata for the item: the description and custom properties
  /// lifted from the catalog property's XML doc comment, and the fields of
  /// the item's row type with their authoritative definitions. An item created
  /// outside a catalog property has no description and no custom properties.
  /// </summary>
  public static ItemMetadata Metadata(this IItem item)
  {
    ArgumentNullException.ThrowIfNull(item);
    return CatalogItemMetadata.Of(item);
  }
}
