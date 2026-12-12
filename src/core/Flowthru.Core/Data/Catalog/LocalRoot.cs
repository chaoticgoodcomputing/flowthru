namespace Flowthru.Data.Catalog;

/// <summary>
/// A named local directory that local bindings sit under, the way an S3
/// binding names its bucket: <c>b.Csv().OnLocal(Roots.Raw).At("companies.csv")</c>.
/// The binding names the root; the host says where it is
/// (<c>flowthru.BindRoot(Roots.Raw, directory)</c>), and configuration can
/// move it (<c>Flowthru:Roots:Raw</c>).
/// </summary>
/// <remarks>
/// <para>
/// Declare a root once, as a typed value the catalog's bindings share, rather
/// than repeating a string at each use:
/// </para>
/// <code>
/// public static class Roots
/// {
///   public static readonly LocalRoot Raw = LocalRoot.Named("Raw");
/// }
/// </code>
/// <para>
/// Core ships one well-known root, <see cref="Data"/>, for a project that
/// keeps its data in one directory. A root that a binding in the run names
/// and nothing binds fails pre-flight (FT3019), naming the items on it:
/// Flowthru never falls back to the current directory.
/// </para>
/// <para>
/// Two roots are the same root when their names match, ignoring case, as
/// configuration keys do.
/// </para>
/// </remarks>
public sealed class LocalRoot : IEquatable<LocalRoot>
{
  /// <summary>
  /// The configuration section a root's directory can be set or overridden
  /// under: <c>Flowthru:Roots:&lt;Name&gt;</c>.
  /// </summary>
  public const string ConfigurationSection = "Flowthru:Roots";

  // Names Flowthru keeps for its own roots.
  private const string ReservedPrefix = "flowthru.";

  private LocalRoot(string name) => Name = name;

  /// <summary>
  /// The well-known root for a project's data directory. Bind it with
  /// <c>flowthru.BindRoot(LocalRoot.Data, Path.Combine(basePath, "Data"))</c>.
  /// </summary>
  public static LocalRoot Data { get; } = new("Data");

  /// <summary>
  /// The root Flowthru's own state stores default to (the cache manifest and
  /// recorded metadata at <c>.flowthru/…</c>): the process's working
  /// directory, unless configuration sets
  /// <c>Flowthru:Roots:flowthru.working-directory</c>.
  /// </summary>
  internal static LocalRoot WorkingDirectory { get; } = new("flowthru.working-directory");

  /// <summary>The root's name, its key under <see cref="ConfigurationSection"/>.</summary>
  public string Name { get; }

  /// <summary>The configuration key that sets this root's directory.</summary>
  public string ConfigurationKey => $"{ConfigurationSection}:{Name}";

  /// <summary>A root named <paramref name="name"/>.</summary>
  /// <param name="name">
  /// A configuration key segment: not blank, no <c>:</c>, and not starting
  /// with <c>flowthru.</c>, which Flowthru keeps for its own roots.
  /// </param>
  /// <exception cref="ArgumentException"><paramref name="name"/> isn't a usable name.</exception>
  public static LocalRoot Named(string name)
  {
    ArgumentException.ThrowIfNullOrWhiteSpace(name);
    if (name.Contains(':', StringComparison.Ordinal))
      throw new ArgumentException(
        $"Root name '{name}' contains ':', which separates configuration keys; "
          + "name the root with one key segment.",
        nameof(name)
      );
    if (name.StartsWith(ReservedPrefix, StringComparison.OrdinalIgnoreCase))
      throw new ArgumentException(
        $"Root name '{name}' starts with '{ReservedPrefix}', which Flowthru keeps for its own roots.",
        nameof(name)
      );
    if (!string.Equals(name, name.Trim(), StringComparison.Ordinal))
      throw new ArgumentException(
        $"Root name '{name}' starts or ends with whitespace.",
        nameof(name)
      );
    return new LocalRoot(name);
  }

  /// <summary>
  /// The root a binding value names (<c>Flowthru:Catalog:&lt;Label&gt;:Root</c>),
  /// Flowthru's own roots included.
  /// </summary>
  /// <exception cref="InvalidOperationException"><paramref name="name"/> isn't a usable name.</exception>
  internal static LocalRoot FromValue(string key, string name)
  {
    if (string.Equals(name, WorkingDirectory.Name, StringComparison.OrdinalIgnoreCase))
      return WorkingDirectory;
    try
    {
      return Named(name);
    }
    catch (ArgumentException ex)
    {
      throw BindingValues.Malformed(key, name, "a root name: " + ex.Message);
    }
  }

  /// <inheritdoc/>
  public bool Equals(LocalRoot? other) =>
    other is not null && string.Equals(Name, other.Name, StringComparison.OrdinalIgnoreCase);

  /// <inheritdoc/>
  public override bool Equals(object? obj) => Equals(obj as LocalRoot);

  /// <inheritdoc/>
  public override int GetHashCode() => StringComparer.OrdinalIgnoreCase.GetHashCode(Name);

  /// <summary>The root's name.</summary>
  public override string ToString() => Name;

  /// <summary>Whether <paramref name="path"/> is absolute: rooted, or a <c>file://</c> URI.</summary>
  internal static bool IsAbsolute(string path) =>
    System.IO.Path.IsPathRooted(path)
    || (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile);
}

/// <summary>
/// Thrown while an item binds when its binding names a <see cref="LocalRoot"/>
/// the host never bound and configuration doesn't set. The host reports every
/// item on the root together, as one pre-flight error (FT3019).
/// </summary>
internal sealed class UnboundRootException : InvalidOperationException
{
  public UnboundRootException(LocalRoot root)
    : base(
      $"root '{root.Name}' isn't bound. Bind it with flowthru.BindRoot(…, directory), "
        + $"or set its directory under {root.ConfigurationKey}."
    )
  {
    Root = root;
  }

  /// <summary>The root nothing bound.</summary>
  public LocalRoot Root { get; }
}

/// <summary>A local binding half that may sit under a <see cref="LocalRoot"/>.</summary>
internal interface ILocalRooted
{
  /// <summary>The root its path is under, or <c>null</c> for an absolute path.</summary>
  LocalRoot? Root { get; }
}
