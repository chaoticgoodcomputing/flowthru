using System.Reflection;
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
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(catalogTypes);
    var declarations = new List<Declaration>();
    foreach (var type in catalogTypes.Distinct())
    {
      if (services.GetService(type) is not { } catalog)
        continue;
      var catalogLabel = (catalog as CatalogAbstract)?.CatalogLabel ?? type.Name;
      foreach (var property in ItemProperties(catalog.GetType()))
      {
        if (Read(catalog, property) is { } declared)
          declarations.Add(
            new Declaration(declared.Label, $"{catalogLabel}.{property.Name}", declared.Item)
          );
      }
    }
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

  private sealed record Declaration(string Label, string Where, IItem? Item);

  /// <summary>
  /// <paramref name="declarations"/> with aliases folded: a property that
  /// returns an item another property already returned is the same declaration.
  /// </summary>
  private static List<Declaration> Distinct(IEnumerable<Declaration> declarations)
  {
    var kept = new List<Declaration>();
    foreach (var declaration in declarations)
    {
      if (
        declaration.Item is not null
        && kept.Any(k => ReferenceEquals(k.Item, declaration.Item))
      )
        continue;
      kept.Add(declaration);
    }
    return kept;
  }

  private static IEnumerable<PropertyInfo> ItemProperties(Type catalogType) =>
    catalogType
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        typeof(IItem).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0
      )
      .OrderBy(p => p.Name, StringComparer.Ordinal);

  /// <summary>
  /// The label and item <paramref name="property"/> declares. An item whose
  /// binding doesn't resolve still has a label (its binding failure is reported
  /// on its own); one whose declaration throws for another reason has none to
  /// compare, and is left to the check that reports it.
  /// </summary>
  private static (string Label, IItem? Item)? Read(object catalog, PropertyInfo property)
  {
    try
    {
      return property.GetValue(catalog) is IItem item ? (item.Label, item) : null;
    }
    catch (TargetInvocationException ex) when (ex.InnerException is ItemBindingException unbound)
    {
      return (unbound.ItemLabel, null);
    }
    catch (TargetInvocationException)
    {
      return null;
    }
  }
}
