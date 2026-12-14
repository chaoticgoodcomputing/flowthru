using System.Reflection;
using Flowthru.Data.Catalog;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Every item the registered catalogs declare, read through each catalog's
/// public item properties, so items no flow uses count too. What the
/// pre-flight checks that judge the whole catalog read
/// (<see cref="DuplicateItemLabelPreFlight"/>, <see cref="ConfigurationOverridePreFlight"/>,
/// <see cref="RootOverridePreFlight"/>, <see cref="EnvironmentInvariantPreFlight"/>).
/// </summary>
/// <remarks>
/// Reading a property declares and binds its item, which does no I/O. An
/// environment catalog declares its items for the selected environment only.
/// </remarks>
internal static class CatalogDeclarations
{
  /// <summary>One item property of a registered catalog.</summary>
  /// <param name="Label">The item's label.</param>
  /// <param name="Where">The property that declares it, as <c>Catalog.Property</c>.</param>
  /// <param name="Item">
  /// The bound item; <c>null</c> when its binding failed, which is reported
  /// on its own (FT3011) and still leaves the item its label.
  /// </param>
  /// <param name="Failure">Why the binding failed, when <paramref name="Item"/> is <c>null</c>.</param>
  internal sealed record Declaration(
    string Label,
    string Where,
    IItem? Item,
    ItemBindingException? Failure = null
  );

  /// <summary>
  /// The declarations of the catalogs <paramref name="catalogTypes"/> that
  /// <paramref name="services"/> resolves, catalog by catalog and property by
  /// property in name order. A property whose declaration throws for a
  /// reason other than its binding has no label to give and is left to the
  /// check that reports it.
  /// </summary>
  public static IReadOnlyList<Declaration> Read(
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
            new Declaration(
              declared.Label,
              $"{catalogLabel}.{property.Name}",
              declared.Item,
              declared.Failure
            )
          );
      }
    }
    return declarations;
  }

  private static IEnumerable<PropertyInfo> ItemProperties(Type catalogType) =>
    catalogType
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        typeof(IItem).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0
      )
      .OrderBy(p => p.Name, StringComparer.Ordinal);

  private static (string Label, IItem? Item, ItemBindingException? Failure)? Read(
    object catalog,
    PropertyInfo property
  )
  {
    try
    {
      return property.GetValue(catalog) is IItem item ? (item.Label, item, null) : null;
    }
    catch (TargetInvocationException ex) when (ex.InnerException is ItemBindingException unbound)
    {
      return (unbound.ItemLabel, null, unbound);
    }
    catch (TargetInvocationException)
    {
      return null;
    }
  }
}
