using System.Globalization;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Data.Storage.EFCore.Npgsql.Internal;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// PostgreSQL table binding: an EF Core table that also pairs natively in
/// <c>AddBulkTransfer</c> (two of these move data as a raw binary
/// <c>COPY</c>). Built with
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().NpgsqlTable())</c>; inspecting
/// it performs no I/O.
/// </summary>
/// <remarks>
/// Beyond staging, a PostgreSQL table streams its reads and writes
/// (<c>.Streamable()</c>, <c>.StreamingSink()</c>) and moves rows in bulk
/// (<c>.BulkExportable()</c>, <c>.BulkImportable()</c>), so its in-place view
/// can be either end of <c>AddBulkTransfer(source.InPlace(), target.InPlace())</c>.
/// A bulk import stages inside its transaction, so the target's write checks
/// judge the imported rows before they are committed.
/// Configurable under <c>Flowthru:Catalog:&lt;Label&gt;</c>:
/// <c>AllowEmpty</c>, <c>ImportMode</c> (<c>Replace</c> or <c>Append</c>)
/// and <c>StreamingBatchSize</c>. The context factory registered in DI must
/// use the Npgsql provider; any other provider fails when the item binds.
/// </remarks>
/// <typeparam name="TRow">The entity type, configured in <typeparamref name="TContext"/>.</typeparam>
/// <typeparam name="TContext">The EF Core context.</typeparam>
public sealed record NpgsqlTableBinding<TRow, TContext>
  : EFCoreBinding<IEnumerable<TRow>, TRow, TContext, NpgsqlTableBinding<TRow, TContext>>,
    IStreamableBinding<TRow>,
    IStreamingSinkBinding<TRow>,
    IBulkExportBinding,
    IStagedBulkImportBinding<IEnumerable<TRow>>
  where TRow : class
  where TContext : DbContext
{
  /// <summary>Configuration key of <see cref="ImportMode"/>.</summary>
  public const string ImportModeKey = "ImportMode";

  /// <summary>Configuration key of <see cref="StreamingBatchSize"/>.</summary>
  public const string StreamingBatchSizeKey = "StreamingBatchSize";

  internal NpgsqlTableBinding() { }

  /// <inheritdoc/>
  protected override NpgsqlTableBinding<TRow, TContext> Self => this;

  /// <inheritdoc/>
  public override string Format => "npgsql-table";

  /// <inheritdoc/>
  /// <remarks>
  /// <see cref="NpgsqlBulkImportMode.Append"/> keeps the rows already in the
  /// table, so <c>Auto</c> checks also run after write. A custom save that
  /// appends or merges (declared to <c>WithSave</c>) does the same.
  /// </remarks>
  public override BindingTraits Traits =>
    base.Traits.WriteMode == WriteMode.Overwrite && ImportMode == NpgsqlBulkImportMode.Append
      ? base.Traits with
      {
        WriteMode = WriteMode.Append,
      }
      : base.Traits;

  /// <summary>
  /// What a bulk transfer does to rows already in the table. Defaults to
  /// <see cref="NpgsqlBulkImportMode.Replace"/>.
  /// </summary>
  public NpgsqlBulkImportMode ImportMode { get; private init; } = NpgsqlBulkImportMode.Replace;

  /// <summary>
  /// Rows per batch when the table receives a streaming bulk transfer.
  /// Defaults to 2000.
  /// </summary>
  public int StreamingBatchSize { get; private init; } = 2000;

  /// <summary>
  /// What a bulk transfer does to rows already in this table:
  /// <see cref="NpgsqlBulkImportMode.Replace"/> (default; a transactional
  /// <c>TRUNCATE</c> and load) or <see cref="NpgsqlBulkImportMode.Append"/>.
  /// Ordinary step writes keep the default save, or <c>WithSave</c>.
  /// </summary>
  public NpgsqlTableBinding<TRow, TContext> WithImportMode(NpgsqlBulkImportMode importMode) =>
    this with
    {
      ImportMode = importMode,
    };

  /// <summary>
  /// Rows per batch when this item receives a streaming bulk transfer
  /// (default 2000). The native <c>COPY</c> path moves bytes and ignores it.
  /// </summary>
  public NpgsqlTableBinding<TRow, TContext> WithStreamingBatchSize(int batchSize)
  {
    ArgumentOutOfRangeException.ThrowIfLessThan(batchSize, 1);
    return this with { StreamingBatchSize = batchSize };
  }

  /// <inheritdoc/>
  protected override IEnumerable<KeyValuePair<string, string>> OptionValues() =>
    [
      new(ImportModeKey, ImportMode.ToString()),
      new(StreamingBatchSizeKey, StreamingBatchSize.ToString(CultureInfo.InvariantCulture)),
    ];

  /// <inheritdoc/>
  protected override IEnumerable<string> OptionKeys() => [ImportModeKey, StreamingBatchSizeKey];

  /// <inheritdoc/>
  protected override NpgsqlTableBinding<TRow, TContext> WithOptionValues(
    IReadOnlyDictionary<string, string> values
  )
  {
    var self = this;
    if (values.TryGetValue(ImportModeKey, out var mode))
    {
      self = self with { ImportMode = ParseImportMode(mode) };
    }
    if (values.TryGetValue(StreamingBatchSizeKey, out var size))
    {
      self = self with
      {
        StreamingBatchSize = BindingValues.ParsePositiveInt(StreamingBatchSizeKey, size),
      };
    }
    return self;
  }

  /// <inheritdoc/>
  protected override IStorageAdapter<IEnumerable<TRow>> CreateAdapter(
    IDbContextFactory<TContext> contextFactory,
    BindingContext context
  )
  {
    var table = new NpgsqlCopyStorageAdapter<TRow>(
      () => contextFactory.CreateDbContext(),
      ImportMode,
      AllowEmptyData,
      QueryCustomizer,
      UntypedSaveFunc,
      StreamingBatchSize
    );
    return FingerprintSelector is { } column
      ? new FingerprintingNpgsqlCopyStorageAdapter<TRow>(table, column)
      : table;
  }

  /// <inheritdoc/>
  public ISupportsStreamingView<TRow> CreateStreamingView(BindingContext context) =>
    Capability<ISupportsStreamingView<TRow>>(context);

  /// <inheritdoc/>
  public ISupportsStreamingSink<TRow> CreateStreamingSink(BindingContext context) =>
    Capability<ISupportsStreamingSink<TRow>>(context);

  /// <inheritdoc/>
  public ISupportsBulkExport CreateBulkExport(BindingContext context) =>
    Capability<ISupportsBulkExport>(context);

  /// <inheritdoc/>
  public ISupportsBulkImport CreateBulkImport(BindingContext context) =>
    Capability<ISupportsBulkImport>(context);

  /// <inheritdoc/>
  public ISupportsStagedBulkImport<IEnumerable<TRow>> CreateStagedBulkImport(
    BindingContext context
  ) => Capability<ISupportsStagedBulkImport<IEnumerable<TRow>>>(context);

  private static NpgsqlBulkImportMode ParseImportMode(string text) =>
    Enum.TryParse<NpgsqlBulkImportMode>(text.Trim(), ignoreCase: true, out var mode)
    && Enum.IsDefined(mode)
      ? mode
      : throw BindingValues.Malformed(
        ImportModeKey,
        text,
        $"one of {string.Join(", ", Enum.GetNames<NpgsqlBulkImportMode>())}"
      );
}
