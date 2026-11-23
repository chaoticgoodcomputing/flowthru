using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Csv;

namespace Flowthru.Data.Catalog;

/// <summary>
/// CSV binding description: a CSV file of <typeparamref name="TRow"/> rows.
/// Built with <c>.Bind(b =&gt; b.Csv().AtPath(…))</c>; inspecting it performs
/// no I/O.
/// </summary>
/// <remarks>
/// <see cref="Path"/> is configurable as <c>Flowthru:Catalog:&lt;Label&gt;:Path</c>.
/// </remarks>
public sealed record CsvBinding<TRow> : IBinding<IEnumerable<TRow>>
  where TRow : notnull, IFlatSchema, ITextSerializable
{
  internal CsvBinding() { }

  /// <inheritdoc/>
  public string Format => "csv";

  /// <summary>The file path or URI; <c>null</c> until <see cref="AtPath"/>.</summary>
  public string? Path { get; private init; }

  /// <summary>
  /// Null sentinels for nullable properties; <c>null</c> means the default
  /// (<c>[""]</c>).
  /// </summary>
  public IReadOnlyList<string>? NullValues { get; private init; }

  /// <inheritdoc/>
  public IReadOnlyDictionary<string, string> Values =>
    Path is null
      ? new Dictionary<string, string>()
      : new Dictionary<string, string> { [BindingKeys.Path] = Path };

  /// <summary>
  /// Set the file path or URI. A relative path resolves against the data root
  /// registered with <c>UseDataRoot(…)</c>.
  /// </summary>
  public CsvBinding<TRow> AtPath(string path)
  {
    if (string.IsNullOrWhiteSpace(path))
      throw new ArgumentException("Path cannot be null or whitespace.", nameof(path));
    return this with { Path = path };
  }

  /// <summary>
  /// Null sentinels for nullable properties. The first entry is also how a
  /// null is written. Defaults to <c>[""]</c>.
  /// </summary>
  public CsvBinding<TRow> WithNullValues(IReadOnlyList<string> nullValues)
  {
    ArgumentNullException.ThrowIfNull(nullValues);
    return this with { NullValues = nullValues };
  }

  /// <inheritdoc/>
  public IBinding<IEnumerable<TRow>> WithValues(IReadOnlyDictionary<string, string> values) =>
    values.TryGetValue(BindingKeys.Path, out var path) ? this with { Path = path } : this;

  /// <inheritdoc/>
  public IStorageAdapter<IEnumerable<TRow>> CreateAdapter(BindingContext context)
  {
    ArgumentNullException.ThrowIfNull(context);
    if (Path is null)
      throw new InvalidOperationException(
        "Csv binding requires AtPath(...): .Bind(b => b.Csv().AtPath(\"…\"))."
      );
    var format = NullValues is null
      ? new CsvFormatSerializer<TRow>()
      : new CsvFormatSerializer<TRow>(NullValues);
    var resolver =
      context.Resolver ?? StorageMediumResolver.Current ?? StorageMediumResolver.Filesystem;
    return new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
      resolver.Resolve(Path),
      format,
      new EnumerableContainerAdapter<TRow>()
    );
  }
}
