using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Flowthru.Data.Schema;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Catalog metadata for one item
/// ([ADR-0016](/src/core/docs/adr/0016-catalog-metadata.md)): the
/// description from the catalog property's <c>/// &lt;summary&gt;</c>, the
/// custom properties from its custom XML doc elements
/// (<c>/// &lt;owner&gt;data-platform&lt;/owner&gt;</c>), and the schema
/// fields with their authoritative definitions.
/// </summary>
/// <param name="Description">The item's <c>&lt;summary&gt;</c> text; <c>null</c> when undocumented.</param>
/// <param name="CustomProperties">Custom doc elements by element name, such as <c>owner</c>.</param>
/// <param name="Fields">The item's row-type fields; empty for non-record row types.</param>
public sealed record ItemMetadata(
  string? Description,
  IReadOnlyDictionary<string, string> CustomProperties,
  IReadOnlyList<FieldMetadata> Fields
)
{
  /// <summary>No description, no custom properties, no fields.</summary>
  public static ItemMetadata Empty { get; } =
    new(null, new Dictionary<string, string>(), Array.Empty<FieldMetadata>());
}

/// <summary>
/// Registry of doc-comment metadata for catalog properties, keyed by catalog
/// type and property name. The catalog source generator registers each
/// documented property from a module initializer;
/// <see cref="CatalogAbstract"/> attaches the registered metadata to the item
/// its property creates.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class CatalogItemMetadata
{
  private static readonly ConcurrentDictionary<(Type, string), ItemMetadata> _registered = new();
  private static readonly ConditionalWeakTable<IItem, ItemMetadata> _attached = new();

  /// <summary>
  /// Records the doc-comment metadata of <paramref name="catalogType"/>'s
  /// <paramref name="propertyName"/>. Called by generated code.
  /// </summary>
  public static void Register(
    Type catalogType,
    string propertyName,
    string? description,
    IReadOnlyDictionary<string, string> customProperties
  )
  {
    _registered[(catalogType, propertyName)] = new ItemMetadata(
      description,
      customProperties,
      Array.Empty<FieldMetadata>()
    );
  }

  /// <summary>
  /// Attaches the metadata registered for <paramref name="catalogType"/>'s
  /// <paramref name="propertyName"/> (or a base catalog's property of that
  /// name) to <paramref name="item"/>.
  /// </summary>
  internal static void AttachRegistered(Type catalogType, string propertyName, IItem item)
  {
    for (var type = catalogType; type is not null; type = type.BaseType)
    {
      if (_registered.TryGetValue((type, propertyName), out var metadata))
      {
        _attached.AddOrUpdate(item, metadata);
        return;
      }
    }
  }

  /// <summary>
  /// The metadata of <paramref name="item"/>: its attached doc-comment
  /// metadata plus the fields of its row type.
  /// </summary>
  internal static ItemMetadata Of(IItem item)
  {
    var documented = _attached.TryGetValue(item, out var metadata) ? metadata : ItemMetadata.Empty;
    return documented with { Fields = SchemaFields.Of(Item.RowTypeOf(item.DataType)) };
  }
}
