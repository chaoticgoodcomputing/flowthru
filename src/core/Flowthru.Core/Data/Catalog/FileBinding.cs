using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// A binding description for a format stored one value per file. The
/// <see cref="DirectoryOfBindingExtensions.Directory{T}"/> lift turns any file
/// binding into a directory of such files.
/// </summary>
/// <typeparam name="T">The value one file holds.</typeparam>
public interface IFileBinding<T> : IBinding<T>
  where T : notnull
{
  /// <summary>
  /// The file pattern a directory of this format matches by default
  /// (<c>"*.csv"</c>).
  /// </summary>
  string DefaultFilePattern { get; }

  /// <summary>
  /// Build the live adapter for one file at <paramref name="filePath"/>,
  /// ignoring this description's own path. Like
  /// <see cref="IBinding{T}.CreateAdapter"/>, call it only on a resolved
  /// description.
  /// </summary>
  IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context);
}

/// <summary>
/// Base record for file-format binding descriptions that carry their own path
/// (the extension formats not yet split into a <see cref="FileFormat{T, TSelf}"/>
/// and a medium). It fills both halves of
/// <see cref="IBinding{T, TFormat, TMedium}"/> with itself, like a store, so an
/// anchor's opt-ins accept it when the derived record implements the
/// capabilities. New formats derive from <see cref="FileFormat{T, TSelf}"/>.
/// It carries the
/// <see cref="Path"/> (configurable as <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>),
/// so a format adds only its options and its adapter.
/// </summary>
/// <remarks>
/// A derived format reports its options from <see cref="OptionValues"/> and
/// reads them back in <see cref="WithOptionValues"/>, using the keys it
/// documents. List-valued options use <see cref="BindingValues.List"/>.
/// </remarks>
/// <typeparam name="T">The value one file holds.</typeparam>
/// <typeparam name="TSelf">The deriving record, so chain methods keep their type.</typeparam>
public abstract record FileBinding<T, TSelf>
  : IFileBinding<T>,
    IBinding<T, TSelf, TSelf>,
    IAnd<TSelf, TSelf>
  where T : notnull
  where TSelf : FileBinding<T, TSelf>
{
  /// <summary>Create an empty description (no path).</summary>
  /// <exception cref="InvalidOperationException">
  /// The deriving record isn't <typeparamref name="TSelf"/>.
  /// </exception>
  protected FileBinding()
  {
    if (this is not TSelf)
      throw new InvalidOperationException(
        $"{GetType().Name} derives from FileBinding<{typeof(T).Name}, {typeof(TSelf).Name}>, "
          + $"but isn't a {typeof(TSelf).Name}; name the deriving record as TSelf."
      );
  }

  TSelf IBinding<T, TSelf, TSelf>.FormatPart => (TSelf)this;

  TSelf IBinding<T, TSelf, TSelf>.MediumPart => (TSelf)this;

  TSelf IAnd<TSelf, TSelf>.Left => (TSelf)this;

  TSelf IAnd<TSelf, TSelf>.Right => (TSelf)this;

  IBinding<T, TSelf, TSelf> IBinding<T, TSelf, TSelf>.WithValues(
    IReadOnlyDictionary<string, string> values
  ) => (TSelf)WithValues(values);

  /// <inheritdoc/>
  public abstract string Format { get; }

  /// <inheritdoc/>
  public abstract string DefaultFilePattern { get; }

  /// <inheritdoc/>
  /// <remarks>
  /// A file is overwritten whole. Whether it stages writes and whether its
  /// round trip is lossy come from <see cref="StagesWrites"/> and
  /// <see cref="LossyRoundTrip"/>, which a format overrides.
  /// </remarks>
  public BindingTraits Traits =>
    new() { StagesWrites = StagesWrites, LossyRoundTrip = LossyRoundTrip };

  /// <summary>
  /// <c>true</c> when the format's adapter stages writes on a file medium
  /// (temp file, then rename), as every row format built on
  /// <see cref="ComposedStorageAdapter{TContainer, TRow}"/> does. A remote
  /// medium that can't stage falls back to a direct write. Default <c>true</c>.
  /// </summary>
  protected virtual bool StagesWrites => true;

  /// <summary>
  /// <c>true</c> when the format's round trip can change values (CSV loses
  /// decimal precision and the null-versus-empty distinction), so <c>Auto</c>
  /// checks also run <c>AfterWrite</c> (ADR 0013). Default <c>false</c>.
  /// </summary>
  protected virtual bool LossyRoundTrip => false;

  /// <summary>The file path or URI; <c>null</c> until <see cref="AtPath"/>.</summary>
  public string? Path { get; private init; }

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values
  {
    get
    {
      var values = new Dictionary<string, string>();
      if (Path is not null)
      {
        values[BindingKeys.Path] = Path;
      }
      foreach (var (key, value) in OptionValues())
      {
        values[key] = value;
      }
      return values;
    }
  }

  /// <summary>
  /// Set the file path or URI. A relative path resolves against the data root
  /// registered with <c>UseDataRoot(…)</c>.
  /// </summary>
  public TSelf AtPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    return (TSelf)(this with { Path = path });
  }

  /// <inheritdoc/>
  public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values)
  {
    ArgumentNullException.ThrowIfNull(values);
    var self = values.TryGetValue(BindingKeys.Path, out var path)
      ? (TSelf)(this with { Path = path })
      : (TSelf)this;
    return self.WithOptionValues(values);
  }

  /// <inheritdoc/>
  public IStorageAdapter<T> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    if (Path is null)
      throw new InvalidOperationException(
        $"The {Format} binding requires AtPath(...): .Bind(b => b.{FormatMethod}().AtPath(\"…\"))."
      );
    return CreateAdapterForFile(Path, context);
  }

  /// <inheritdoc/>
  public abstract IStorageAdapter<T> CreateAdapterForFile(string filePath, BindingContext context);

  /// <summary>
  /// The format's configurable options, keyed by configuration key. Only set
  /// options need appear; <see cref="WithOptionValues"/> must accept every key
  /// the format documents.
  /// </summary>
  protected virtual IEnumerable<KeyValuePair<string, string>> OptionValues() => [];

  /// <summary>
  /// A copy with the options found in <paramref name="values"/> applied.
  /// Unknown keys are ignored; a malformed value throws, naming its key.
  /// </summary>
  protected virtual TSelf WithOptionValues(IReadOnlyDictionary<string, string> values) =>
    (TSelf)this;

  /// <summary>
  /// The storage medium for <paramref name="filePath"/>: the context's
  /// resolver, else the ambient one, else the filesystem.
  /// </summary>
  protected static IStorageMedium ResolveMedium(string filePath, BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    var resolver =
      context.Resolver ?? StorageMediumResolver.Current ?? StorageMediumResolver.Filesystem;
    return resolver.Resolve(filePath);
  }

  private string FormatMethod =>
    Format.Length == 0 ? Format : char.ToUpperInvariant(Format[0]) + Format[1..];
}
