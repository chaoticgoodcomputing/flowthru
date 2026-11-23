using Flowthru.Data.Storage.EFCore.Npgsql;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// Npgsql binding entry point after <c>b.Using&lt;TContext&gt;()</c>:
/// <c>.NpgsqlTable()</c> declares a PostgreSQL table item that behaves like
/// <c>.EFCoreTable()</c> everywhere — and additionally pairs natively in
/// <c>AddBulkTransfer</c>: two of these items move data as a raw binary
/// <c>COPY</c> byte passthrough instead of row-at-a-time.
/// </summary>
public static class NpgsqlTableExtensions
{
  /// <summary>
  /// Bind the item to a PostgreSQL table with native bulk-transfer
  /// capability: <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().NpgsqlTable())</c>.
  /// The context factory is resolved from DI when the item binds, and must
  /// use the Npgsql provider.
  /// </summary>
  public static NpgsqlTableBinding<TRow, TContext> NpgsqlTable<TRow, TContext>(
    this ServiceBinding<IEnumerable<TRow>, TContext> service
  )
    where TRow : class
    where TContext : DbContext => new();
}
