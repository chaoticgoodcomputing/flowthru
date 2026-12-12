using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;

/// <summary>
/// A standalone <c>NpgsqlTable()</c> item for tests that drive items without
/// a hosted catalog. The item is declared the way a catalog declares it,
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().NpgsqlTable())</c>, and bound
/// against a service provider that holds the context factory. It opts into
/// every capability the table offers, so it can stream and move in place.
/// </summary>
internal static class BoundNpgsqlItem
{
  public static IItem<IEnumerable<TRow>> Of<TRow, TContext>(
    string label,
    Func<TContext> createContext,
    Func<NpgsqlTableBinding<TRow, TContext>, NpgsqlTableBinding<TRow, TContext>>? configure = null
  )
    where TRow : class
    where TContext : DbContext =>
    TestItems.Bind(
      Item.Of<IEnumerable<TRow>>(label)
        .Streamable()
        .StreamingSink()
        .BulkExportable()
        .BulkImportable()
        .Bind(b => (configure ?? (t => t))(b.Using<TContext>().NpgsqlTable())),
      Context(createContext)
    );

  /// <summary>
  /// The same table item declared without <c>.BulkImportable()</c>, so a
  /// transfer into it negotiates the streaming rung.
  /// </summary>
  public static IItem<IEnumerable<TRow>> WithoutBulkImport<TRow, TContext>(
    string label,
    Func<TContext> createContext,
    Func<NpgsqlTableBinding<TRow, TContext>, NpgsqlTableBinding<TRow, TContext>>? configure = null
  )
    where TRow : class
    where TContext : DbContext =>
    TestItems.Bind(
      Item.Of<IEnumerable<TRow>>(label)
        .Streamable()
        .StreamingSink()
        .BulkExportable()
        .Bind(b => (configure ?? (t => t))(b.Using<TContext>().NpgsqlTable())),
      Context(createContext)
    );

  /// <summary>The adapter <see cref="Of"/> binds its item to.</summary>
  public static IStorageAdapter<IEnumerable<TRow>> AdapterOf<TRow, TContext>(
    string label,
    Func<TContext> createContext,
    Func<NpgsqlTableBinding<TRow, TContext>, NpgsqlTableBinding<TRow, TContext>>? configure = null
  )
    where TRow : class
    where TContext : DbContext
  {
    var binding = Item.Of<IEnumerable<TRow>>(label)
      .Bind(b => (configure ?? (t => t))(b.Using<TContext>().NpgsqlTable()))
      .Binding!;
    return binding.CreateAdapter(Context(createContext).ForItem(label));
  }

  private static BindingContext Context<TContext>(Func<TContext> createContext)
    where TContext : DbContext =>
    new(
      services: new ServiceCollection()
        .AddSingleton<IDbContextFactory<TContext>>(
          new DelegateContextFactory<TContext>(createContext)
        )
        .BuildServiceProvider()
    );

  private sealed class DelegateContextFactory<TContext>(Func<TContext> create)
    : IDbContextFactory<TContext>
    where TContext : DbContext
  {
    public TContext CreateDbContext() => create();
  }
}
