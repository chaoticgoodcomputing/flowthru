using System.Runtime.CompilerServices;
using Flowthru.Data.Storage.EFCore.Npgsql.Internal;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Flowthru.Data.Storage.EFCore.Npgsql;

/// <summary>
/// An EF Core storage adapter for a PostgreSQL table that additionally
/// speaks Flowthru's bulk-transfer capabilities. Reads, writes, and
/// inspection behave exactly like the base EF Core item; on top of that,
/// two of these items paired in <c>AddBulkTransfer</c> negotiate the
/// <em>native</em> rung — a raw binary <c>COPY</c> byte passthrough
/// (Postgres to Postgres, no CLR rows) — and a mixed pairing still gets
/// the streaming rung, because this adapter can both stream its rows out
/// and receive rows through a transactional batch sink.
/// </summary>
/// <typeparam name="T">Entity type — must be a class configured in the supplied <see cref="DbContext"/>.</typeparam>
/// <remarks>
/// <para>
/// <strong>PostgreSQL only, checked up front.</strong> Construction
/// fails immediately when the context's provider is not Npgsql — a
/// non-PostgreSQL context cannot honour the
/// <c>postgresql/pgcopy-binary</c> pairing this adapter claims, and a
/// dishonest claim would surface as a runtime COPY failure instead of a
/// wire-up error. The probe is zero-I/O (no connection is opened).
/// </para>
/// <para>
/// <strong>Load semantics are explicit.</strong> Raw <c>COPY FROM</c>
/// appends by nature; this adapter defaults to
/// <see cref="NpgsqlBulkImportMode.Replace"/> (transactional
/// <c>TRUNCATE</c> + load) because a bulk transfer's motivating use is
/// publishing, and replace matches the EF Core item's default save
/// semantics. Pass <see cref="NpgsqlBulkImportMode.Append"/> to keep
/// existing rows. Either way the whole import — including the truncate —
/// runs in one transaction: a failed transfer rolls the target back to
/// exactly its prior state.
/// </para>
/// <para>
/// <strong>A filtered item exports nothing and accepts nothing.</strong>
/// A query customizer that filters the table
/// (<see cref="EFCoreStorageAdapter{T}.ReadsFilteredView"/>) means the item
/// reads a subset of the rows. A <c>COPY</c> of the table would carry the
/// rows the filter hides, so <see cref="SupportsBulkExport"/> is
/// <c>false</c> and a transfer from the item streams its rows instead. The
/// item is read-only, so the bulk import and the streaming sink refuse too:
/// either would replace the whole table.
/// </para>
/// <para>
/// <strong>A global query filter is honoured, not copied around.</strong>
/// When the entity has a global query filter (<c>HasQueryFilter</c>),
/// <c>Load</c> reads only the rows the filter shows, so the export declines
/// like a filtered item's, and a transfer from the item streams its rows. The
/// item stays writable: an EF Core save replaces only the rows the filter
/// shows, and so does the <see cref="NpgsqlBulkImportMode.Replace"/> import,
/// on both rungs. It deletes the visible rows through EF Core (which applies
/// the filter) instead of truncating the table, and the rows the filter hides
/// survive.
/// </para>
/// <para>
/// <strong>Pairing requirements.</strong> The COPY column list is
/// resolved from the EF model (physical names, model property order), so
/// source and target must map the entity to the same column set with the
/// same PostgreSQL types. Mismatches fail the transfer at runtime — and
/// roll back — rather than corrupting data. The eager <c>Save</c> path is
/// unaffected by the import mode; it keeps the base adapter's semantics
/// (default replace, or the supplied <c>saveFunc</c>).
/// </para>
/// </remarks>
public sealed class NpgsqlCopyStorageAdapter<T>
  : IStorageAdapter<IEnumerable<T>>,
    IHasEfficientCount,
    IHasServiceDependencies,
    ISupportsBulkExport,
    ISupportsBulkImport,
    ISupportsStagedBulkImport<IEnumerable<T>>,
    ISupportsStreamingView<T>,
    ISupportsStreamingSink<T>,
    ISupportsStagedWrite<IEnumerable<T>>,
    ISupportsProvisioning
  where T : class
{
  /// <summary>The provider identity this adapter pairs on: <c>"postgresql"</c>.</summary>
  public const string PostgresProvider = "postgresql";

  /// <summary>The wire-format identity this adapter pairs on: <c>"pgcopy-binary"</c>.</summary>
  public const string PgCopyBinaryWireFormat = "pgcopy-binary";

  private readonly EFCoreStorageAdapter<T> _inner;
  private readonly Func<DbContext> _contextFactory;
  private readonly NpgsqlBulkImportMode _importMode;
  private readonly Func<IQueryable<T>, IQueryable<T>>? _queryCustomizer;
  private readonly int _streamingBatchSize;
  private readonly NpgsqlCopyTarget _copyTarget;
  private readonly bool _globallyFiltered;

  /// <summary>
  /// Adapter over a context factory (a fresh context per operation — the
  /// COPY channels each own a dedicated connection for the duration of a
  /// transfer, so factory mode is required).
  /// </summary>
  /// <param name="contextFactory">Factory producing an Npgsql-backed DbContext per operation.</param>
  /// <param name="importMode">
  /// What a bulk transfer does to existing target rows; default
  /// <see cref="NpgsqlBulkImportMode.Replace"/>. See the type remarks.
  /// </param>
  /// <param name="allowEmptyData">If <c>true</c>, an empty table passes pre-flight inspection.</param>
  /// <param name="queryCustomizer">Optional query transformation applied to reads (eager and streaming).</param>
  /// <param name="saveFunc">Optional eager-save delegate (defaults to the base adapter's replace).</param>
  /// <param name="streamingBatchSize">Rows per batch on the streaming rung's sink (default 2000).</param>
  /// <exception cref="InvalidOperationException">
  /// The context's provider is not Npgsql, the entity is not configured,
  /// or the entity is not mapped to a physical table.
  /// </exception>
  public NpgsqlCopyStorageAdapter(
    Func<DbContext> contextFactory,
    NpgsqlBulkImportMode importMode = NpgsqlBulkImportMode.Replace,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, IEnumerable<T>, CancellationToken, Task>? saveFunc = null,
    int streamingBatchSize = 2000
  )
  {
    _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    _inner = new EFCoreStorageAdapter<T>(contextFactory, allowEmptyData, queryCustomizer, saveFunc);
    _importMode = importMode;
    _queryCustomizer = queryCustomizer;
    _streamingBatchSize = streamingBatchSize;

    // Feature-detect the provider and resolve the physical COPY target
    // from the EF model. Both are metadata-only — no connection opens —
    // so a mis-wired adapter fails at construction, not at first
    // transfer.
    using var context = contextFactory();
    EnsureNpgsqlProvider(context);
    _copyTarget = NpgsqlCopyTarget.Resolve(context, typeof(T));
    _globallyFiltered =
      context.Model.FindEntityType(typeof(T))!.GetRootType().GetDeclaredQueryFilters().Count > 0;
  }

  /// <summary>The wrapped EF Core adapter — exposed for advanced consumers and tests.</summary>
  public EFCoreStorageAdapter<T> Inner => _inner;

  /// <summary>The resolved COPY target (table, columns, statements) — exposed for tests.</summary>
  internal NpgsqlCopyTarget CopyTarget => _copyTarget;

  // ── IStorageAdapter (forwarded to the base EF Core adapter) ───────────

  /// <inheritdoc/>
  public StorageTraits Traits => _inner.Traits;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies =>
    ((IHasServiceDependencies)_inner).ServiceDependencies;

  /// <inheritdoc/>
  public FlowIO<IEnumerable<T>> Load() => _inner.Load();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(IEnumerable<T> data) => _inner.Save(data);

  /// <inheritdoc/>
  /// <remarks>
  /// A step's write stages through the base EF Core adapter, as a
  /// transaction. Bulk transfers (<c>COPY</c> and the streaming sink) don't
  /// go through a step's save: they already load in one transaction and roll
  /// it back when a streamed check fails.
  /// </remarks>
  public bool CanStage => _inner.CanStage;

  /// <inheritdoc/>
  public FlowIO<IStagedWrite<IEnumerable<T>>> Stage(IEnumerable<T> data) => _inner.Stage(data);

  /// <inheritdoc/>
  public FlowIO<bool> Exists() => _inner.Exists();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) => _inner.ProbeSample(sampleSize);

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() => _inner.ProbeAllRows();

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() => _inner.ProbeWriteTarget();

  /// <inheritdoc/>
  public StorageNamespace? Namespace => _inner.Namespace;

  /// <inheritdoc/>
  public FlowIO<ProvisionResult> Provision() => _inner.Provision();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() => _inner.IdentifyNamespace();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    _inner.DropNamespace(expectedObjectId);

  /// <inheritdoc/>
  public StorageTable? Table => _inner.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => _inner.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => _inner.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    _inner.DropTable(table, expectedObjectId);

  /// <inheritdoc/>
  FlowIO<int> IHasEfficientCount.GetCountAsync() => ((IHasEfficientCount)_inner).GetCountAsync();

  /// <summary>
  /// The table's fingerprint by <paramref name="columnName"/>
  /// (<see cref="EFCoreFingerprint"/>), over what <c>Load</c> reads: the
  /// query customizer and the entity's global query filters apply.
  /// </summary>
  internal FlowIO<string> ComputeFingerprint(string columnName) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        await using var context = _contextFactory();
        IQueryable<T> view = context.Set<T>().AsNoTracking();
        if (_queryCustomizer is not null)
          view = _queryCustomizer(view);
        return await EFCoreFingerprint.ComputeAsync(view, columnName, ct).ConfigureAwait(false);
      },
      source: $"NpgsqlCopyStorageAdapter.Fingerprint[{typeof(T).Name}]"
    );

  // ── Bulk-transfer pairing identity (zero-I/O metadata) ────────────────

  /// <inheritdoc/>
  public string BulkProvider => PostgresProvider;

  /// <inheritdoc/>
  public string BulkWireFormat => PgCopyBinaryWireFormat;

  /// <inheritdoc/>
  /// <remarks>
  /// <c>false</c> when the query customizer or a global query filter
  /// filters the table: a <c>COPY</c> of the table would carry rows the item
  /// doesn't show.
  /// </remarks>
  public bool SupportsBulkExport => !_inner.ReadsFilteredView && !_globallyFiltered;

  // ── Native rung channels ──────────────────────────────────────────────

  /// <inheritdoc/>
  /// <remarks>
  /// Opens <c>COPY &lt;table&gt; (&lt;columns&gt;) TO STDOUT (FORMAT BINARY)</c>
  /// on a dedicated connection. The returned stream owns the connection
  /// and cancels the COPY if disposed before end-of-stream.
  /// </remarks>
  public FlowIO<Stream> OpenBulkExport() =>
    _inner.ReadsFilteredView
      ? Refuse<Stream>(
        "OpenBulkExport",
        $"'{typeof(T).Name}' can't export: it reads a subset of the table through WithQuery(…), "
          + "and a COPY would carry every row."
      )
    : _globallyFiltered
      ? Refuse<Stream>(
        "OpenBulkExport",
        $"'{typeof(T).Name}' can't export: its global query filter hides some of the table's "
          + "rows, and a COPY would carry every row."
      )
    : FlowIO.LiftAsync<Stream>(
      async ct =>
      {
        var context = _contextFactory();
        try
        {
          var connection = (NpgsqlConnection)context.Database.GetDbConnection();
          await connection.OpenAsync(ct).ConfigureAwait(false);
          var copy = await connection
            .BeginRawBinaryCopyAsync(_copyTarget.ExportSql, ct)
            .ConfigureAwait(false);
          return new NpgsqlRawCopyExportStream(copy, context);
        }
        catch
        {
          await context.DisposeAsync().ConfigureAwait(false);
          throw;
        }
      },
      source: $"NpgsqlCopyStorageAdapter.OpenBulkExport[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// Opens a dedicated connection, begins a transaction, applies the
  /// import mode (<see cref="NpgsqlBulkImportMode.Replace"/> truncates
  /// inside the transaction, or deletes only the visible rows when the entity
  /// has a global query filter), and starts
  /// <c>COPY &lt;table&gt; (&lt;columns&gt;) FROM STDIN (FORMAT BINARY)</c>.
  /// The returned channel commits only on
  /// <see cref="BulkImportChannel.CompleteAsync"/>; disposal without
  /// completion cancels the COPY and rolls everything back.
  /// </remarks>
  public FlowIO<BulkImportChannel> OpenBulkImport() =>
    OpenImport<BulkImportChannel>(
      "OpenBulkImport",
      (copy, transaction, context) => new NpgsqlRawCopyImportChannel(copy, transaction, context)
    );

  /// <inheritdoc/>
  /// <remarks>
  /// As <see cref="OpenBulkImport"/>, but staging the channel finishes the
  /// <c>COPY</c> and leaves its transaction open: the staged import reads the
  /// table inside it, publishing commits it, and discarding rolls it back.
  /// </remarks>
  public FlowIO<StagedBulkImportChannel<IEnumerable<T>>> OpenStagedBulkImport() =>
    OpenImport<StagedBulkImportChannel<IEnumerable<T>>>(
      "OpenStagedBulkImport",
      (copy, transaction, context) =>
        new NpgsqlRawCopyStagedImportChannel<T>(copy, transaction, context, ReadStagedAsync)
    );

  /// <summary>
  /// Open a dedicated connection, begin a transaction, apply the import
  /// mode, and start the raw binary <c>COPY … FROM STDIN</c>, handing all
  /// three to <paramref name="channel"/>, which owns them from then on.
  /// </summary>
  private FlowIO<TChannel> OpenImport<TChannel>(
    string operation,
    Func<NpgsqlRawCopyStream, NpgsqlTransaction, DbContext, TChannel> channel
  ) =>
    _inner.ReadsFilteredView
      ? Refuse<TChannel>(
        operation,
        $"'{typeof(T).Name}' is read-only: {ReadOnlyBecause}. Nothing was written."
      )
      : FlowIO.LiftAsync<TChannel>(
        async ct =>
        {
          var context = _contextFactory();
          NpgsqlTransaction? transaction = null;
          try
          {
            var connection = (NpgsqlConnection)context.Database.GetDbConnection();
            await connection.OpenAsync(ct).ConfigureAwait(false);
            transaction = await connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            if (_importMode == NpgsqlBulkImportMode.Replace && _globallyFiltered)
            {
              // EF Core applies the global query filter to the delete, so the
              // rows the filter hides survive.
              await context.Database.UseTransactionAsync(transaction, ct).ConfigureAwait(false);
              await context.Set<T>().ExecuteDeleteAsync(ct).ConfigureAwait(false);
            }
            else if (_importMode == NpgsqlBulkImportMode.Replace)
            {
              var truncate = new NpgsqlCommand(_copyTarget.TruncateSql, connection, transaction);
              await using (truncate.ConfigureAwait(false))
              {
                await truncate.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
              }
            }

            var copy = await connection
              .BeginRawBinaryCopyAsync(_copyTarget.ImportSql, ct)
              .ConfigureAwait(false);
            return channel(copy, transaction, context);
          }
          catch
          {
            if (transaction is not null)
            {
              try
              {
                await transaction.RollbackAsync(CancellationToken.None).ConfigureAwait(false);
              }
              catch
              { /* connection teardown below aborts server-side */
              }
              try
              {
                await transaction.DisposeAsync().ConfigureAwait(false);
              }
              catch
              { /* best-effort */
              }
            }
            await context.DisposeAsync().ConfigureAwait(false);
            throw;
          }
        },
        source: $"NpgsqlCopyStorageAdapter.{operation}[{typeof(T).Name}]"
      );

  /// <summary>
  /// What a staged import left in the table, read inside its transaction the
  /// way <see cref="Load"/> reads the table.
  /// </summary>
  private async Task<IEnumerable<T>> ReadStagedAsync(
    DbContext context,
    NpgsqlTransaction transaction,
    CancellationToken ct
  )
  {
    if (context.Database.CurrentTransaction is null)
      await context.Database.UseTransactionAsync(transaction, ct).ConfigureAwait(false);
    context.ChangeTracker.Clear();
    IQueryable<T> query = context.Set<T>().AsNoTracking();
    if (_queryCustomizer is not null)
      query = _queryCustomizer(query);
    return await query.ToListAsync(ct).ConfigureAwait(false);
  }

  // ── Streaming rung capabilities ───────────────────────────────────────

  /// <inheritdoc/>
  public bool SupportsStreaming => true;

  /// <inheritdoc/>
  /// <remarks>
  /// Streams rows through EF Core's async cursor
  /// (<c>AsNoTracking().AsAsyncEnumerable()</c>) on a per-open context —
  /// O(batch) memory, no whole-table materialisation.
  /// </remarks>
  public FlowSource<T> OpenStreamingSource() => FlowSource.Lift<T>(StreamRows);

  /// <inheritdoc/>
  /// <remarks>
  /// A filtered item is read-only: its sink fails when opened, before it
  /// touches the table.
  /// </remarks>
  public IFlowSink<T> OpenStreamingSink() =>
    _inner.ReadsFilteredView
      ? new RefusingSink<T>(
        $"'{typeof(T).Name}' is read-only: {ReadOnlyBecause}. Nothing was written."
      )
      : new NpgsqlStreamingSink<T>(
        _contextFactory,
        _importMode,
        _copyTarget.TruncateSql,
        _streamingBatchSize,
        replaceVisibleRowsOnly: _globallyFiltered
      );

  private const string ReadOnlyBecause =
    "its query customizer filters the table with WithQuery(…), and a bulk load would replace "
    + "the whole table, rows the filter hides included";

  private static FlowIO<A> Refuse<A>(string operation, string message) =>
    FlowIO.Fail<A>(
      new RuntimeError.External(
        $"NpgsqlCopyStorageAdapter.{operation}[{typeof(T).Name}]",
        new InvalidOperationException(message)
      )
    );

  // ── Internals ─────────────────────────────────────────────────────────

  private async IAsyncEnumerable<T> StreamRows([EnumeratorCancellation] CancellationToken ct)
  {
    var context = _contextFactory();
    await using var _ = context.ConfigureAwait(false);

    IQueryable<T> query = context.Set<T>().AsNoTracking();
    if (_queryCustomizer is not null)
      query = _queryCustomizer(query);

    await foreach (var row in query.AsAsyncEnumerable().WithCancellation(ct).ConfigureAwait(false))
    {
      yield return row;
    }
  }

  /// <summary>
  /// Fail construction when the context is not Npgsql-backed. The probe
  /// type-tests the provider-built connection object — created but never
  /// opened, so the check is zero-I/O.
  /// </summary>
  private static void EnsureNpgsqlProvider(DbContext context)
  {
    string providerName;
    try
    {
      providerName = context.Database.ProviderName ?? "unknown";
    }
    catch
    {
      providerName = "unknown";
    }

    System.Data.Common.DbConnection connection;
    try
    {
      connection = context.Database.GetDbConnection();
    }
    catch (Exception ex)
    {
      throw new InvalidOperationException(
        $"NpgsqlCopyStorageAdapter<{typeof(T).Name}> requires a relational, Npgsql-backed "
          + $"DbContext, but '{context.GetType().Name}' (provider '{providerName}') exposes no "
          + "relational connection.",
        ex
      );
    }

    if (connection is not NpgsqlConnection)
    {
      throw new InvalidOperationException(
        $"NpgsqlCopyStorageAdapter<{typeof(T).Name}> requires a DbContext backed by the Npgsql "
          + $"PostgreSQL provider, but '{context.GetType().Name}' uses '{providerName}' "
          + $"(connection type '{connection.GetType().Name}'). Only PostgreSQL can honour the "
          + $"'{PostgresProvider}/{PgCopyBinaryWireFormat}' bulk-transfer pairing this adapter "
          + "claims — use the base EFCore item for other providers."
      );
    }
  }
}
