using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Data.Catalog;

/// <summary>
/// What a binding description is resolved against once its environment is
/// selected: configuration overrides, the data root, and, for building the
/// live adapter, the host's services and storage-medium resolver.
/// </summary>
/// <remarks>
/// The hosting layer attaches one to each registered
/// <see cref="CatalogAbstract"/>. A catalog constructed outside a host uses
/// <see cref="Empty"/>: no overrides, paths used as written.
/// </remarks>
public sealed class BindingContext
{
  /// <summary>The configuration section prefix for per-item overrides.</summary>
  public const string CatalogSection = "Flowthru:Catalog";

  /// <summary>No configuration, no data root, no services.</summary>
  public static BindingContext Empty { get; } = new();

  /// <summary>Create a context.</summary>
  /// <param name="configuration">
  /// Source of <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> overrides.
  /// </param>
  /// <param name="dataRoot">Directory relative paths resolve against.</param>
  /// <param name="services">
  /// The host's services, for bindings whose adapters need one.
  /// </param>
  /// <param name="resolver">
  /// Storage-medium resolver for non-filesystem URIs.
  /// </param>
  public BindingContext(
    IConfiguration? configuration = null,
    string? dataRoot = null,
    IServiceProvider? services = null,
    IStorageMediumResolver? resolver = null
  )
  {
    Configuration = configuration;
    DataRoot = dataRoot;
    Services = services;
    Resolver = resolver;
  }

  /// <summary>Source of per-item configuration overrides, if any.</summary>
  public IConfiguration? Configuration { get; }

  /// <summary>Directory relative paths resolve against, if any.</summary>
  public string? DataRoot { get; }

  /// <summary>The host's services, if any.</summary>
  public IServiceProvider? Services { get; }

  /// <summary>Storage-medium resolver for non-filesystem URIs, if any.</summary>
  public IStorageMediumResolver? Resolver { get; }

  /// <summary>
  /// The effective description of item <paramref name="label"/>: each value
  /// overridden by <c>Flowthru:Catalog:&lt;label&gt;:&lt;Key&gt;</c> when
  /// configured, then <see cref="BindingKeys.Path"/> resolved against
  /// <see cref="DataRoot"/>. Performs no I/O.
  /// </summary>
  public IBinding<T> Resolve<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(label);
    ArgumentNullException.ThrowIfNull(binding);

    // Configuration keys are case-insensitive; so is the override lookup.
    var values = new Dictionary<string, string>(binding.Values, StringComparer.OrdinalIgnoreCase);
    if (Configuration is not null)
    {
      foreach (var child in Configuration.GetSection($"{CatalogSection}:{label}").GetChildren())
      {
        if (child.Value is not null)
        {
          values[child.Key] = child.Value;
        }
      }
    }
    if (values.TryGetValue(BindingKeys.Path, out var path))
    {
      values[BindingKeys.Path] = ResolvePath(path);
    }
    return binding.WithValues(values);
  }

  /// <summary>
  /// Resolve <paramref name="path"/> against <see cref="DataRoot"/>. Absolute
  /// paths, URIs, and any path when no data root is set are returned as is.
  /// </summary>
  public string ResolvePath(string path)
  {
    ArgumentNullException.ThrowIfNull(path);
    if (
      DataRoot is null
      || Path.IsPathRooted(path)
      || path.Contains("://", StringComparison.Ordinal)
    )
    {
      return path;
    }
    return Path.Combine(DataRoot, path);
  }
}
