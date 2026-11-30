using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Data.Catalog;

/// <summary>
/// EF Core binding entry points after <c>b.Using&lt;TContext&gt;()</c>.
/// EF Core's loose <c>where T : class</c> constraint can't disambiguate
/// singleton vs collection via the receiver type alone (interfaces satisfy
/// <c>class</c>), so there are three differently-named bindings matching the
/// SQL semantics:
/// <list type="bullet">
///   <item><c>.EFCoreEntity()</c> — single-row table.</item>
///   <item><c>.EFCoreTable()</c> — multi-row table; eager.</item>
///   <item><c>.EFCoreQuery()</c> — multi-row table; deferred (the item carries a <see cref="DbQuery{T}"/> handle).</item>
/// </list>
/// </summary>
public static class EFCoreExtensions
{
  /// <summary>
  /// Bind the item to a single-row EF Core table:
  /// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreEntity())</c>. The
  /// context factory is resolved from DI when the item binds.
  /// </summary>
  public static EFCoreEntityBinding<T, TContext> EFCoreEntity<T, TContext>(
    this ServiceBinding<T, TContext> service
  )
    where T : class
    where TContext : DbContext => new();

  /// <summary>
  /// Bind the item to a multi-row EF Core table, read eagerly:
  /// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreTable())</c>. The
  /// context factory is resolved from DI when the item binds.
  /// </summary>
  public static EFCoreTableBinding<TRow, TContext> EFCoreTable<TRow, TContext>(
    this ServiceBinding<IEnumerable<TRow>, TContext> service
  )
    where TRow : class
    where TContext : DbContext => new();

  /// <summary>
  /// Bind the item to a multi-row EF Core table, read lazily through a
  /// <see cref="DbQuery{T}"/> handle:
  /// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreQuery())</c>. The
  /// context factory is resolved from DI when the item binds.
  /// </summary>
  public static EFCoreQueryBinding<TRow, TContext> EFCoreQuery<TRow, TContext>(
    this ServiceBinding<IEnumerable<TRow>, TContext> service
  )
    where TRow : class
    where TContext : DbContext => new();
}
