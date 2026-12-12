using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Csv;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The CSV format: a file of <typeparamref name="TRow"/> rows, one per line
/// under a header. Built with <c>.Bind(b =&gt; b.Csv().OnLocal(…).At(…))</c>, options
/// first (<c>b.Csv().WithNullValues(["", "NA"]).OnLocal(…).At(…)</c>); inspecting it
/// performs no I/O. It streams reads (<c>.Streamable()</c>) and stages writes
/// on a medium that can (<c>.Staged()</c>).
/// </summary>
/// <remarks>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: the location's
/// keys (<c>Path</c> for a local file), and <c>NullValues</c> as a
/// configuration array (<c>NullValues:0</c>, <c>NullValues:1</c>, …), which
/// replaces the code's list whole.
/// </remarks>
public sealed record CsvFormat<TRow>
  : FileFormat<IEnumerable<TRow>, CsvFormat<TRow>>,
    IStreamableBinding<TRow>,
    IStagedWriteBinding<IEnumerable<TRow>>
  where TRow : notnull, IFlatSchema, ITextSerializable
{
  /// <summary>Configuration key of <see cref="NullValues"/>.</summary>
  public const string NullValuesKey = "NullValues";

  internal CsvFormat() { }

  /// <inheritdoc/>
  protected override CsvFormat<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "csv";

  /// <inheritdoc/>
  public override ByteEncoding ByteEncoding => new ByteEncoding.Csv();

  /// <inheritdoc/>
  /// <remarks>CSV stores every value as text: decimals lose precision and null reads back as empty (or as a null marker). So <c>Auto</c> checks also run after write.</remarks>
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
  public CsvFormat<TRow> WithNullValues(IReadOnlyList<string> nullValues)
  {
    ArgumentNullException.ThrowIfNull(nullValues);
    return this with { NullValues = nullValues };
  }

  /// <inheritdoc/>
  public override IReadOnlyList<string> AcceptedKeys => [NullValuesKey];

  /// <inheritdoc/>
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues() =>
    NullValues is null ? [] : BindingValues.List(NullValuesKey, NullValues);

  /// <inheritdoc/>
  protected override CsvFormat<TRow> WithOptionValues(IReadOnlyDictionary<string, string> values) =>
    this with
    {
      NullValues = BindingValues.GetList(values, NullValuesKey) ?? NullValues,
    };

  /// <inheritdoc/>
  public override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IStorageMedium medium,
    BindingContext context
  ) => Composed(medium);

  /// <summary>Stream the file's rows, one batch at a time.</summary>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) =>
    Composed(MediumOf(context));

  /// <summary>Write the file aside, then publish or discard it.</summary>
  public ISupportsStagedWrite<IEnumerable<TRow>> CreateStagedWrite(BindingContext context) =>
    Composed(MediumOf(context));

  private ComposedStorageAdapter<IEnumerable<TRow>, TRow> Composed(IStorageMedium medium) =>
    new(
      medium,
      NullValues is null
        ? new CsvFormatSerializer<TRow>()
        : new CsvFormatSerializer<TRow>(NullValues),
      new EnumerableContainerAdapter<TRow>()
    );
}
