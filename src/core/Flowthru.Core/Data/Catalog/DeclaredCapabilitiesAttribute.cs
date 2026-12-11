using System.ComponentModel;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The capability opt-ins one catalog item's declaration chains
/// (<c>.Streamable()</c>, <c>.Staged()</c>, …), written on the catalog's
/// assembly by Flowthru's source generator. Analyzers in another project read
/// it to judge views such as <c>.AsStream()</c> on an item they can't see the
/// source of.
/// </summary>
/// <remarks>
/// Generated code only: a catalog never writes it. An item with no opt-ins
/// gets the attribute with an empty list, so "declared without opt-ins" and
/// "declaration unknown" stay different.
/// </remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class DeclaredCapabilitiesAttribute(
  Type catalog,
  string property,
  params string[] capabilities
) : Attribute
{
  /// <summary>The catalog type that declares the item.</summary>
  public Type Catalog { get; } = catalog;

  /// <summary>The catalog property the item is declared on.</summary>
  public string Property { get; } = property;

  /// <summary>
  /// The opt-ins the declaration chains, as <see cref="ItemCapability"/> names.
  /// </summary>
  public IReadOnlyList<string> Capabilities { get; } = capabilities;
}
