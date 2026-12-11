using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Directory binding description: a local directory of files, each read and
/// written by one file format. Built with
/// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Json()).AtPath(…))</c>; inspecting
/// it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="Path"/> and <see cref="FilePattern"/> are configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c> and <c>…:FilePattern</c>. The
/// file format's own options are configurable under the item's label too
/// (<c>…:NullValues:0</c>).
/// </remarks>
/// <typeparam name="T">The value one file holds.</typeparam>
public sealed record DirectoryBinding<T> : StoreBinding<DirectoryOf<T>, DirectoryBinding<T>>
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

  /// <summary>The directory path; <c>null</c> until <see cref="AtPath"/>.</summary>
  public string? Path { get; private init; }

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
      if (Path is not null)
      {
        values[BindingKeys.Path] = Path;
      }
      return values;
    }
  }

  /// <summary>Set the directory path.</summary>
  public DirectoryBinding<T> AtPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    return this with { Path = path };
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
      FilePattern = values.TryGetValue(FilePatternKey, out var pattern) ? pattern : FilePattern,
    };
  }

  /// <inheritdoc/>
  public override IStorageAdapter<DirectoryOf<T>> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    if (Path is null)
      throw new InvalidOperationException(
        "The directory binding requires AtPath(...): "
          + ".Bind(b => b.Directory(f => …).AtPath(\"…\"))."
      );
    var file = File;
    return new DirectoryStorageAdapter<T>(
      Path,
      FilePattern,
      filePath => file.CreateAdapterForFile(filePath, context)
    );
  }

  private static bool IsOwnKey(string key) =>
    string.Equals(key, BindingKeys.Path, StringComparison.OrdinalIgnoreCase)
    || string.Equals(key, FilePatternKey, StringComparison.OrdinalIgnoreCase);
}

/// <summary>The format of each file in a directory binding.</summary>
internal abstract record DirectoryFile<T>
  where T : notnull
{
  public abstract string Format { get; }

  public abstract string DefaultFilePattern { get; }

  public abstract IReadOnlyDictionary<string, string> Values { get; }

  public abstract DirectoryFile<T> WithValues(IReadOnlyDictionary<string, string> values);

  public abstract IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context);

  /// <summary>A two-half file format.</summary>
  public sealed record OfFormat<TFormat>(TFormat File) : DirectoryFile<T>
    where TFormat : FileFormat<T, TFormat>
  {
    public override string Format => File.Format;

    public override string DefaultFilePattern => File.DefaultFilePattern;

    public override IReadOnlyDictionary<string, string> Values =>
      File.Options.ToDictionary(kv => kv.Key, kv => kv.Value);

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

  /// <summary>A file binding that carries its own path, which is ignored.</summary>
  public sealed record OfFileBinding(IFileBinding<T> File) : DirectoryFile<T>
  {
    public override string Format => File.Format;

    public override string DefaultFilePattern => File.DefaultFilePattern;

    public override IReadOnlyDictionary<string, string> Values => File.Values;

    public override DirectoryFile<T> WithValues(IReadOnlyDictionary<string, string> values) =>
      new OfFileBinding(
        File.WithValues(values) as IFileBinding<T>
          ?? throw new InvalidOperationException(
            $"The {File.Format} binding's WithValues must return a file binding."
          )
      );

    public override IStorageAdapter<T> CreateAdapterForFile(
      string filePath,
      BindingContext context
    ) => File.CreateAdapterForFile(filePath, context);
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
  /// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Json()).AtPath(…))</c>.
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

  /// <summary>
  /// Bind the item to a directory of files in the file binding
  /// <paramref name="chooseFormat"/> picks, for formats that still carry
  /// their own path: <c>.Bind(b =&gt; b.Directory(f =&gt; f.Csv()).AtPath(…))</c>.
  /// </summary>
  public static DirectoryBinding<T> Directory<T>(
    this BindingBuilder<DirectoryOf<T>> builder,
    Func<BindingBuilder<T>, IFileBinding<T>> chooseFormat
  )
    where T : notnull
  {
    ArgumentNullException.ThrowIfNull(chooseFormat);
    var file =
      chooseFormat(BindingBuilder<T>.Instance)
      ?? throw new InvalidOperationException(
        "The Directory format-picker returned null; return a file binding (f => f.Csv())."
      );
    return new DirectoryBinding<T>(new DirectoryFile<T>.OfFileBinding(file));
  }
}
