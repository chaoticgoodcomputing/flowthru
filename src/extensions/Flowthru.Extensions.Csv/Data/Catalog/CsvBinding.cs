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
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: <c>Path</c>, and
/// <c>NullValues</c> as a configuration array (<c>NullValues:0</c>,
/// <c>NullValues:1</c>, …), which replaces the code's list whole.
/// </remarks>
public sealed record CsvBinding<TRow>
  : FileBinding<IEnumerable<TRow>, CsvBinding<TRow>>,
    IStreamableBinding<TRow>
  where TRow : notnull, IFlatSchema, ITextSerializable
{
  /// <summary>Configuration key of <see cref="NullValues"/>.</summary>
  public const string NullValuesKey = "NullValues";

  internal CsvBinding() { }

  /// <inheritdoc/>
  public override string Format => "csv";

  /// <inheritdoc/>
  /// <remarks>CSV stores every value as text: decimals lose precision and null reads back as empty (or as a null marker). So <c>Auto</c> checks also run after write (ADR 0013).</remarks>
  protected override bool LossyRoundTrip => true;

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.csv";

  /// <summary>
  /// Null sentinels for nullable properties; <c>null</c> means the default
  /// (<c>[""]</c>).
  /// </summary>
  public IReadOnlyList<string>? NullValues { get; private init; }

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
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues() =>
    NullValues is null ? [] : BindingValues.List(NullValuesKey, NullValues);

  /// <inheritdoc/>
  protected override CsvBinding<TRow> WithOptionValues(
    IReadOnlyDictionary<string, string> values
  ) => this with { NullValues = BindingValues.GetList(values, NullValuesKey) ?? NullValues };

  /// <summary>Stream the file's rows, one batch at a time.</summary>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) =>
    (ISupportsStreamingView<TRow>)CreateAdapter(context);

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapterForFile(
    string filePath,
    BindingContext context
  )
  {
    var format = NullValues is null
      ? new CsvFormatSerializer<TRow>()
      : new CsvFormatSerializer<TRow>(NullValues);
    return new ComposedStorageAdapter<IEnumerable<TRow>, TRow>(
      ResolveMedium(filePath, context),
      format,
      new EnumerableContainerAdapter<TRow>()
    );
  }
}
