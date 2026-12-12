using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that every configuration override reaches
/// something. A <c>Flowthru:Catalog:&lt;Label&gt;</c> section must name an
/// item, and each key under it must be one the item's binding reads
/// (<see cref="IBinding{T}.AcceptedKeys"/>). Otherwise the override is
/// ignored, and the item is read or written where the code says: a typo in
/// a label or key, or a <c>Path</c> on an item that lives in S3.
/// </summary>
/// <remarks>
/// Every item of each registered catalog counts, used by a flow or not, with
/// its staging item. An environment catalog counts its selected
/// environment's bindings only, so a key another environment's binding
/// reads fails. Flowthru's own state items count too: the host's cache
/// manifest and recorded metadata, and each catalog's own recorded metadata.
/// Labels and keys compare ignoring case, as .NET configuration does. The
/// keys judged are those <c>flowthru catalog list</c> marks with <c>⚠</c>
/// (<see cref="BindingListing.IgnoredConfigurationKeys"/>). An item whose
/// binding failed keeps its label; its keys aren't judged.
/// </remarks>
internal static class ConfigurationOverridePreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.OverrideReachesNothing"/> per configured
  /// section whose label names no item, and per configured key the named
  /// item's binding doesn't read.
  /// </summary>
  public static IReadOnlyList<PreFlightError> Check(
    IServiceProvider services,
    IEnumerable<Type> catalogTypes
  )
  {
    ArgumentNullException.ThrowIfNull(services);
    ArgumentNullException.ThrowIfNull(catalogTypes);
    if (services.GetService<IConfiguration>() is not { } configuration)
      return [];
    var sections = configuration
      .GetSection(BindingContext.CatalogSection)
      .GetChildren()
      .Where(HasValues)
      .ToList();
    if (sections.Count == 0)
      return [];

    var catalogs = catalogTypes.Distinct().ToList();
    var targets = Targets(services, catalogs, configuration);
    var errors = new List<PreFlightError>();
    foreach (var section in sections)
    {
      if (!targets.TryGetValue(section.Key, out var target))
      {
        errors.Add(
          new PreFlightError.OverrideReachesNothing(
            $"{BindingContext.CatalogSection}:{section.Key}",
            ItemId: null,
            Binding: null,
            AcceptedKeys: [],
            LabelSuggestion.Closest(section.Key, targets.Keys)
          )
        );
        continue;
      }
      if (target.Listing is not { } listing)
        continue;
      var prefix = BindingListing.ConfigurationKey(target.Label, "");
      foreach (var key in listing.IgnoredConfigurationKeys)
      {
        errors.Add(
          new PreFlightError.OverrideReachesNothing(
            key,
            target.Label,
            listing.Shape,
            listing.AcceptedKeys,
            LabelSuggestion.Closest(key[prefix.Length..], listing.AcceptedKeys)
          )
        );
      }
    }
    return errors;
  }

  /// <summary>An item a section may name, and its binding when it has one.</summary>
  private sealed record Target(string Label, BindingListing? Listing);

  // A section counts when something under it is set: an empty JSON object
  // configures nothing.
  private static bool HasValues(IConfigurationSection section) =>
    section.Value is not null || section.AsEnumerable().Any(e => e.Value is not null);

  /// <summary>
  /// Every label an override may name, ignoring case: each declared item and
  /// its staging item, and Flowthru's state items.
  /// </summary>
  private static Dictionary<string, Target> Targets(
    IServiceProvider services,
    IReadOnlyList<Type> catalogTypes,
    IConfiguration configuration
  )
  {
    var targets = new Dictionary<string, Target>(StringComparer.OrdinalIgnoreCase);
    void Add(IItem item)
    {
      targets.TryAdd(item.Label, new Target(item.Label, (item as IDeclaredItem)?.Binding));
      if (item is IWapItem { StagingItem: { } staging })
        Add(staging);
    }

    foreach (var declaration in CatalogDeclarations.Read(services, catalogTypes))
    {
      if (declaration.Item is { } item)
        Add(item);
      else
        targets.TryAdd(declaration.Label, new Target(declaration.Label, null));
    }

    // Flowthru's state items: bound outside any catalog unless the host hands
    // over a catalog item, which is then counted above under its own label.
    if (StateItem<IItem<CacheManifest>>(services) is { } cache)
      Add(cache);
    else
      targets.TryAdd(CacheStorage.Label, new Target(CacheStorage.Label, null));
    if (StateItem<IItem<RecordedMetadata>>(services) is { } metadata)
      Add(metadata);
    else
      targets.TryAdd(
        RecordedMetadataStorage.Label,
        new Target(RecordedMetadataStorage.Label, null)
      );
    foreach (var type in catalogTypes)
    {
      if (services.GetService(type) is not CatalogAbstract catalog)
        continue;
      if (OwnMetadataBinding(catalog) is not { } binding)
        continue;
      var label = RecordedMetadataStorage.LabelFor(catalog.CatalogLabel);
      targets.TryAdd(
        label,
        new Target(label, OwnMetadataListing(binding, label, services, configuration))
      );
    }
    return targets;
  }

  // A state item the host failed to bind is reported where the run uses it;
  // here its default label still counts.
  private static IItem? StateItem<TItem>(IServiceProvider services)
    where TItem : class, IItem
  {
    try
    {
      return services.GetService<TItem>();
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      return null;
    }
  }

  // The catalog's own recorded-metadata binding; null when it shares the host's.
  private static IBinding<RecordedMetadata>? OwnMetadataBinding(CatalogAbstract catalog)
  {
    try
    {
      return catalog.RecordedMetadataBinding();
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      return null;
    }
  }

  // The listing of a catalog's own recorded-metadata binding, resolved as
  // RecordedMetadataStorage.Bind resolves it; null when its values don't
  // resolve, which is reported where the run binds it.
  private static BindingListing? OwnMetadataListing(
    IBinding<RecordedMetadata> binding,
    string label,
    IServiceProvider services,
    IConfiguration configuration
  )
  {
    try
    {
      var context = new BindingContext(configuration: configuration, services: services);
      return BindingListing.Of(
        label,
        binding.WithValues(context.ResolvedValues(label, binding)),
        bindsImplicitly: false,
        context.ConfiguredKeys(label)
      );
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      return null;
    }
  }
}
