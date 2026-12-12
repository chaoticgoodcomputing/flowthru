using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that every <c>Flowthru:Roots:&lt;Name&gt;</c>
/// names a root something uses. A directory configured for a root nothing
/// names moves nothing, and the items stay where the host bound them: a typo
/// in the root's name, or a root an earlier version of the catalog used.
/// </summary>
/// <remarks>
/// A root is used when the host binds it (<c>BindRoot</c>), when an item of a
/// registered catalog is on it in the selected environment (its staging item
/// is on the same root), or when Flowthru's own state is: the cache manifest,
/// the recorded metadata, and each catalog's own recorded metadata. Names
/// compare ignoring case, as .NET configuration does. When an item's binding
/// failed for a reason other than an unbound root, the roots in use aren't
/// all known, so nothing is judged; that failure is reported on its own
/// (FT3011).
/// </remarks>
internal static class RootOverridePreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.RootOverrideReachesNothing"/> per
  /// configured <c>Flowthru:Roots</c> entry that names no root in use.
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
    var configured = configuration
      .GetSection(LocalRoot.ConfigurationSection)
      .GetChildren()
      .Where(s => s.Value is not null || s.AsEnumerable().Any(e => e.Value is not null))
      .ToList();
    if (configured.Count == 0)
      return [];
    if (RootsInUse(services, catalogTypes.Distinct().ToList()) is not { } used)
      return [];

    var shown = used.Where(n =>
        !string.Equals(n, LocalRoot.WorkingDirectory.Name, StringComparison.OrdinalIgnoreCase)
      )
      .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
      .ToList();
    return configured
      .Where(s => !used.Contains(s.Key))
      .Select(s =>
        (PreFlightError)
          new PreFlightError.RootOverrideReachesNothing(
            $"{LocalRoot.ConfigurationSection}:{s.Key}",
            s.Key,
            shown,
            LabelSuggestion.Closest(s.Key, shown)
          )
      )
      .ToList();
  }

  // The roots in use, or null when a failed binding leaves them unknown.
  private static HashSet<string>? RootsInUse(
    IServiceProvider services,
    IReadOnlyList<Type> catalogTypes
  )
  {
    var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
      LocalRoot.WorkingDirectory.Name,
    };
    foreach (var bound in services.GetServices<RootBinding>())
      used.Add(bound.Root.Name);

    foreach (var declaration in CatalogDeclarations.Read(services, catalogTypes))
    {
      if (declaration.Item is { } item)
      {
        if ((item as IDeclaredItem)?.Binding?.Root is { } root)
          used.Add(root.Name);
      }
      else if (declaration.Failure?.InnerException is UnboundRootException unbound)
        used.Add(unbound.Root.Name);
      else
        return null;
    }

    AddStateRoot<IItem<CacheManifest>>(services, used);
    AddStateRoot<IItem<RecordedMetadata>>(services, used);
    foreach (var type in catalogTypes)
    {
      if (services.GetService(type) is not CatalogAbstract catalog)
        continue;
      try
      {
        if (
          catalog.RecordedMetadataBinding() is { } binding
          && BindingListing.RootOf(binding) is { } root
        )
          used.Add(root.Name);
      }
      catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
      {
        // Reported where the run binds it.
      }
    }
    return used;
  }

  // A state item the host failed to bind is reported where the run uses it.
  private static void AddStateRoot<TItem>(IServiceProvider services, HashSet<string> used)
    where TItem : class, IItem
  {
    try
    {
      if ((services.GetService<TItem>() as IDeclaredItem)?.Binding?.Root is { } root)
        used.Add(root.Name);
    }
    catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
    {
      // Reported where the run uses it.
    }
  }
}
