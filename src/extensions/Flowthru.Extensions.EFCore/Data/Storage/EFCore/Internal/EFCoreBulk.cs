using System.Data.Common;
using System.Text.RegularExpressions;
using Flowthru.Data.Catalog;
using Flowthru.Validation.PreFlight.EFCore;
using LinqToDB;
using LinqToDB.Data;
using LinqToDB.EntityFrameworkCore;
using LinqToDB.Internal.SqlProvider;
using LinqToDB.Mapping;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace Flowthru.Data.Storage.EFCore.Internal;

/// <summary>
/// Bulk saves on linq2db, over the EF Core context's own connection and
/// transaction: which providers run which <see cref="BulkSave"/>, and the
/// writes themselves.
/// </summary>
/// <remarks>
/// <para>
/// Support is decided in two steps, both before any step runs. The provider
/// (from the context's options, no I/O) when the item binds: SQLite has no
/// <c>MERGE</c>, so it runs only the saves that don't match rows, and a
/// provider that isn't SQLite, PostgreSQL or SQL Server runs none. The
/// server's version (one connection) in the database's pre-flight resource
/// check: PostgreSQL has <c>MERGE</c> from 15 and
/// <c>WHEN NOT MATCHED BY SOURCE</c> from 17, and nothing else stops the
/// <c>MERGE</c> reaching an older server, which would fail it only when the
/// statement runs.
/// </para>
/// <para>
/// A write runs in the context's current transaction (a staged write's), or
/// in one it opens and commits, so a failure leaves the table as it was.
/// </para>
/// </remarks>
internal static class EFCoreBulk
{
  /// <summary>The providers bulk saves run on.</summary>
  internal enum Provider
  {
    Sqlite,
    PostgreSql,
    SqlServer,
  }

  private const string SqliteProvider = "Microsoft.EntityFrameworkCore.Sqlite";
  private const string NpgsqlProvider = "Npgsql.EntityFrameworkCore.PostgreSQL";
  private const string SqlServerProvider = "Microsoft.EntityFrameworkCore.SqlServer";

  /// <summary>The label of the resource check that finds a server with <c>MERGE</c>.</summary>
  internal const string ServerShouldRunMerge = "database should run the bulk save's MERGE";

  /// <summary>
  /// The label of the resource check that finds a server whose <c>MERGE</c>
  /// deletes rows not matched by source.
  /// </summary>
  internal const string ServerShouldRunMergeDelete =
    "database should run the bulk save's MERGE that deletes unmatched rows";

  /// <summary>Whether <paramref name="save"/> runs a <c>MERGE</c>.</summary>
  internal static bool Merges(BulkSave save) =>
    save is BulkSave.InsertOrUpdate or BulkSave.InsertOrUpdateOrDelete;

  /// <summary>What <paramref name="save"/> does to the rows already stored.</summary>
  internal static WriteMode ModeOf(BulkSave save) =>
    save switch
    {
      BulkSave.Insert => WriteMode.Append,
      BulkSave.InsertOrUpdate => WriteMode.Merge,
      BulkSave.TruncateAndInsert or BulkSave.InsertOrUpdateOrDelete => WriteMode.Overwrite,
      _ => throw new ArgumentOutOfRangeException(nameof(save), save, null),
    };

  /// <summary>The provider <paramref name="context"/> uses, if bulk saves run on it.</summary>
  internal static Provider? ProviderOf(DbContext context) =>
    context.Database.ProviderName switch
    {
      SqliteProvider => Provider.Sqlite,
      NpgsqlProvider => Provider.PostgreSql,
      SqlServerProvider => Provider.SqlServer,
      _ => null,
    };

  /// <summary>
  /// Why <paramref name="context"/>'s provider can't run <paramref name="save"/>
  /// into <paramref name="entity"/>'s table, or <c>null</c> when it can.
  /// Reads the context's options and model only.
  /// </summary>
  internal static EFCorePreFlightError.BulkSaveUnsupported? Refusal(
    DbContext context,
    Type entity,
    BulkSave save,
    string itemLabel
  )
  {
    var providerName = context.Database.ProviderName ?? "an unknown provider";
    EFCorePreFlightError.BulkSaveUnsupported Refuse(string reason) =>
      new(itemLabel, save, providerName, reason);

    if (!context.Database.IsRelational())
      return Refuse(
        "it isn't a relational database, so there is no table to bulk copy into. Drop "
          + ".WithBulkSave(…) to save through EF Core."
      );
    if (ProviderOf(context) is not { } provider)
      return Refuse(
        "bulk saves run on SQLite, PostgreSQL and SQL Server. Drop .WithBulkSave(…) to save "
          + "through EF Core."
      );
    if (EFCoreBulkOwnedColumns.Unsupported(context, entity) is [_, ..] members)
      return Refuse(
        $"the bulk copy writes '{entity.Name}''s own columns and the owned types stored "
          + $"with them, and can't write {string.Join(", ", members)}. Drop .WithBulkSave(…) "
          + "to save through EF Core."
      );
    if (Merges(save) && provider == Provider.Sqlite)
      return Refuse(
        "SQLite has no MERGE. "
          + (
            save == BulkSave.InsertOrUpdateOrDelete
              ? "BulkSave.TruncateAndInsert leaves the table holding the same rows."
              : "Write the upsert with .WithSave(…, WriteMode.Merge), or use a provider with MERGE."
          )
      );
    if (Merges(save) && context.Model.FindEntityType(entity)?.FindPrimaryKey() is null)
      return Refuse(
        $"BulkSave.{save} matches rows by primary key, and '{entity.Name}' has none in the model."
      );
    return null;
  }

  /// <summary>
  /// The server-version refusal for <paramref name="save"/>, or <c>null</c>
  /// when <paramref name="context"/>'s server runs it. Opens one connection.
  /// </summary>
  internal static async Task<EFCorePreFlightError.BulkSaveServerTooOld?> ServerRefusal(
    DbContext context,
    BulkSave save,
    CancellationToken ct
  )
  {
    if (!Merges(save) || ProviderOf(context) is not { } provider)
      return null;
    var connection = context.Database.GetDbConnection();
    var opened = connection.State != System.Data.ConnectionState.Open;
    if (opened)
      await context.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
    string version;
    try
    {
      version = connection.ServerVersion;
    }
    finally
    {
      if (opened)
        await context.Database.CloseConnectionAsync().ConfigureAwait(false);
    }
    var major = MajorVersion(version);
    var (required, minimum) = (provider, save) switch
    {
      (Provider.PostgreSql, BulkSave.InsertOrUpdate) => ("PostgreSQL 15 or later", 15),
      (Provider.PostgreSql, _) => ("PostgreSQL 17 or later", 17),
      // SQL Server's version 10 is SQL Server 2008, the first with MERGE.
      (Provider.SqlServer, _) => ("SQL Server 2008 or later", 10),
      _ => (string.Empty, 0),
    };
    return major is { } m && m < minimum
      ? new EFCorePreFlightError.BulkSaveServerTooOld(
        context.GetType().Name,
        save,
        $"{(provider == Provider.PostgreSql ? "PostgreSQL" : "SQL Server")} {version}",
        required
      )
      : null;
  }

  /// <summary>The major version at the start of a server's version string ("16.4 (Debian …)").</summary>
  internal static int? MajorVersion(string? version) =>
    version is not null
    && Regex.Match(version, @"^\s*(\d+)") is { Success: true } match
    && int.TryParse(match.Groups[1].Value, out var major)
      ? major
      : null;

  /// <summary>
  /// Write <paramref name="rows"/> into <typeparamref name="T"/>'s table as
  /// <paramref name="save"/> says, in <paramref name="context"/>'s current
  /// transaction or one of its own.
  /// </summary>
  internal static async Task Write<T>(
    DbContext context,
    IEnumerable<T> rows,
    BulkSave save,
    BulkSaveOptions options,
    CancellationToken ct
  )
    where T : class
  {
    var owned = context.Database.CurrentTransaction is null
      ? await context.Database.BeginTransactionAsync(ct).ConfigureAwait(false)
      : null;
    try
    {
      await using (var db = Connect(context, typeof(T)))
      {
        var copy = CopyOptions(context, options);
        switch (save)
        {
          case BulkSave.Insert:
            await db.BulkCopyAsync(copy, rows, ct).ConfigureAwait(false);
            break;
          case BulkSave.TruncateAndInsert:
            await Truncate<T>(db, ct).ConfigureAwait(false);
            await db.BulkCopyAsync(copy, rows, ct).ConfigureAwait(false);
            break;
          case BulkSave.InsertOrUpdate:
          case BulkSave.InsertOrUpdateOrDelete:
            await Merge(db, rows, copy, save == BulkSave.InsertOrUpdateOrDelete, ct)
              .ConfigureAwait(false);
            break;
          default:
            throw new ArgumentOutOfRangeException(nameof(save), save, null);
        }
      }
      if (owned is not null)
        await owned.CommitAsync(ct).ConfigureAwait(false);
    }
    finally
    {
      if (owned is not null)
        await owned.DisposeAsync().ConfigureAwait(false);
    }
  }

  /// <summary>
  /// A linq2db connection over <paramref name="context"/>'s own connection
  /// and current transaction, with <paramref name="entity"/>'s owned columns
  /// mapped.
  /// </summary>
  internal static DataConnection Connect(DbContext context, Type entity)
  {
    var db = context.CreateLinqToDBConnection();
    if (EFCoreBulkOwnedColumns.SchemaFor(context, entity) is { } owned)
      db.AddMappingSchema(owned);
    return db;
  }

  /// <summary>
  /// Bulk copy one batch into <typeparamref name="T"/>'s table over
  /// <paramref name="db"/>, a connection in the caller's transaction.
  /// </summary>
  internal static Task Copy<T>(
    DataConnection db,
    BulkCopyOptions copy,
    IEnumerable<T> rows,
    CancellationToken ct
  )
    where T : class => db.BulkCopyAsync(copy, rows, ct);

  /// <summary>The bulk copy options for <paramref name="context"/>'s provider.</summary>
  internal static BulkCopyOptions CopyOptions(DbContext context, BulkSaveOptions options) =>
    new()
    {
      // PostgreSQL's binary COPY and SQL Server's SqlBulkCopy are the
      // providers' own paths; linq2db defaults PostgreSQL to multi-row
      // INSERTs. SQLite has no bulk API, so multi-row INSERTs it is.
      BulkCopyType =
        ProviderOf(context) == Provider.Sqlite
          ? BulkCopyType.MultipleRows
          : BulkCopyType.ProviderSpecific,
      MaxBatchSize = options.BatchSize,
      BulkCopyTimeout = options.TimeoutSeconds,
      KeepIdentity = options.KeepIdentity,
    };

  // Empty the table. linq2db's TruncateAsync builds a LINQ query over the
  // entity, which an EF Core owned type (an association to linq2db) breaks,
  // so the statement is written here: what linq2db would send, without
  // resetting the identity.
  private static Task Truncate<T>(DataConnection db, CancellationToken ct)
    where T : class
  {
    var table = db.GetTable<T>().GetTableName();
    return db.ExecuteAsync(
      db.DataProvider.Name.StartsWith(ProviderName.SQLite, StringComparison.Ordinal)
        ? $"DELETE FROM {table}"
        : $"TRUNCATE TABLE {table}",
      ct
    );
  }

  // Copy the rows into a temporary table with the target's columns, then
  // MERGE it into the target by primary key: one statement, whatever the
  // row count, where a MERGE over the rows themselves would bind every value
  // as a parameter of one statement. The MERGE is written from linq2db's
  // mapping (table and column names, keys, which columns insert and
  // update): linq2db's LINQ Merge treats an EF Core owned type as an
  // association and can't build it.
  private static async Task Merge<T>(
    DataConnection db,
    IEnumerable<T> rows,
    BulkCopyOptions copy,
    bool deleteUnmatched,
    CancellationToken ct
  )
    where T : class
  {
    var source = await db.CreateTempTableAsync<T>(
        tableName: $"flowthru_bulk_{Guid.NewGuid():N}",
        cancellationToken: ct
      )
      .ConfigureAwait(false);
    var failed = false;
    try
    {
      // The source keeps the rows' keys, generated or not: they are what
      // the MERGE matches on.
      await source.CopyAsync(rows, copy with { KeepIdentity = true }, ct).ConfigureAwait(false);

      var target = db.GetTable<T>();
      var columns = db.MappingSchema.GetEntityDescriptor(typeof(T)).Columns;
      // Generated keys of the rows it inserts are the database's to number,
      // unless the save keeps the rows' own.
      var keepKeys = copy.KeepIdentity == true;
      var statement = MergeStatement(
        ((IDataContext)db).CreateSqlBuilder(),
        target.GetTableName(),
        source.GetTableName(),
        columns,
        keepKeys,
        deleteUnmatched
      );
      var identityInsert =
        keepKeys
        && columns.Any(c => c.IsIdentity)
        && db.DataProvider.Name.StartsWith(ProviderName.SqlServer, StringComparison.Ordinal);
      if (identityInsert)
        statement =
          $"SET IDENTITY_INSERT {target.GetTableName()} ON; {statement} "
          + $"SET IDENTITY_INSERT {target.GetTableName()} OFF;";
      await db.ExecuteAsync(statement, ct).ConfigureAwait(false);
    }
    catch
    {
      failed = true;
      throw;
    }
    finally
    {
      try
      {
        await source.DisposeAsync().ConfigureAwait(false);
      }
      // After a failure the transaction may already be aborted (PostgreSQL
      // refuses every statement until it rolls back), which takes the
      // temporary table with it; the original failure is the one to report.
      catch (DbException) when (failed) { }
    }
  }

  /// <summary>
  /// <c>MERGE INTO target USING source ON (keys) WHEN MATCHED THEN UPDATE …
  /// WHEN NOT MATCHED THEN INSERT … [WHEN NOT MATCHED BY SOURCE THEN
  /// DELETE];</c>, the syntax PostgreSQL and SQL Server share.
  /// </summary>
  internal static string MergeStatement(
    ISqlBuilder sql,
    string target,
    string source,
    IReadOnlyList<ColumnDescriptor> columns,
    bool keepKeys,
    bool deleteUnmatched
  )
  {
    string Name(ColumnDescriptor column) =>
      sql.ConvertInline(column.ColumnName, ConvertType.NameToQueryField);

    var keys = columns.Where(c => c.IsPrimaryKey).ToList();
    var updated = columns.Where(c => !c.IsPrimaryKey && !c.SkipOnUpdate).ToList();
    var inserted = columns.Where(c => !c.SkipOnInsert || (keepKeys && c.IsIdentity)).ToList();

    var merge = new System.Text.StringBuilder()
      .Append($"MERGE INTO {target} AS t USING {source} AS s ON (")
      .Append(string.Join(" AND ", keys.Select(c => $"t.{Name(c)} = s.{Name(c)}")))
      .Append(')');
    if (updated.Count > 0)
      merge
        .Append(" WHEN MATCHED THEN UPDATE SET ")
        .Append(string.Join(", ", updated.Select(c => $"{Name(c)} = s.{Name(c)}")));
    merge
      .Append(" WHEN NOT MATCHED THEN INSERT (")
      .Append(string.Join(", ", inserted.Select(Name)))
      .Append(") VALUES (")
      .Append(string.Join(", ", inserted.Select(c => $"s.{Name(c)}")))
      .Append(')');
    if (deleteUnmatched)
      merge.Append(" WHEN NOT MATCHED BY SOURCE THEN DELETE");
    return merge.Append(';').ToString();
  }
}
