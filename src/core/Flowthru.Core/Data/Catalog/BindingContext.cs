using System.Collections.Immutable;
using Flowthru.Data.Storage;
using Microsoft.Extensions.Configuration;

namespace Flowthru.Data.Catalog;

/// <summary>
/// What a binding description is resolved against once its environment is
/// selected: configuration overrides, the directories of the
/// <see cref="LocalRoot"/>s local bindings name, and, for building the live
/// adapter, the host's services.
/// </summary>
/// <remarks>
/// The hosting layer attaches one to each registered
/// <see cref="CatalogAbstract"/>. A catalog constructed outside a host uses
/// <see cref="Empty"/>: no overrides and no roots, so an item on a root fails
/// to bind until <see cref="WithRoot"/> binds it.
/// </remarks>
public sealed class BindingContext
{
  /// <summary>The configuration section prefix for per-item overrides.</summary>
  public const string CatalogSection = "Flowthru:Catalog";

  /// <summary>No configuration, no roots, no services.</summary>
  public static BindingContext Empty { get; } = new();

  private ImmutableDictionary<LocalRoot, string> _roots = ImmutableDictionary<
    LocalRoot,
    string
  >.Empty;

  // A copy with every field but the item and the medium.
  private BindingContext Copy() =>
    new(Configuration, Services)
    {
      _roots = _roots,
      ItemLabel = ItemLabel,
      Medium = Medium,
    };

  /// <summary>Create a context.</summary>
  /// <param name="configuration">
  /// Source of <c>Flowthru:Catalog:&lt;Label&gt;:&lt;Key&gt;</c> overrides and
  /// <c>Flowthru:Roots:&lt;Name&gt;</c> root directories.
  /// </param>
  /// <param name="services">
  /// The host's services, for bindings whose adapters or media need one.
  /// </param>
  public BindingContext(IConfiguration? configuration = null, IServiceProvider? services = null)
  {
    Configuration = configuration;
    Services = services;
  }

  /// <summary>Source of per-item configuration overrides, if any.</summary>
  public IConfiguration? Configuration { get; }

  /// <summary>
  /// The roots bound in code (<see cref="WithRoot"/>, or the host's
  /// <c>BindRoot</c>), with their directories. Configuration can override
  /// each (<see cref="DirectoryOf"/>).
  /// </summary>
  public IReadOnlyDictionary<LocalRoot, string> Roots => _roots;

  /// <summary>
  /// A copy of this context with <paramref name="root"/> bound to
  /// <paramref name="directory"/>, replacing any directory it had here. What
  /// a catalog built outside a host binds its roots with:
  /// <c>new BindingContext().WithRoot(LocalRoot.Data, dataPath)</c>.
  /// </summary>
  /// <exception cref="ArgumentException">
  /// <paramref name="directory"/> is blank or relative: a root never depends
  /// on the current directory.
  /// </exception>
  public BindingContext WithRoot(LocalRoot root, string directory)
  {
    ArgumentNullException.ThrowIfNull(root);
    if (string.IsNullOrWhiteSpace(directory) || !LocalRoot.IsAbsolute(directory))
      throw new ArgumentException(
        $"Root '{root.Name}' needs an absolute directory, but got '{directory}'. "
          + "A relative one would depend on the current directory.",
        nameof(directory)
      );
    var copy = Copy();
    copy._roots = _roots.SetItem(root, directory);
    return copy;
  }

  /// <summary>
  /// The directory <paramref name="root"/> stands for here: the one
  /// configuration sets under <c>Flowthru:Roots:&lt;Name&gt;</c>, else the
  /// one bound in code. Performs no I/O.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// Nothing binds <paramref name="root"/>, or configuration sets it to a
  /// relative directory.
  /// </exception>
  public string DirectoryOf(LocalRoot root) => ResolveRoot(root).Directory;

  /// <summary>
  /// <paramref name="root"/>'s directory and the configuration key that set
  /// it, or <c>null</c> when code bound it.
  /// </summary>
  internal (string Directory, string? ConfigurationKey) ResolveRoot(LocalRoot root)
  {
    ArgumentNullException.ThrowIfNull(root);
    if (
      Configuration?[root.ConfigurationKey] is { } configured
      && !string.IsNullOrWhiteSpace(configured)
    )
    {
      if (!LocalRoot.IsAbsolute(configured))
        throw new InvalidOperationException(
          $"{root.ConfigurationKey} is '{configured}', a relative directory. Set it to an "
            + "absolute one: a root never depends on the current directory."
        );
      return (configured, root.ConfigurationKey);
    }
    if (_roots.TryGetValue(root, out var bound))
      return (bound, null);
    if (root.Equals(LocalRoot.WorkingDirectory))
      return (Directory.GetCurrentDirectory(), null);
    throw new UnboundRootException(root);
  }

  /// <summary>The host's services, if any.</summary>
  public IServiceProvider? Services { get; }

  /// <summary>
  /// The label of the item whose adapter is being built, set by
  /// <see cref="ForItem"/>; <c>null</c> on a context not yet scoped to an
  /// item. Adapters use it to name the item in errors and validation results.
  /// </summary>
  public string? ItemLabel { get; private set; }

  /// <summary>
  /// This context scoped to item <paramref name="label"/>: the same
  /// configuration, roots and services, with
  /// <see cref="ItemLabel"/> set. Core passes it to
  /// <see cref="IBinding{T}.CreateAdapter"/>.
  /// </summary>
  public BindingContext ForItem(string label)
  {
    ArgumentNullException.ThrowIfNull(label);
    var copy = Copy();
    copy.ItemLabel = label;
    return copy;
  }

  /// <summary>
  /// The live medium a file binding built from its medium half, when this
  /// context is handed to its format half; <c>null</c> otherwise. A format's
  /// capability obligations read it (a store's ignore it).
  /// </summary>
  public IStorageMedium? Medium { get; private set; }

  /// <summary>
  /// A copy of this context carrying <paramref name="medium"/>: what Core
  /// hands a file binding's format half, so its capability factories work
  /// against the binding's live medium. Testing a format's capabilities
  /// outside a flow builds its context this way.
  /// </summary>
  public BindingContext WithMedium(IStorageMedium medium)
  {
    ArgumentNullException.ThrowIfNull(medium);
    var copy = Copy();
    copy.Medium = medium;
    return copy;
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
  /// <see cref="BindingValues"/>). A local path stays as written, under its
  /// root's name: the medium resolves it with <see cref="ResolvePath"/> when
  /// it builds. Performs no I/O.
  /// </summary>
  public IBinding<T> Resolve<T>(string label, IBinding<T> binding)
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(label);
    ArgumentNullException.ThrowIfNull(binding);
    return binding.WithValues(ResolvedValues(label, binding));
  }

  /// <summary>
  /// <paramref name="binding"/>'s values with configuration overrides
  /// applied: what <see cref="Resolve{T}"/> hands its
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

  /// <summary>
  /// The local file or directory a binding names: <paramref name="path"/>
  /// under <paramref name="root"/>'s directory (<see cref="DirectoryOf"/>),
  /// or <paramref name="path"/> itself when the binding names no root.
  /// Performs no I/O.
  /// </summary>
  /// <exception cref="InvalidOperationException">
  /// <paramref name="root"/> isn't bound; <paramref name="path"/> is
  /// relative with no root, or absolute under one.
  /// </exception>
  public string ResolvePath(LocalRoot? root, string path)
  {
    ArgumentNullException.ThrowIfNull(path);
    if (root is null)
    {
      if (!LocalRoot.IsAbsolute(path))
        throw new InvalidOperationException(
          $"AtPath takes an absolute path, but '{path}' is relative, so it would depend on the "
            + "current directory. Name the directory it's under: .OnLocal(root).At(\""
            + path
            + "\")."
        );
      return Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile
        ? uri.LocalPath
        : path;
    }
    if (LocalRoot.IsAbsolute(path))
      throw new InvalidOperationException(
        $"'{path}' is absolute, but the binding is on root '{root.Name}', whose paths are "
          + "relative to its directory. Give a path under the root, or bind the file with "
          + ".AtPath(absolutePath) instead."
      );
    return Path.Combine(DirectoryOf(root), path);
  }
}
