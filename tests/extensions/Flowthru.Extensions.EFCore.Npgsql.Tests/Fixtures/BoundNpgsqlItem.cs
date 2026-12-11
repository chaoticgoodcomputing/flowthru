using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;

/// <summary>
/// A standalone <c>NpgsqlTable()</c> item for tests that drive items without
/// a hosted catalog. The item is bound the way a catalog binds it: the
/// <c>.Bind(b =&gt; b.Using&lt;TContext&gt;().NpgsqlTable())</c> description is
/// turned into an adapter against a service provider that holds the
/// context factory.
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
    new Item<IEnumerable<TRow>>(label, AdapterOf(label, createContext, configure));

  /// <summary>The adapter <see cref="Of"/> binds its item to.</summary>
  public static IStorageAdapter<IEnumerable<TRow>> AdapterOf<TRow, TContext>(
    string label,
    Func<TContext> createContext,
    Func<NpgsqlTableBinding<TRow, TContext>, NpgsqlTableBinding<TRow, TContext>>? configure = null
  )
    where TRow : class
    where TContext : DbContext
  {
    var services = new ServiceCollection()
      .AddSingleton<IDbContextFactory<TContext>>(
        new DelegateContextFactory<TContext>(createContext)
      )
      .BuildServiceProvider();
    var binding = Item.Of<IEnumerable<TRow>>(label)
      .Bind(b => (configure ?? (t => t))(b.Using<TContext>().NpgsqlTable()))
      .Binding!;
    return binding.CreateAdapter(new BindingContext(services: services).ForItem(label));
  }

  private sealed class DelegateContextFactory<TContext>(Func<TContext> create)
    : IDbContextFactory<TContext>
    where TContext : DbContext
  {
    public TContext CreateDbContext() => create();
  }
}
