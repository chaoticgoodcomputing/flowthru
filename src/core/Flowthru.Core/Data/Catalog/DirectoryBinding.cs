using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Directory binding description: a local directory of files, each read and
/// written by one file format. It persists (<see cref="IPersistentMedium"/>). Built with
/// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Json()).OnLocal(Roots.Data).At(…))</c>,
/// or <c>.AtPath(absolutePath)</c>; inspecting it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="Root"/> (by name), <see cref="Path"/> and <see cref="FilePattern"/>
/// are configurable as <c>Flowthru:Catalog:&lt;Label&gt;:Root</c>, <c>…:Path</c>
/// and <c>…:FilePattern</c>. The
/// file format's own options are configurable under the item's label too
/// (<c>…:NullValues:0</c>).
/// </remarks>
/// <typeparam name="T">The value one file holds.</typeparam>
public sealed record DirectoryBinding<T>
  : StoreBinding<DirectoryOf<T>, DirectoryBinding<T>>,
    IPersistentMedium,
    IWritableFormat,
    IWritableMedium,
    ILocalRooted
  where T : notnull
{
  /// <summary>Configuration key for <see cref="FilePattern"/>.</summary>
  public const string FilePatternKey = "FilePattern";

  internal DirectoryBinding(DirectoryFile<T> file)
  {
    File = file;
    FilePattern = file.DefaultFilePattern;
  }

  /// <inheritdoc/>
  protected override DirectoryBinding<T> Self => this;

  /// <inheritdoc/>
  public override string Format => "directory";

  /// <summary>The format of each file.</summary>
  public string FileFormat => File.Format;

  internal DirectoryFile<T> File { get; private init; }

  /// <summary>
  /// The directory path, relative to <see cref="Root"/> or absolute without
  /// one; <c>null</c> until <see cref="AtPath"/> or <c>OnLocal(…).At(…)</c>.
  /// </summary>
  public string? Path { get; private init; }

  /// <summary>The root <see cref="Path"/> is under, or <c>null</c> when it's absolute.</summary>
  public LocalRoot? Root { get; private init; }

  /// <summary>
  /// The pattern files must match to belong to the directory; the file
  /// format's default (<c>"*.csv"</c>) unless set.
  /// </summary>
  public string FilePattern { get; private init; }

  /// <inheritdoc/>
  public override IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = File
        .Values.Where(kv => !IsOwnKey(kv.Key))
        .ToDictionary(kv => kv.Key, kv => kv.Value);
      values[FilePatternKey] = FilePattern;
      if (Root is not null)
      {
        values[LocalMedium.RootKey] = Root.Name;
      }
      if (Path is not null)
      {
        values[BindingKeys.Path] = Path;
      }
      return values;
    }
  }

  /// <inheritdoc/>
  /// <remarks><c>Root</c>, <c>Path</c> and <c>FilePattern</c>, then the file format's keys.</remarks>
  public override IReadOnlyList<string> AcceptedKeys =>
    new[] { LocalMedium.RootKey, BindingKeys.Path, FilePatternKey }
      .Concat(File.AcceptedKeys)
      .Distinct(StringComparer.OrdinalIgnoreCase)
      .ToList();

  /// <summary>
  /// The directory at <paramref name="path"/>, which must be absolute. A
  /// relative path literal is a build error (FT1421) and any other relative
  /// path a pre-flight error; name its root with <see cref="OnLocal"/>.
  /// </summary>
  public DirectoryBinding<T> AtPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    return this with { Path = path, Root = null };
  }

  /// <summary>
  /// The directory is under <paramref name="root"/>; name it, relative to the
  /// root's directory, with <see cref="LocalDirectoryLocation{T}.At"/>:
  /// <c>b.Directory(f =&gt; f.Json()).OnLocal(Roots.Data).At("_01_Raw/orders")</c>.
  /// </summary>
  public LocalDirectoryLocation<T> OnLocal(LocalRoot root)
  {
    ArgumentNullException.ThrowIfNull(root);
    return new(this, root);
  }

  internal DirectoryBinding<T> Under(LocalRoot root, string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    if (LocalRoot.IsAbsolute(path))
      throw new ArgumentException(
        $"'{path}' is absolute; a path under root '{root.Name}' is relative to its directory. "
          + "Bind an absolute path with .AtPath(…) instead.",
        nameof(path)
      );
    return this with { Path = path, Root = root };
  }

  /// <summary>Set the pattern files must match.</summary>
  public DirectoryBinding<T> WithFilePattern(string filePattern)
  {
    if (string.IsNullOrWhiteSpace(filePattern))
      throw new ArgumentException(
        "File pattern cannot be null or whitespace.",
        nameof(filePattern)
      );
    return this with { FilePattern = filePattern };
  }

  /// <inheritdoc/>
  public override DirectoryBinding<T> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var fileValues = values
      .Where(kv => !IsOwnKey(kv.Key))
      .ToDictionary(kv => kv.Key, kv => kv.Value);
    return this with
    {
      File = File.WithValues(fileValues),
      Path = values.TryGetValue(BindingKeys.Path, out var path) ? path : Path,
      Root =
        values.TryGetValue(LocalMedium.RootKey, out var root) && !string.IsNullOrWhiteSpace(root)
          ? LocalRoot.FromValue(LocalMedium.RootKey, root)
          : Root,
      FilePattern = values.TryGetValue(FilePatternKey, out var pattern) ? pattern : FilePattern,
    };
  }

  /// <summary>
  /// Read-only when the directory's file format can only be read: a step
  /// that writes the item fails pre-flight.
  /// </summary>
  public override BindingTraits Traits =>
    File.Writable
      ? base.Traits
      : base.Traits with
      {
        ReadOnlyReason = $"its files' format ({File.Format}) can only be read",
      };

  /// <inheritdoc/>
  public override IStorageAdapter<DirectoryOf<T>> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    if (Path is null)
      throw new InvalidOperationException(
        "The directory binding requires a location: "
          + ".Bind(b => b.Directory(f => …).OnLocal(root).At(\"…\"))."
      );
    var file = File;
    return new DirectoryStorageAdapter<T>(
      context.ResolvePath(Root, Path),
      FilePattern,
      filePath => file.CreateAdapterForFile(filePath, context)
    );
  }

  private static bool IsOwnKey(string key) =>
    string.Equals(key, BindingKeys.Path, StringComparison.OrdinalIgnoreCase)
    || string.Equals(key, LocalMedium.RootKey, StringComparison.OrdinalIgnoreCase)
    || string.Equals(key, FilePatternKey, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A directory binding and a <see cref="LocalRoot"/>, waiting for the
/// directory's path under the root:
/// <c>.OnLocal(Roots.Data).At("_01_Raw/orders")</c>.
/// </summary>
/// <typeparam name="T">The value one file holds.</typeparam>
public sealed class LocalDirectoryLocation<T>
  where T : notnull
{
  private readonly DirectoryBinding<T> _binding;
  private readonly LocalRoot _root;

  internal LocalDirectoryLocation(DirectoryBinding<T> binding, LocalRoot root)
  {
    _binding = binding;
    _root = root;
  }

  /// <summary>The directory at <paramref name="path"/>, relative to the root's directory.</summary>
  /// <exception cref="ArgumentException"><paramref name="path"/> is blank or absolute.</exception>
  public DirectoryBinding<T> At(string path) => _binding.Under(_root, path);
}

/// <summary>The format of each file in a directory binding.</summary>
internal abstract record DirectoryFile<T>
  where T : notnull
{
  public abstract string Format { get; }

  public abstract string DefaultFilePattern { get; }

  /// <summary>Whether the file format can be written (<see cref="IWritableFormat"/>).</summary>
  public abstract bool Writable { get; }

  public abstract IReadOnlyDictionary<string, string> Values { get; }

  /// <summary>The configuration keys <see cref="WithValues"/> reads: the format's.</summary>
  public abstract IReadOnlyList<string> AcceptedKeys { get; }

  public abstract DirectoryFile<T> WithValues(IReadOnlyDictionary<string, string> values);

  public abstract IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context);

  /// <summary>A two-half file format.</summary>
  public sealed record OfFormat<TFormat>(TFormat File) : DirectoryFile<T>
    where TFormat : FileFormat<T, TFormat>
  {
    public override string Format => File.Format;

    public override string DefaultFilePattern => File.DefaultFilePattern;

    public override bool Writable => File is IWritableFormat;

    public override IReadOnlyDictionary<string, string> Values =>
      File.Options.ToDictionary(kv => kv.Key, kv => kv.Value);

    public override IReadOnlyList<string> AcceptedKeys => File.AcceptedKeys;

    public override DirectoryFile<T> WithValues(IReadOnlyDictionary<string, string> values) =>
      this with
      {
        File = File.WithOptions(values),
      };

    public override IStorageAdapter<T> CreateAdapterForFile(
      string filePath,
      BindingContext context
    ) =>
      new FileBinding<T, TFormat, LocalMedium>(File, new LocalMedium(filePath)).CreateAdapter(
        context
      );
  }
}

/// <summary>
/// The directory lift on <see cref="BindingBuilder{T}"/>: any file format
/// becomes a binding for a <see cref="DirectoryOf{T}"/> item.
/// </summary>
public static class DirectoryOfBindingExtensions
{
  /// <summary>
  /// Bind the item to a directory of files in the format
  /// <paramref name="chooseFormat"/> picks:
  /// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Json()).OnLocal(Roots.Data).At(…))</c>.
  /// </summary>
  public static DirectoryBinding<T> Directory<T, TFormat>(
    this BindingBuilder<DirectoryOf<T>> builder,
    Func<BindingBuilder<T>, TFormat> chooseFormat
  )
    where T : notnull
    where TFormat : FileFormat<T, TFormat>
  {
    ArgumentNullException.ThrowIfNull(chooseFormat);
    var format =
      chooseFormat(BindingBuilder<T>.Instance)
      ?? throw new InvalidOperationException(
        "The Directory format-picker returned null; return a file format (f => f.Json())."
      );
    return new DirectoryBinding<T>(new DirectoryFile<T>.OfFormat<TFormat>(format));
  }
}
