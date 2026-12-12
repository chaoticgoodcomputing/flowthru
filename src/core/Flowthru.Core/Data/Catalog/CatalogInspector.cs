using System.Reflection;
using Flowthru.Caching;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The engine behind <c>flowthru catalog list</c>: every registered catalog,
/// state catalogs included, with each item's effective binding in the
/// selected environment. It builds no flow, takes no state lock, and touches
/// no stored data.
/// </summary>
/// <remarks>
/// Listing declares every item of every catalog, so each binding resolves as
/// a run would resolve it: configuration overrides and the data root applied,
/// the live adapter built. A secret never reaches a listing
/// (<see cref="BindingValueListing.Redacted"/>).
/// </remarks>
public sealed class CatalogInspector
{
  private readonly IServiceProvider _services;
  private readonly FlowthruServiceBuilder _registry;

  internal CatalogInspector(IServiceProvider services, FlowthruServiceBuilder registry)
  {
    _services = services;
    _registry = registry;
  }

  /// <summary>
  /// Every registered catalog, in registration order, with every item it
  /// declares. An item that can't be declared is listed with its
  /// <see cref="ItemListing.Problem"/> rather than failing the listing.
  /// </summary>
  /// <exception cref="Validation.PreFlight.PreFlightFailedException">
  /// A catalog selects an environment that matches none of its cases (FT3012).
  /// </exception>
  public IReadOnlyList<CatalogListing> List()
  {
    if (_registry.UnknownEnvironments() is { Count: > 0 } unknown)
      throw new PreFlightFailedException(unknown);
    var cache = StateItem<IItem<CacheManifest>>();
    var metadata = StateItem<IItem<RecordedMetadata>>();
    var listings = new List<CatalogListing>();
    foreach (var type in _registry.CatalogTypes.Distinct())
    {
      object catalog;
      try
      {
        catalog = _services.GetRequiredService(type);
      }
      catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
      {
        listings.Add(new CatalogListing(type.Name, null, [], ex.Message));
        continue;
      }
      var abstractCatalog = catalog as CatalogAbstract;
      listings.Add(
        new CatalogListing(
          abstractCatalog?.CatalogLabel ?? type.Name,
          abstractCatalog?.SelectedEnvironmentName,
          ItemsOf(catalog)
            .Select(i =>
              i.Item is { } item
                ? Of(
                  item,
                  ReferenceEquals(item, cache) ? "cache manifest"
                    : ReferenceEquals(item, metadata) ? "recorded metadata"
                    : null
                )
                : i.Failed!
            )
            .ToList()
        )
      );
    }
    return listings;
  }

  /// <summary>
  /// The configured <c>Flowthru:Catalog:&lt;Label&gt;</c> sections whose label
  /// names no item of a registered catalog, nor one of Flowthru's state items:
  /// the overrides pre-flight fails for their label (FT3017). A key an item's
  /// binding doesn't read is marked on the item's listing instead
  /// (<see cref="BindingListing.IgnoredConfigurationKeys"/>).
  /// </summary>
  public IReadOnlyList<PreFlightError> UnknownLabels() =>
    Flowthru
      .Validation.PreFlight.ConfigurationOverridePreFlight.Check(_services, _registry.CatalogTypes)
      .Where(e => e is PreFlightError.OverrideReachesNothing { ItemId: null })
      .ToList();

  // The host's state store, when resolving it succeeds; listing only marks it.
  private object? StateItem<TItem>()
  {
    try
    {
      return _services.GetService<TItem>();
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      return null;
    }
  }

  private static IEnumerable<(IItem? Item, ItemListing? Failed)> ItemsOf(object catalog)
  {
    var properties = catalog
      .GetType()
      .GetProperties(BindingFlags.Public | BindingFlags.Instance)
      .Where(p =>
        typeof(IItem).IsAssignableFrom(p.PropertyType) && p.GetIndexParameters().Length == 0
      )
      .OrderBy(p => p.MetadataToken);
    var seen = new HashSet<string>(StringComparer.Ordinal);
    foreach (var property in properties)
    {
      IItem? item;
      ItemListing? failed = null;
      try
      {
        item = property.GetValue(catalog) as IItem;
      }
      catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
      {
        item = null;
        failed = new ItemListing(
          (inner as ItemBindingException)?.ItemLabel ?? property.Name,
          BindingContext.NameOf(ItemTypeOf(property.PropertyType)),
          Binding: null,
          inner.Message,
          ItemConstraints.Empty,
          [],
          Transient: false,
          Staging: null,
          ItemMetadata.Empty
        );
      }
      if (failed is not null)
        yield return (null, failed);
      else if (item is not null && seen.Add(item.Label))
        yield return (item, null);
    }
  }

  private static Type ItemTypeOf(Type propertyType) =>
    propertyType.IsGenericType && propertyType.GetGenericTypeDefinition() == typeof(IItem<>)
      ? propertyType.GetGenericArguments()[0]
      : propertyType
        .GetInterfaces()
        .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IItem<>))
        ?.GetGenericArguments()[0] ?? propertyType;

  private static ItemListing Of(IItem item, string? holdsState)
  {
    var declared = item as IDeclaredItem;
    var wap = item as IWapItem;
    return new ItemListing(
      item.Label,
      BindingContext.NameOf(item.DataType),
      declared?.Binding,
      Problem: null,
      (item as IConstrainedItem)?.Constraints ?? ItemConstraints.Empty,
      declared?.Capabilities.Names ?? [],
      wap?.IsTransient ?? false,
      wap?.StagingItem is { } staging ? Of(staging, holdsState: null) : null,
      item.Metadata(),
      holdsState
    );
  }
}
