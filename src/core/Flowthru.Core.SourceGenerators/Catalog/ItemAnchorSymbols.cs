using Microsoft.CodeAnalysis;

namespace Flowthru.Core.SourceGenerators.Catalog;

/// <summary>
/// Recognises the item-declaration anchors: <c>ItemAnchor&lt;T, TEnv&gt;</c>,
/// the anchor after a capability opt-in
/// (<c>ItemAnchor&lt;T, TEnv, TFormat, TMedium&gt;</c>), and the base that
/// declares their shared chain methods (<c>ItemAnchorBase&lt;T, TEnv, TAnchor&gt;</c>).
/// Every one has the item's container type as its first type argument.
/// </summary>
internal static class ItemAnchorSymbols
{
  private const string Namespace = "Flowthru.Data.Catalog";

  /// <summary><c>true</c> when <paramref name="type"/> is one of the anchors.</summary>
  public static bool IsAnchor(ITypeSymbol? type) =>
    type is INamedTypeSymbol named
    && named.OriginalDefinition is
    {
      Name: "ItemAnchor" or "ItemAnchorBase",
      Arity: 2 or 3 or 4,
    } definition
    && definition.ContainingNamespace?.ToDisplayString() == Namespace;
}
