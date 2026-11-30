using System.Linq;
using Microsoft.CodeAnalysis;

namespace Flowthru.FUnit.SourceGenerators;

/// <summary>
/// The format-versus-schema rule a fixture attribute declares with
/// <c>[FixtureHolds(shapes, schemaInterfaces…)]</c> (ADR 0015). Each format
/// extension contributes its rule by declaring it on its own attribute, so
/// FUnit's analyzer needs no knowledge of any format.
/// </summary>
internal static class FixtureRule
{
  private const string FixtureHoldsFullName = "Flowthru.Data.Catalog.FixtureHoldsAttribute";

  // Flowthru.Data.Catalog.FixtureShapes
  private const int Rows = 1;
  private const int Value = 2;

  /// <summary>
  /// Why <paramref name="fixture"/> can't hold an item of
  /// <paramref name="itemType"/>, or <c>null</c> when it can, or when the
  /// attribute declares no rule.
  /// </summary>
  internal static string? Violation(INamedTypeSymbol fixture, ITypeSymbol? itemType)
  {
    if (itemType is null)
      return null;
    var rule = fixture
      .GetAttributes()
      .FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == FixtureHoldsFullName);
    if (rule is null || rule.ConstructorArguments.Length == 0)
      return null;
    if (rule.ConstructorArguments[0].Value is not int shapes)
      return null;

    var row = RowType(itemType);
    if (row is not null && (shapes & Rows) == 0)
      return $"it holds a single value, and the item holds rows of {row.Name}";
    if (row is null && (shapes & Value) == 0)
      return $"it holds rows, and the item holds a single {itemType.Name}";

    var schema = row ?? itemType;
    var required =
      rule.ConstructorArguments.Length > 1
      && rule.ConstructorArguments[1].Kind == TypedConstantKind.Array
        ? rule.ConstructorArguments[1].Values.Select(v => v.Value).OfType<INamedTypeSymbol>()
        : Enumerable.Empty<INamedTypeSymbol>();
    var missing = required.FirstOrDefault(i =>
      !SymbolEqualityComparer.Default.Equals(schema, i)
      && !schema.AllInterfaces.Contains(i, SymbolEqualityComparer.Default)
    );
    if (missing is null)
      return null;
    var requirement =
      rule.NamedArguments.FirstOrDefault(a => a.Key == "Requirement").Value.Value as string;
    return requirement is null
      ? $"{schema.Name} doesn't implement {missing.Name}"
      : $"{schema.Name} isn't {requirement}";
  }

  private static ITypeSymbol? RowType(ITypeSymbol type) =>
    type
      is INamedTypeSymbol
      {
        OriginalDefinition.SpecialType: SpecialType.System_Collections_Generic_IEnumerable_T,
      } enumerable
      ? enumerable.TypeArguments[0]
      : null;
}
