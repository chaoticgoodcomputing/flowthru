using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Directory binding description: a directory of files, each read and
/// written by a file binding (<see cref="File"/>). Built with
/// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Csv()).AtPath(…))</c>; inspecting
/// it performs no I/O.
/// </summary>
/// <remarks>
/// <see cref="Path"/> and <see cref="FilePattern"/> are configurable as
/// <c>Flowthru:Catalog:&lt;Label&gt;:Path</c> and <c>…:FilePattern</c>. The
/// file format's own options are configurable under the item's label too
/// (<c>…:NullValues:0</c>); the file format's own path is not used.
/// </remarks>
/// <typeparam name="T">The value one file holds.</typeparam>
public sealed record DirectoryBinding<T> : IBinding<DirectoryOf<T>>
  where T : notnull
{
  /// <summary>Configuration key of <see cref="FilePattern"/>.</summary>
  public const string FilePatternKey = "FilePattern";

  internal DirectoryBinding(IFileBinding<T> file)
  {
    File = file;
    FilePattern = file.DefaultFilePattern;
  }

  /// <inheritdoc/>
  public string Format => "directory";

  /// <summary>The binding each file in the directory is read and written with.</summary>
  public IFileBinding<T> File { get; private init; }

  /// <summary>The directory path; <c>null</c> until <see cref="AtPath"/>.</summary>
  public string? Path { get; private init; }

  /// <summary>
  /// The file pattern to match; defaults to the file format's
  /// (<see cref="IFileBinding{T}.DefaultFilePattern"/>).
  /// </summary>
  public string FilePattern { get; private init; }

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values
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

  /// <summary>
  /// Set the directory path. A relative path resolves against the data root
  /// registered with <c>UseDataRoot(…)</c>.
  /// </summary>
  public DirectoryBinding<T> AtPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    return this with { Path = path };
  }

  /// <summary>Match files by <paramref name="filePattern"/> instead of the format's default.</summary>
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
  public IBinding<DirectoryOf<T>> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var fileValues = values
      .Where(kv => !IsOwnKey(kv.Key))
      .ToDictionary(kv => kv.Key, kv => kv.Value);
    var file =
      File.WithValues(fileValues) as IFileBinding<T>
      ?? throw new InvalidOperationException(
        $"The {File.Format} binding's WithValues must return a file binding."
      );
    return this with
    {
      File = file,
      Path = values.TryGetValue(BindingKeys.Path, out var path) ? path : Path,
      FilePattern = values.TryGetValue(FilePatternKey, out var pattern) ? pattern : FilePattern,
    };
  }

  /// <inheritdoc/>
  public IStorageAdapter<DirectoryOf<T>> CreateAdapter(BindingContext context)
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

/// <summary>
/// The directory lift on <see cref="BindingBuilder{T}"/>: any file binding
/// becomes a binding for a <see cref="DirectoryOf{T}"/> item.
/// </summary>
public static class DirectoryOfBindingExtensions
{
  /// <summary>
  /// Bind the item to a directory of files in the format
  /// <paramref name="chooseFormat"/> picks:
  /// <c>.Bind(b =&gt; b.Directory(f =&gt; f.Csv().WithNullValues(["NA"])).AtPath(…))</c>.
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
    return new DirectoryBinding<T>(file);
  }
}
