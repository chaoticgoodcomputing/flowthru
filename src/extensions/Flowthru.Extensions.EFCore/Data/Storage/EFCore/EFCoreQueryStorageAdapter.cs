using System.Data;
using System.Data.Common;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Prelude;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Data.Storage.EFCore;

/// <summary>
/// Storage adapter that surfaces a deferred <see cref="DbQuery{T}"/>
/// handle as <see cref="IEnumerable{T}"/>. Eager reads happen on the
/// step's terms — not at <see cref="Load"/>. Save inspects the value:
/// when it is a <see cref="DbQuery{T}"/> with a matching scope, a
/// fused server-side <c>DELETE</c> + <c>INSERT-FROM-SELECT</c> avoids
/// pulling rows to the host; otherwise falls back to materialised
/// <c>RemoveRange + AddRange</c>.
/// </summary>
/// <typeparam name="T">Entity type — must be a class registered in the underlying DbContext.</typeparam>
/// <remarks>
/// <para>
/// <strong>Drop-in replacement.</strong> The outer item type is
/// <c>IItem&lt;IEnumerable&lt;T&gt;&gt;</c>, the same as
/// <see cref="EFCoreStorageAdapter{T}"/> — switching a catalog entry
/// from <c>EFCore</c> to <c>EFCoreQuery</c> defers reads without
/// requiring step-body changes.
/// </para>
/// <para>
/// <strong>Filtered reads are read-only.</strong> Existence, counts and
/// probes read through the query customizer, as the handle does. A
/// customizer that filters the table makes the adapter read-only
/// (<c>CanWrite = false</c>): both the fused and the materialised save
/// replace the whole table, rows the filter hides included. An empty
/// filtered view reports that it doesn't exist.
/// </para>
/// <para>
/// <strong>Self-referential guard.</strong> If the query reads the
/// destination table (as its source, in a subquery, through a
/// navigation, or in raw SQL it can't see into), the fused path would
/// receive 0 rows after the preceding DELETE. The adapter detects this
/// from the query's expression and falls back to the materialised path.
/// </para>
/// <para>
/// <strong>Column order.</strong> The fused INSERT names the
/// destination's columns and selects the query's values for them in
/// that same order, so a projection may assign properties in any order.
/// A projection that leaves a destination property unassigned, maps
/// two properties to one source column, or computes a value on the
/// client (a method EF Core can't translate to SQL) takes the
/// materialised path.
/// </para>
/// <para>
/// <strong>Transactions.</strong> The fused save runs in its own
/// transaction, or, when the context already has one open, inside it
/// (behind a savepoint where the provider supports them), leaving the
/// commit to the caller.
/// </para>
/// </remarks>
public sealed class EFCoreQueryStorageAdapter<T>
  : IStorageAdapter<IEnumerable<T>>,
    IHasEfficientCount,
    IHasServiceDependencies,
    ISupportsStagedWrite<IEnumerable<T>>,
    ISupportsProvisioning,
    IHasSingleWriterStore
  where T : class
{
  private readonly DbQuery<T> _handle;
  private readonly bool _allowEmptyData;
  private readonly Func<DbContext, IEnumerable<T>, CancellationToken, Task>? _saveFunc;
  private readonly IReadOnlyList<ServiceDependency> _serviceDependencies;
  private readonly Func<DbContext>? _contextFactory;
  private readonly bool _canStage;
  private readonly string? _sharedIdentity;
  private readonly bool _filtered;
  private readonly EFCoreProvisioning _provisioning;

  /// <summary>Adapter with an injected DbContext (caller owns lifetime).</summary>
  public EFCoreQueryStorageAdapter(
    DbContext context,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, IEnumerable<T>, CancellationToken, Task>? saveFunc = null,
    DbScope? scope = null
  )
  {
    if (context is null)
      throw new ArgumentNullException(nameof(context));
    var effectiveScope = scope ?? DbScope.Inferred(context);
    _handle = new DbQuery<T>(
      typeof(T).Name,
      effectiveScope,
      () => context,
      ownsContext: false,
      ctx => queryCustomizer is not null ? queryCustomizer(ctx.Set<T>()) : ctx.Set<T>()
    );
    _allowEmptyData = allowEmptyData;
    _saveFunc = saveFunc;
    _filtered = FilteredQuery.Filters(queryCustomizer);
    var conflict = EFCoreConflictProfile.Probe(context);
    Traits = new StorageTraits { CanWrite = !_filtered };
    _serviceDependencies = new[] { conflict.Dependency };
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    // The caller owns an injected context, and any transaction on it.
    _canStage = false;
    _provisioning = new EFCoreProvisioning(() => context, false, typeof(T), !_filtered, context);
    ValidateEntityConfiguration(context);
    EFCoreCollectionShapeGuard.Validate(context, queryCustomizer);
  }

  /// <summary>Adapter with a DbContext factory (adapter creates + disposes per operation).</summary>
  public EFCoreQueryStorageAdapter(
    Func<DbContext> contextFactory,
    bool allowEmptyData = false,
    Func<IQueryable<T>, IQueryable<T>>? queryCustomizer = null,
    Func<DbContext, IEnumerable<T>, CancellationToken, Task>? saveFunc = null,
    DbScope? scope = null
  )
  {
    if (contextFactory is null)
      throw new ArgumentNullException(nameof(contextFactory));
    var effectiveScope = scope ?? DbScope.Inferred(contextFactory);
    _handle = new DbQuery<T>(
      typeof(T).Name,
      effectiveScope,
      contextFactory,
      ownsContext: true,
      ctx => queryCustomizer is not null ? queryCustomizer(ctx.Set<T>()) : ctx.Set<T>()
    );
    _allowEmptyData = allowEmptyData;
    _saveFunc = saveFunc;
    _filtered = FilteredQuery.Filters(queryCustomizer);
    using var ctx = contextFactory();
    var conflict = EFCoreConflictProfile.Probe(ctx);
    Traits = new StorageTraits { CanWrite = !_filtered };
    _serviceDependencies = new[] { conflict.Dependency };
    _contextFactory = contextFactory;
    _sharedIdentity = EFCoreStaging.SharedIdentity(conflict);
    _canStage = EFCoreStaging.CanStage(ctx);
    _provisioning = new EFCoreProvisioning(contextFactory, true, typeof(T), !_filtered, ctx);
    ValidateEntityConfiguration(ctx);
    EFCoreCollectionShapeGuard.Validate(ctx, queryCustomizer);
  }

  /// <inheritdoc/>
  public StorageTraits Traits { get; }

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _serviceDependencies;

  /// <inheritdoc/>
  /// <remarks>Returns the deferred handle — no database I/O yet.</remarks>
  public FlowIO<IEnumerable<T>> Load() =>
    FlowIO.Lift<IEnumerable<T>>(
      () => _handle,
      source: $"EFCoreQueryStorageAdapter.Load[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<FlowUnit> Save(IEnumerable<T> data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<FlowUnit>(
        $"EFCoreQueryStorageAdapter.Save[{typeof(T).Name}]",
        typeof(T)
      );
    if (!Traits.CanWrite)
    {
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.External(
          $"EFCoreQueryStorageAdapter.Save[{typeof(T).Name}]",
          new InvalidOperationException(
            "Cannot write through a filtered EF Core query: a filter selects some of "
              + "the table's rows, so replacing them would be ambiguous. Bind the item "
              + "to the whole table to write it, or declare it .ReadOnly()."
          )
        )
      );
    }

    return FlowIO.LiftAsync(
      async ct =>
      {
        EFCoreStaging.RefuseUnstagedBesideStaged(_sharedIdentity, $"'{typeof(T).Name}' rows");
        var ctx = _handle.OpenContext();
        try
        {
          await SaveInto(ctx, data, ct).ConfigureAwait(false);
        }
        finally
        {
          if (_handle.OwnsContext)
            await ctx.DisposeAsync().ConfigureAwait(false);
        }
        return FlowUnit.Default;
      },
      source: $"EFCoreQueryStorageAdapter.Save[{typeof(T).Name}]"
    );
  }

  /// <summary>
  /// Write <paramref name="data"/> through <paramref name="ctx"/>: the custom
  /// save, the fused <c>INSERT … SELECT</c> for a query over the same
  /// database, or the materialised replace.
  /// </summary>
  private async Task SaveInto(DbContext ctx, IEnumerable<T> data, CancellationToken ct)
  {
    if (_saveFunc is not null)
      await _saveFunc(ctx, data, ct).ConfigureAwait(false);
    else if (data is DbQuery<T> query && query.Scope.IsSameDatabase(_handle.Scope))
      await FusedSaveAsync(ctx, query, ct).ConfigureAwait(false);
    else
      await DefaultSave(ctx, data, ct).ConfigureAwait(false);
  }

  // ── IHasSingleWriterStore ─────────────────────────────────────────────

  /// <inheritdoc/>
  /// <remarks>
  /// The SQLite database the adapter writes, which admits one writer at a
  /// time; <c>null</c> on every other provider.
  /// </remarks>
  public string? SingleWriterStore => _sharedIdentity;

  // ── ISupportsProvisioning ─────────────────────────────────────────────

  /// <inheritdoc/>
  public StorageNamespace? Namespace => _provisioning.Namespace;

  /// <summary>
  /// Create the schema and table this item writes (and the tables its foreign
  /// keys reference) when they are missing. Adds only; never alters or drops.
  /// </summary>
  public FlowIO<ProvisionResult> Provision() => _provisioning.Provision();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyNamespace() => _provisioning.IdentifyNamespace();

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
    _provisioning.DropNamespace(expectedObjectId);

  /// <inheritdoc/>
  public StorageTable? Table => _provisioning.Table;

  /// <inheritdoc/>
  public FlowIO<IReadOnlyList<StorageObject>> ListNamespace() => _provisioning.ListNamespace();

  /// <inheritdoc/>
  public FlowIO<string?> IdentifyTable(StorageTable table) => _provisioning.IdentifyTable(table);

  /// <inheritdoc/>
  public FlowIO<FlowUnit> DropTable(StorageTable table, string expectedObjectId) =>
    _provisioning.DropTable(table, expectedObjectId);

  // ── ISupportsStagedWrite (AfterWrite) ─────────────────────────────────

  /// <inheritdoc/>
  /// <remarks>
  /// <c>true</c> for an adapter over a context factory whose provider is
  /// relational and doesn't retry on failure. An injected context belongs to
  /// the caller, transactions included, so it never stages.
  /// </remarks>
  public bool CanStage => _canStage;

  /// <inheritdoc/>
  /// <remarks>
  /// Runs the save inside a transaction: the fused <c>INSERT … SELECT</c>
  /// nests in it behind a savepoint. The staged write reads the table inside
  /// the transaction, materialised rather than deferred, since the
  /// transaction ends when it publishes. A custom save runs inside it too, so it
  /// must not begin one of its own.
  /// </remarks>
  public FlowIO<IStagedWrite<IEnumerable<T>>> Stage(IEnumerable<T> data)
  {
    if (_filtered)
      return FilteredQuery.RefuseWrite<IStagedWrite<IEnumerable<T>>>(
        $"EFCoreQueryStorageAdapter.Stage[{typeof(T).Name}]",
        typeof(T)
      );
    if (!_canStage || _contextFactory is null)
    {
      return FlowIO.Fail<IStagedWrite<IEnumerable<T>>>(
        new RuntimeError.External(
          $"EFCoreQueryStorageAdapter.Stage[{typeof(T).Name}]",
          new InvalidOperationException(
            "This EF Core adapter can't stage writes; check CanStage first."
          )
        )
      );
    }
    return EFCoreStaging.Stage<IEnumerable<T>>(
      _contextFactory,
      _sharedIdentity,
      (ctx, ct) => SaveInto(ctx, data, ct),
      async (ctx, ct) => await _handle.BuildQuery(ctx).ToListAsync(ct).ConfigureAwait(false),
      $"EFCoreQueryStorageAdapter.Stage[{typeof(T).Name}]"
    );
  }

  /// <inheritdoc/>
  /// <remarks>
  /// <c>true</c> when the query holds a row: an empty table, or a filter
  /// that matches no row, reports <c>false</c>.
  /// </remarks>
  public FlowIO<bool> Exists() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var ctx = _handle.OpenContext();
        try
        {
          try
          {
            return await _handle.BuildQuery(ctx).AnyAsync(ct).ConfigureAwait(false);
          }
          catch
          {
            return false;
          }
        }
        finally
        {
          if (_handle.OwnsContext)
            await ctx.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreQueryStorageAdapter.Exists[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
    FlowIO.LiftAsync(
      async ct => await InspectInternal(sampleSize, full: false, ct).ConfigureAwait(false),
      source: $"EFCoreQueryStorageAdapter.ProbeSample[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeAllRows() =>
    FlowIO.LiftAsync(
      async ct => await InspectInternal(sampleSize: 0, full: true, ct).ConfigureAwait(false),
      source: $"EFCoreQueryStorageAdapter.ProbeAllRows[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  public FlowIO<ValidationResult> ProbeWriteTarget() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var ctx = _handle.OpenContext();
        try
        {
          try
          {
            await ctx.Set<T>().AnyAsync(ct).ConfigureAwait(false);
          }
          catch (Exception ex)
          {
            if (await _provisioning.CreatesMissingTableAsync(ct).ConfigureAwait(false))
              return ValidationResult.Success(); // a run creates it before writing
            return ValidationResult.Failure(
              catalogKey: typeof(T).Name,
              errorType: ValidationErrorType.NotFound,
              message: $"Write target '{typeof(T).Name}' does not exist or is not accessible",
              details: $"Via {ctx.GetType().Name} on {GetConnectionDescription(ctx)}: {ex.Message}"
            );
          }

          return await EFCoreShapeValidator
            .ValidateAsync(ctx, typeof(T), typeof(T).Name, ct)
            .ConfigureAwait(false);
        }
        finally
        {
          if (_handle.OwnsContext)
            await ctx.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreQueryStorageAdapter.ProbeWriteTarget[{typeof(T).Name}]"
    );

  /// <inheritdoc/>
  /// <remarks>
  /// Pushes <c>COUNT(*)</c> through the configured query — no rows
  /// are returned to the host.
  /// </remarks>
  FlowIO<int> IHasEfficientCount.GetCountAsync() =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var ctx = _handle.OpenContext();
        try
        {
          return await _handle.BuildQuery(ctx).CountAsync(ct).ConfigureAwait(false);
        }
        finally
        {
          if (_handle.OwnsContext)
            await ctx.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreQueryStorageAdapter.GetCountAsync[{typeof(T).Name}]"
    );

  /// <summary>
  /// The query's fingerprint by <paramref name="columnName"/>
  /// (<see cref="EFCoreFingerprint"/>), over the filtered query, so rows it
  /// hides don't change the digest.
  /// </summary>
  internal FlowIO<string> ComputeFingerprint(string columnName) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var ctx = _handle.OpenContext();
        try
        {
          return await EFCoreFingerprint
            .ComputeAsync(_handle.BuildQuery(ctx), columnName, ct)
            .ConfigureAwait(false);
        }
        finally
        {
          if (_handle.OwnsContext)
            await ctx.DisposeAsync().ConfigureAwait(false);
        }
      },
      source: $"EFCoreQueryStorageAdapter.Fingerprint[{typeof(T).Name}]"
    );

  // ── Internals ────────────────────────────────────────────────────

  private async Task<ValidationResult> InspectInternal(
    int sampleSize,
    bool full,
    CancellationToken ct
  )
  {
    var ctx = _handle.OpenContext();
    try
    {
      var view = _handle.BuildQuery(ctx);

      bool hasData;
      try
      {
        hasData = await view.AnyAsync(ct).ConfigureAwait(false);
      }
      catch (Exception ex)
      {
        return ValidationResult.Failure(
          catalogKey: typeof(T).Name,
          errorType: ValidationErrorType.NotFound,
          message: $"Table '{typeof(T).Name}' does not exist or is not accessible",
          details: $"Via {ctx.GetType().Name} on {GetConnectionDescription(ctx)}: {ex.Message}"
        );
      }

      var shapeResult = await EFCoreShapeValidator
        .ValidateAsync(ctx, typeof(T), typeof(T).Name, ct)
        .ConfigureAwait(false);
      // Facet-only drift (numeric(18,6) against numeric) still reads, so the
      // row checks run beside it; the binding reports it as a warning.
      if (EFCoreShapeValidator.BlocksReads(shapeResult))
        return shapeResult;
      return EFCoreShapeValidator.WithFacetDrift(
        shapeResult,
        await InspectRows().ConfigureAwait(false)
      );

      async Task<ValidationResult> InspectRows()
      {
        if (!hasData && !_allowEmptyData)
        {
          return ValidationResult.Failure(
            catalogKey: typeof(T).Name,
            errorType: ValidationErrorType.EmptyDataset,
            message: $"Table '{typeof(T).Name}' is empty and empty data is not allowed",
            details: "Set allowEmptyData: true on the catalog entry if empty tables are valid here."
          );
        }

        if (hasData && (full || sampleSize > 0))
        {
          try
          {
            IQueryable<T> probe = view.AsNoTracking();
            if (!full)
              probe = probe.Take(sampleSize);
            await probe.ToListAsync(ct).ConfigureAwait(false);
          }
          catch (Exception ex)
          {
            return ValidationResult.Failure(
              catalogKey: typeof(T).Name,
              errorType: ValidationErrorType.DeserializationError,
              message: $"Failed to read {(full ? "all" : "sample")} rows from table '{typeof(T).Name}'",
              details: $"Via {ctx.GetType().Name} on {GetConnectionDescription(ctx)}: {ex.Message}"
            );
          }
        }

        return ValidationResult.Success();
      }
    }
    finally
    {
      if (_handle.OwnsContext)
        await ctx.DisposeAsync().ConfigureAwait(false);
    }
  }

  private async Task FusedSaveAsync(DbContext context, DbQuery<T> source, CancellationToken ct)
  {
    var entityType = context.Model.FindEntityType(typeof(T))!;
    var tableName = entityType.GetTableName()!;
    var schema = entityType.GetSchema();
    var table = StoreObjectIdentifier.Table(tableName, schema);
    var columns = FusedInsert.Columns(entityType, table);
    var sourceQuery = source.BuildQuery(context);

    // A query that reads the destination table would see it empty after
    // the DELETE, so it takes the materialised path. So does a query whose
    // projection can't be read back column by column.
    var select = FusedInsert.ReadsTable(sourceQuery.Expression, context.Model, table)
      ? null
      : TrySelectColumns(sourceQuery, columns);
    if (select is null)
    {
      await MaterialisedFallbackAsync(context, source, ct).ConfigureAwait(false);
      return;
    }

    var sqlHelper = context.GetInfrastructure().GetRequiredService<ISqlGenerationHelper>();
    var quotedTable = sqlHelper.DelimitIdentifier(tableName, schema);
    // The SELECT lists the columns in this order (FusedInsert.SelectColumns).
    var columnList = string.Join(", ", columns.Select(c => sqlHelper.DelimitIdentifier(c.Column)));
    var insertSql = $"INSERT INTO {quotedTable} ({columnList}) {select.CommandText}";

    await context.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
    try
    {
      var conn = context.Database.GetDbConnection();
      // A caller's open transaction owns the connection: every command
      // enlists in it (some providers reject one that doesn't), and the
      // save nests in it behind a savepoint, taken before the first
      // command so a failure anywhere (the probe included) rolls back to
      // it rather than aborting the caller's transaction.
      var ambient = context.Database.CurrentTransaction;
      var savepoint = ambient is { SupportsSavepoints: true } ? ambient : null;
      if (savepoint is not null)
        await savepoint.CreateSavepointAsync(FusedSavepoint, ct).ConfigureAwait(false);
      bool fused;
      try
      {
        fused = await TryFusedWriteAsync(
            context,
            conn,
            select,
            insertSql,
            columns.Count,
            ambient,
            ct
          )
          .ConfigureAwait(false);
      }
      catch
      {
        if (savepoint is not null)
          await savepoint.RollbackToSavepointAsync(FusedSavepoint, ct).ConfigureAwait(false);
        throw;
      }
      if (savepoint is not null)
        await savepoint.ReleaseSavepointAsync(FusedSavepoint, ct).ConfigureAwait(false);
      if (!fused)
        await MaterialisedFallbackAsync(context, source, ct).ConfigureAwait(false);
    }
    finally
    {
      await context.Database.CloseConnectionAsync().ConfigureAwait(false);
    }
  }

  private static async Task DeleteAndInsertAsync(
    DbContext context,
    DbConnection conn,
    DbCommand select,
    string insertSql,
    IDbContextTransaction tx,
    CancellationToken ct
  )
  {
    await context.Set<T>().ExecuteDeleteAsync(ct).ConfigureAwait(false);
    using var insertCmd = CopyCommand(conn, select, insertSql, tx.GetDbTransaction());
    await insertCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
  }

  private const string FusedSavepoint = "flowthru_fused_save";

  /// <summary>
  /// Probe the SELECT's column count, then DELETE and INSERT … SELECT: in
  /// <paramref name="ambient"/> when the caller has a transaction open
  /// (the caller commits), else in a transaction of its own. <c>false</c>,
  /// having written nothing, when the column count rules the fused path out.
  /// </summary>
  private static async Task<bool> TryFusedWriteAsync(
    DbContext context,
    DbConnection conn,
    DbCommand select,
    string insertSql,
    int columnCount,
    IDbContextTransaction? ambient,
    CancellationToken ct
  )
  {
    // EF Core selects a column once when two values translate to it, which
    // would shift every later value; only an exact column count is safe.
    using (var probe = CopyCommand(conn, select, select.CommandText, ambient?.GetDbTransaction()))
    await using (
      var reader = await probe
        .ExecuteReaderAsync(CommandBehavior.SchemaOnly, ct)
        .ConfigureAwait(false)
    )
    {
      if (reader.FieldCount != columnCount)
        return false;
    }

    if (ambient is not null)
    {
      await DeleteAndInsertAsync(context, conn, select, insertSql, ambient, ct)
        .ConfigureAwait(false);
      return true;
    }

    await using var tx = await context
      .Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct)
      .ConfigureAwait(false);
    try
    {
      await DeleteAndInsertAsync(context, conn, select, insertSql, tx, ct).ConfigureAwait(false);
      await tx.CommitAsync(ct).ConfigureAwait(false);
    }
    catch
    {
      await tx.RollbackAsync(ct).ConfigureAwait(false);
      throw;
    }
    return true;
  }

  private static DbCommand? TrySelectColumns(
    IQueryable<T> query,
    IReadOnlyList<(IProperty Property, string Column)> columns
  )
  {
    var properties = columns.Select(c => c.Property).ToList();
    try
    {
      // A client-computed value still selects its source columns, so neither
      // the SELECT nor its column count shows it; filtering on every value
      // makes EF Core translate each one to SQL or throw.
      FusedInsert.WhereAnyIsNull(query, properties).ToQueryString();
      return FusedInsert.SelectColumns(query, properties).CreateDbCommand();
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // EF Core can't translate the projection's values for the fused path
      // (an unassigned member, a client-side computation, an expression the
      // provider doesn't support); the materialised save still can.
      return null;
    }
  }

  private static DbCommand CopyCommand(
    DbConnection connection,
    DbCommand source,
    string commandText,
    DbTransaction? transaction
  )
  {
    var command = connection.CreateCommand();
    command.CommandText = commandText;
    command.Transaction = transaction;
    foreach (DbParameter src in source.Parameters)
    {
      var p = command.CreateParameter();
      p.ParameterName = src.ParameterName;
      p.Value = src.Value;
      p.DbType = src.DbType;
      command.Parameters.Add(p);
    }
    return command;
  }

  private static async Task MaterialisedFallbackAsync(
    DbContext context,
    DbQuery<T> source,
    CancellationToken ct
  )
  {
    var rows = await source.ToListAsync(ct).ConfigureAwait(false);
    await DefaultSave(context, rows, ct).ConfigureAwait(false);
  }

  /// <summary>
  /// Default save: <c>RemoveRange(existing) + AddRange(new) + SaveChanges</c>.
  /// Exposed so catalog authors can compose custom delegates that
  /// wrap the default ("custom pre-step + default save").
  /// </summary>
  public static async Task DefaultSave(DbContext context, IEnumerable<T> data, CancellationToken ct)
  {
    var dbSet = context.Set<T>();
    var existing = await dbSet.ToListAsync(ct).ConfigureAwait(false);
    dbSet.RemoveRange(existing);
    await dbSet.AddRangeAsync(data, ct).ConfigureAwait(false);
    await context.SaveChangesAsync(ct).ConfigureAwait(false);
  }

  private static void ValidateEntityConfiguration(DbContext context)
  {
    var entityType = context.Model.FindEntityType(typeof(T));
    if (entityType is null)
    {
      throw new InvalidOperationException(
        $"Entity type '{typeof(T).Name}' is not configured in DbContext '{context.GetType().Name}'. "
          + "Ensure the entity is added to the DbContext model."
      );
    }

    var primaryKey = entityType.FindPrimaryKey();
    if (primaryKey is null)
    {
      throw new InvalidOperationException(
        $"Entity type '{typeof(T).Name}' in DbContext '{context.GetType().Name}' has no primary key. "
          + "Configure one via HasKey() in OnModelCreating."
      );
    }

    var arrayProperty = primaryKey.Properties.FirstOrDefault(p => p.ClrType.IsArray);
    if (arrayProperty is not null)
    {
      throw new InvalidOperationException(
        $"Property '{arrayProperty.Name}' on entity '{typeof(T).Name}' uses array type '{arrayProperty.ClrType.Name}', "
          + "which cannot be used as an EF Core entity key."
      );
    }
  }

  private static string GetConnectionDescription(DbContext context)
  {
    try
    {
      var conn = context.Database.GetDbConnection();
      var dataSource = conn.DataSource;
      var database = conn.Database;
      return string.IsNullOrEmpty(dataSource) ? database : $"{dataSource}/{database}";
    }
    catch
    {
      return "(connection info unavailable)";
    }
  }
}
