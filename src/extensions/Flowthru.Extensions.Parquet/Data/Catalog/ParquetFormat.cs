using System.Globalization;
using System.IO.Compression;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.Parquet;
using Parquet;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The Parquet format: a Parquet file of <typeparamref name="TRow"/> rows.
/// Built with <c>.Bind(b =&gt; b.Parquet().OnLocal(…).At(…))</c>, options first
/// (<c>b.Parquet().WithOptions(…).OnLocal(…).At(…)</c>); inspecting it performs no
/// I/O. It streams reads (<c>.Streamable()</c>) and stages writes on a medium
/// that can (<c>.Staged()</c>).
/// </summary>
/// <remarks>
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>: the location's
/// keys (<c>Path</c> for a local file), and
/// each <see cref="ParquetItemOptions{TRow}"/> property by its name
/// (<c>RowGroupSize</c>, <c>CompressionMethod</c>, <c>CompressionLevel</c>,
/// <c>UseDictionaryEncoding</c>, …). A configured option starts from the
/// code's options, or the defaults when the code set none.
/// </remarks>
public sealed record ParquetFormat<TRow>
  : FileFormat<IEnumerable<TRow>, ParquetFormat<TRow>>,
    IStreamableBinding<TRow>,
    IStagedWriteBinding<IEnumerable<TRow>>
  where TRow : notnull, IFlatSchema, IBinarySerializable
{
  internal ParquetFormat() { }

  /// <inheritdoc/>
  protected override ParquetFormat<TRow> Self => this;

  /// <inheritdoc/>
  public override string Format => "parquet";

  /// <inheritdoc/>
  public override ByteEncoding ByteEncoding => new ByteEncoding.Parquet();

  /// <inheritdoc/>
  public override string DefaultFilePattern => "*.parquet";

  /// <summary>
  /// Performance and behaviour tuning; <c>null</c> means the defaults (Snappy
  /// compression, 1 000 000-row groups, dictionary encoding enabled).
  /// </summary>
  public ParquetItemOptions<TRow>? Options { get; private init; }

  /// <summary>
  /// Tune compression, row-group size, encodings and type mapping. Defaults:
  /// Snappy compression, 1 000 000-row groups, dictionary encoding enabled.
  /// </summary>
  public ParquetFormat<TRow> WithOptions(ParquetItemOptions<TRow> options)
  {
    ArgumentNullException.ThrowIfNull(options);
    return this with { Options = options };
  }

  /// <inheritdoc/>
  /// <remarks>One key per tuning option (<see cref="ParquetItemOptions{TRow}"/>).</remarks>
  public override IReadOnlyList<string> AcceptedKeys => OptionCodecs.Select(c => c.Key).ToList();

  /// <inheritdoc/>
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues() =>
    Options is null
      ? []
      : OptionCodecs.Select(c => new KeyValuePair<string, string>(c.Key, c.Read(Options)));

  /// <inheritdoc/>
  protected override ParquetFormat<TRow> WithOptionValues(
    IReadOnlyDictionary<string, string> values
  )
  {
    var options = Options;
    foreach (var codec in OptionCodecs)
    {
      if (values.TryGetValue(codec.Key, out var text))
      {
        options = codec.Write(options ?? new ParquetItemOptions<TRow>(), Parse(codec, text));
      }
    }
    return options == Options ? this : this with { Options = options };
  }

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
    new(medium, new ParquetFormatSerializer<TRow>(Options), new EnumerableContainerAdapter<TRow>());

  private static object Parse(OptionCodec codec, string text)
  {
    try
    {
      return codec.Parse(text);
    }
    catch (Exception e) when (e is FormatException or OverflowException or ArgumentException)
    {
      throw new InvalidOperationException(
        $"Parquet option '{codec.Key}' has the value '{text}', which isn't a valid {codec.TypeName}.",
        e
      );
    }
  }

  private sealed record OptionCodec(
    string Key,
    string TypeName,
    Func<ParquetItemOptions<TRow>, string> Read,
    Func<string, object> Parse,
    Func<ParquetItemOptions<TRow>, object, ParquetItemOptions<TRow>> Write
  );

  private static OptionCodec Int(
    string key,
    Func<ParquetItemOptions<TRow>, int> get,
    Func<ParquetItemOptions<TRow>, int, ParquetItemOptions<TRow>> set
  ) =>
    new(
      key,
      "integer",
      o => get(o).ToString(CultureInfo.InvariantCulture),
      t => int.Parse(t, NumberStyles.Integer, CultureInfo.InvariantCulture),
      (o, v) => set(o, (int)v)
    );

  private static OptionCodec Bool(
    string key,
    Func<ParquetItemOptions<TRow>, bool> get,
    Func<ParquetItemOptions<TRow>, bool, ParquetItemOptions<TRow>> set
  ) =>
    new(
      key,
      "boolean",
      o => get(o) ? "true" : "false",
      t => bool.Parse(t.Trim()),
      (o, v) => set(o, (bool)v)
    );

  private static OptionCodec EnumOf<TEnum>(
    string key,
    Func<ParquetItemOptions<TRow>, TEnum> get,
    Func<ParquetItemOptions<TRow>, TEnum, ParquetItemOptions<TRow>> set
  )
    where TEnum : struct, System.Enum =>
    new(
      key,
      $"{typeof(TEnum).Name} ({string.Join(", ", System.Enum.GetNames<TEnum>())})",
      o => get(o).ToString(),
      t =>
        System.Enum.TryParse<TEnum>(t, ignoreCase: true, out var v) && System.Enum.IsDefined(v)
          ? v
          : throw new FormatException(),
      (o, v) => set(o, (TEnum)v)
    );

  private static readonly IReadOnlyList<OptionCodec> OptionCodecs =
  [
    Int(
      nameof(ParquetItemOptions<TRow>.RowGroupSize),
      o => o.RowGroupSize,
      (o, v) => o with { RowGroupSize = v }
    ),
    EnumOf<CompressionMethod>(
      nameof(ParquetItemOptions<TRow>.CompressionMethod),
      o => o.CompressionMethod,
      (o, v) => o with { CompressionMethod = v }
    ),
    EnumOf<CompressionLevel>(
      nameof(ParquetItemOptions<TRow>.CompressionLevel),
      o => o.CompressionLevel,
      (o, v) => o with { CompressionLevel = v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseDictionaryEncoding),
      o => o.UseDictionaryEncoding,
      (o, v) => o with { UseDictionaryEncoding = v }
    ),
    new(
      nameof(ParquetItemOptions<TRow>.DictionaryEncodingThreshold),
      "number",
      o => o.DictionaryEncodingThreshold.ToString("R", CultureInfo.InvariantCulture),
      t => double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture),
      (o, v) => o with { DictionaryEncodingThreshold = (double)v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseDeltaBinaryPackedEncoding),
      o => o.UseDeltaBinaryPackedEncoding,
      (o, v) => o with { UseDeltaBinaryPackedEncoding = v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseDateOnlyForDates),
      o => o.UseDateOnlyForDates,
      (o, v) => o with { UseDateOnlyForDates = v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseTimeOnlyForTimeMillis),
      o => o.UseTimeOnlyForTimeMillis,
      (o, v) => o with { UseTimeOnlyForTimeMillis = v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseTimeOnlyForTimeMicros),
      o => o.UseTimeOnlyForTimeMicros,
      (o, v) => o with { UseTimeOnlyForTimeMicros = v }
    ),
    Bool(
      nameof(ParquetItemOptions<TRow>.UseBigDecimal),
      o => o.UseBigDecimal,
      (o, v) => o with { UseBigDecimal = v }
    ),
    Int(
      nameof(ParquetItemOptions<TRow>.MaximumSmallPoolFreeBytes),
      o => o.MaximumSmallPoolFreeBytes,
      (o, v) => o with { MaximumSmallPoolFreeBytes = v }
    ),
    Int(
      nameof(ParquetItemOptions<TRow>.MaximumLargePoolFreeBytes),
      o => o.MaximumLargePoolFreeBytes,
      (o, v) => o with { MaximumLargePoolFreeBytes = v }
    ),
  ];
}
