using EFCore.BulkExtensions;
using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Bulk.Internal;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Bulk;

/// <summary>
/// Bulk saves for EF Core bindings' <c>.WithSave(…)</c>. Each returns an
/// <see cref="EFCoreSave{TContext, T}"/> that carries its write mode, so the
/// binding reports it without a second argument: <see cref="Insert{T, TContext}"/>
/// appends, <see cref="InsertOrUpdate{T, TContext}"/> merges, and
/// <see cref="TruncateAndInsert{T, TContext}"/> and
/// <see cref="InsertOrUpdateOrDelete{T, TContext}"/> overwrite.
/// </summary>
/// <example>
/// <code>
/// // In a catalog definition:
/// public IItem&lt;IEnumerable&lt;MyEntity&gt;&gt; OutputEntities =&gt;
///     Declare(Item.Of&lt;IEnumerable&lt;MyEntity&gt;&gt;("OutputEntities")
///         .Bind(b =&gt; b.Using&lt;MyDbContext&gt;()
///             .EFCoreTable()
///             .WithSave(BulkSave.TruncateAndInsert&lt;MyEntity, MyDbContext&gt;())));
/// </code>
/// </example>
public static class BulkSave
{
  /// <summary>
  /// Bulk insert rows. Does not modify or remove existing data.
  /// Uses the provider's fastest bulk-load path (e.g. Npgsql binary COPY for PostgreSQL).
  /// The binding reports <see cref="WriteMode.Append"/>.
  /// </summary>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <typeparam name="TContext">The DbContext type.</typeparam>
  /// <param name="options">Optional bulk operation configuration.</param>
  /// <returns>A save for an EF Core binding's <c>.WithSave(…)</c>, with its write mode.</returns>
  public static EFCoreSave<TContext, IEnumerable<T>> Insert<T, TContext>(
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    return new(
      async (db, data, ct) =>
      {
        var config = BulkConfigMapper.ToBulkConfig(options);
        await db.BulkInsertAsync(
          data,
          config,
          progress: options?.OnProgress,
          cancellationToken: ct
        );
      },
      WriteMode.Append
    );
  }

  /// <summary>
  /// Truncate the target table, then bulk insert all rows.
  /// This is a full-replacement strategy equivalent to the common pattern of
  /// <c>TRUNCATE TABLE ... ; INSERT ...</c> but using the provider's bulk-load path.
  /// The binding reports <see cref="WriteMode.Overwrite"/>.
  /// </summary>
  /// <remarks>
  /// Inside a transaction (a staged write) SQLite empties the table
  /// with <c>DELETE</c>: its truncate also runs <c>VACUUM</c>, which SQLite
  /// refuses inside a transaction. Other providers truncate transactionally.
  /// </remarks>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <typeparam name="TContext">The DbContext type.</typeparam>
  /// <param name="options">Optional bulk operation configuration.</param>
  /// <returns>A save for an EF Core binding's <c>.WithSave(…)</c>, with its write mode.</returns>
  public static EFCoreSave<TContext, IEnumerable<T>> TruncateAndInsert<T, TContext>(
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    return new(
      async (db, data, ct) =>
      {
        if (db.Database.CurrentTransaction is not null && IsSqlite(db))
          await db.Set<T>().ExecuteDeleteAsync(ct);
        else
          await db.TruncateAsync<T>(cancellationToken: ct);
        var config = BulkConfigMapper.ToBulkConfig(options);
        await db.BulkInsertAsync(
          data,
          config,
          progress: options?.OnProgress,
          cancellationToken: ct
        );
      },
      WriteMode.Overwrite
    );
  }

  /// <summary>
  /// Bulk upsert: insert new rows and update existing rows matched by primary key.
  /// The binding reports <see cref="WriteMode.Merge"/>.
  /// </summary>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <typeparam name="TContext">The DbContext type.</typeparam>
  /// <param name="options">Optional bulk operation configuration.</param>
  /// <returns>A save for an EF Core binding's <c>.WithSave(…)</c>, with its write mode.</returns>
  public static EFCoreSave<TContext, IEnumerable<T>> InsertOrUpdate<T, TContext>(
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    return new(
      async (db, data, ct) =>
      {
        var config = BulkConfigMapper.ToBulkConfig(options);
        await db.BulkInsertOrUpdateAsync(
          data,
          config,
          progress: options?.OnProgress,
          cancellationToken: ct
        );
      },
      WriteMode.Merge
    );
  }

  /// <summary>
  /// Full sync: insert new rows, update existing rows, and delete rows not present
  /// in the input data. Matched by primary key. The table then holds exactly
  /// the input rows, so the binding reports <see cref="WriteMode.Overwrite"/>.
  /// </summary>
  /// <typeparam name="T">The entity type.</typeparam>
  /// <typeparam name="TContext">The DbContext type.</typeparam>
  /// <param name="options">Optional bulk operation configuration.</param>
  /// <returns>A save for an EF Core binding's <c>.WithSave(…)</c>, with its write mode.</returns>
  public static EFCoreSave<TContext, IEnumerable<T>> InsertOrUpdateOrDelete<T, TContext>(
    BulkSaveOptions? options = null
  )
    where T : class
    where TContext : DbContext
  {
    return new(
      async (db, data, ct) =>
      {
        var config = BulkConfigMapper.ToBulkConfig(options);
        await db.BulkInsertOrUpdateOrDeleteAsync(
          data,
          config,
          progress: options?.OnProgress,
          cancellationToken: ct
        );
      },
      WriteMode.Overwrite
    );
  }

  private static bool IsSqlite(DbContext db) =>
    db.Database.ProviderName?.Contains("Sqlite", StringComparison.OrdinalIgnoreCase) == true;
}
