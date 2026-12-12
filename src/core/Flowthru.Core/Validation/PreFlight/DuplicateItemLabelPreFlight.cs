using Flowthru.Data.Catalog;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that every item label names one item across
/// the registered catalogs. Labels key the dependency graph, configuration
/// overrides and recorded state, so two declarations sharing one would be
/// merged into a single node that only one of them describes.
/// </summary>
/// <remarks>
/// Every item property of each registered catalog is read, so items no flow
/// uses count too. An environment catalog declares its items for the
/// selected environment only, so a label chosen per environment counts once,
/// as the selected one. Two properties that return the same item (an alias)
/// are one declaration.
/// </remarks>
internal static class DuplicateItemLabelPreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.DuplicateLabel"/> per label that more than
  /// one item of the catalogs <paramref name="catalogTypes"/> names, listing
  /// every <c>Catalog.Property</c> that declares it.
  /// </summary>
  public static IReadOnlyList<PreFlightError> Check(
    IServiceProvider services,
    IEnumerable<Type> catalogTypes
  )
  {
    var declarations = CatalogDeclarations.Read(services, catalogTypes);
    return declarations
      .GroupBy(d => d.Label, StringComparer.Ordinal)
      .Select(g => Distinct(g))
      .Where(g => g.Count > 1)
      .Select(g =>
        (PreFlightError)
          new PreFlightError.DuplicateLabel(g[0].Label, PreFlightError.DuplicateLabel.ItemScope)
          {
            Declarations = g.Select(d => d.Where).ToArray(),
          }
      )
      .ToList();
  }

  /// <summary>
  /// <paramref name="declarations"/> with aliases folded: a property that
  /// returns an item another property already returned is the same declaration.
  /// </summary>
  private static List<CatalogDeclarations.Declaration> Distinct(
    IEnumerable<CatalogDeclarations.Declaration> declarations
  )
  {
    var kept = new List<CatalogDeclarations.Declaration>();
    foreach (var declaration in declarations)
    {
      if (declaration.Item is not null && kept.Any(k => ReferenceEquals(k.Item, declaration.Item)))
        continue;
      kept.Add(declaration);
    }
    return kept;
  }
}
