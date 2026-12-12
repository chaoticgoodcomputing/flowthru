using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Data.Catalog;

/// <summary>
/// What a binding description is resolved against once its environment is
/// selected: configuration overrides, the data root, and, for building the
/// live adapter, the host's services.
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
  /// The host's services, for bindings whose adapters or media need one.
  /// </param>
  public BindingContext(
    IConfiguration? configuration = null,
    string? dataRoot = null,
    IServiceProvider? services = null
  )
  {
    Configuration = configuration;
    DataRoot = dataRoot;
    Services = services;
  }

  /// <summary>Source of per-item configuration overrides, if any.</summary>
  public IConfiguration? Configuration { get; }

  /// <summary>Directory relative paths resolve against, if any.</summary>
  public string? DataRoot { get; }

  /// <summary>The host's services, if any.</summary>
  public IServiceProvider? Services { get; }

  /// <summary>
  /// The label of the item whose adapter is being built, set by
  /// <see cref="ForItem"/>; <c>null</c> on a context not yet scoped to an
  /// item. Adapters use it to name the item in errors and validation results.
  /// </summary>
  public string? ItemLabel { get; private init; }

  /// <summary>
  /// This context scoped to item <paramref name="label"/>: the same
  /// configuration, data root and services, with
  /// <see cref="ItemLabel"/> set. Core passes it to
  /// <see cref="IBinding{T}.CreateAdapter"/>.
  /// </summary>
  public BindingContext ForItem(string label)
  {
    ArgumentNullException.ThrowIfNull(label);
    return new BindingContext(Configuration, DataRoot, Services)
    {
      ItemLabel = label,
      Medium = Medium,
    };
  }

  /// <summary>
  /// The live medium a file binding built from its medium half, when this
  /// context is handed to its format half; <c>null</c> otherwise. A format's
  /// capability obligations read it (a store's ignore it).
  /// </summary>
  public IStorageMedium? Medium { get; private init; }

  /// <summary>
  /// A copy of this context carrying <paramref name="medium"/>: what Core
  /// hands a file binding's format half, so its capability factories work
  /// against the binding's live medium. Testing a format's capabilities
  /// outside a flow builds its context this way.
  /// </summary>
  public BindingContext WithMedium(IStorageMedium medium)
  {
    ArgumentNullException.ThrowIfNull(medium);
    return new BindingContext(Configuration, DataRoot, Services)
    {
      ItemLabel = ItemLabel,
      Medium = medium,
    };
  }

  /// <summary>
  /// The host's <typeparamref name="TService"/>, for a binding's
  /// <see cref="IBinding{T}.CreateAdapter"/>. A missing service is an error
  /// naming the item, the service, and <paramref name="howToRegister"/>.
  /// </summary>
  /// <param name="howToRegister">
  /// The registration call a Catalog Developer is missing, as a sentence
  /// (<c>"Register it with services.AddDbContextFactory&lt;MyDb&gt;(…)."</c>).
  /// </param>
  /// <exception cref="InvalidOperationException">
  /// No host services are attached, or <typeparamref name="TService"/> isn't registered.
  /// </exception>
  public TService RequireService<TService>(string howToRegister)
    where TService : class
  {
    ArgumentNullException.ThrowIfNull(howToRegister);
    var service = NameOf(typeof(TService));
    var item = ItemLabel is { } label ? $"Item '{label}'" : "An item";
    if (Services is null)
    {
      throw new InvalidOperationException(
        $"{item} needs {service} from the host's services, but has none. Declare it in a "
          + "catalog registered with RegisterCatalog<TCatalog>()."
      );
    }
    return Services.GetService(typeof(TService)) as TService
      ?? throw new InvalidOperationException(
        $"{item} needs {service}, but it isn't registered. {howToRegister}"
      );
  }

  // A type as C# writes it: IDbContextFactory<MyDb>, not IDbContextFactory`1.
  // A non-generic type nested in a generic one is generic but has no arity
  // suffix of its own, so it keeps its plain name.
  internal static string NameOf(Type type) =>
    type.IsGenericType && type.Name.Contains('`', StringComparison.Ordinal)
      ? type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]
        + "<"
        + string.Join(", ", type.GetGenericArguments().Select(NameOf))
        + ">"
      : type.Name;

  /// <summary>
  /// The effective description of item <paramref name="label"/>: each value
  /// overridden by <c>Flowthru:Catalog:&lt;label&gt;:&lt;Key&gt;</c> when
  /// configured (a configured list replaces the code's list whole; see
  /// <see cref="BindingValues"/>), then a local <see cref="BindingKeys.Path"/>
  /// resolved against <see cref="DataRoot"/>. Performs no I/O.
  /// </summary>
  public IBinding<T> Resolve<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(label);
    ArgumentNullException.ThrowIfNull(binding);
    return binding.WithValues(ResolvedValues(label, binding));
  }

  /// <summary>
  /// <paramref name="binding"/>'s values with configuration overrides and the
  /// data root applied: what <see cref="Resolve{T}"/> hands its
  /// <c>WithValues</c>.
  /// </summary>
  internal IReadOnlyDictionary<string, string> ResolvedValues<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    // Configuration keys are case-insensitive; so is the override lookup.
    var values = new Dictionary<string, string>(binding.Values, StringComparer.OrdinalIgnoreCase);
    if (Configuration is not null)
    {
      foreach (var child in Configuration.GetSection($"{CatalogSection}:{label}").GetChildren())
      {
        if (child.Value is not null)
        {
          // A single value set where the code has a list is a one-element
          // list (BindingValues.GetList reads the bare key), so the code's
          // indexed entries go.
          RemoveListEntries(values, child.Key);
          values[child.Key] = child.Value;
          continue;
        }
        // A section is a list (BindingValues): the configured list replaces
        // the code's list whole, not element by element.
        var entries = child
          .AsEnumerable(makePathsRelative: true)
          .Where(e => e.Value is not null)
          .ToList();
        if (entries.Count == 0)
        {
          continue;
        }
        var prefix = child.Key + ":";
        foreach (
          var key in values
            .Keys.Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .ToList()
        )
        {
          values.Remove(key);
        }
        values.Remove(child.Key);
        foreach (var (key, value) in entries)
        {
          values[prefix + key] = value!;
        }
      }
    }
    if (values.TryGetValue(BindingKeys.Path, out var path) && PathIsLocal(binding))
    {
      values[BindingKeys.Path] = ResolvePath(path);
    }
    return values;
  }

  /// <summary>
  /// The keys configuration sets under <c>Flowthru:Catalog:&lt;label&gt;</c>,
  /// relative to it (<c>Path</c>, <c>NullValues:0</c>); empty without
  /// configuration. What <c>catalog list</c> reads to say which values came
  /// from configuration.
  /// </summary>
  internal IReadOnlyList<string> ConfiguredKeys(string label)
  {
    ArgumentNullException.ThrowIfNull(label);
    if (Configuration is null)
      return [];
    return Configuration
      .GetSection($"{CatalogSection}:{label}")
      .AsEnumerable(makePathsRelative: true)
      .Where(e => e.Value is not null)
      .Select(e => e.Key)
      .ToList();
  }

  private static void RemoveListEntries(Dictionary<string, string> values, string key)
  {
    var prefix = key + ":";
    foreach (
      var entry in values
        .Keys.Where(k =>
          k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
          && int.TryParse(
            k.AsSpan(prefix.Length),
            System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,
            out _
          )
        )
        .ToList()
    )
    {
      values.Remove(entry);
    }
  }

  // A remote medium's Path (an HTTP path under its base URI) is no local
  // path, so it never resolves against the data root.
  private static bool PathIsLocal<T>(IBinding<T> binding)
    where T : notnull =>
    binding is not IBinding<T, object, IMediumPart> { MediumPart.ResolvesAgainstDataRoot: false };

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
