using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Fixtures;

/// <summary>
/// Standalone EF Core items for tests that drive items without a hosted
/// catalog. Each is declared the way a catalog declares it
/// (<c>.Bind(b =&gt; b.Using&lt;TContext&gt;().EFCoreTable())</c>, …) and bound
/// against a service provider that holds the context factory.
/// </summary>
internal static class BoundEFCoreItem
{
  /// <summary>A <c>b.Using&lt;TContext&gt;().EFCoreTable()</c> item.</summary>
  /// <param name="label">The item's label.</param>
  /// <param name="factory">The context factory the binding resolves.</param>
  /// <param name="configure">Options on the binding (<c>.AllowEmpty()</c>, <c>.WithQuery(…)</c>, …).</param>
  /// <param name="constrain">A <c>.Constrain(…)</c> on the anchor, when given.</param>
  public static IItem<IEnumerable<TRow>> Table<TRow, TContext>(
    string label,
    IDbContextFactory<TContext> factory,
    Func<EFCoreTableBinding<TRow, TContext>, EFCoreTableBinding<TRow, TContext>>? configure = null,
    Func<StorageTraits, StorageTraits>? constrain = null
  )
    where TRow : class
    where TContext : DbContext =>
    TestItems.Bind(
      Anchor<IEnumerable<TRow>>(label, constrain)
        .Bind(b => (configure ?? (t => t))(b.Using<TContext>().EFCoreTable())),
      Context(factory)
    );

  /// <summary>A deferred <c>b.Using&lt;TContext&gt;().EFCoreQuery()</c> item.</summary>
  public static IItem<IEnumerable<TRow>> Query<TRow, TContext>(
    string label,
    IDbContextFactory<TContext> factory,
    Func<EFCoreQueryBinding<TRow, TContext>, EFCoreQueryBinding<TRow, TContext>>? configure = null
  )
    where TRow : class
    where TContext : DbContext =>
    TestItems.Bind(
      Item.Of<IEnumerable<TRow>>(label)
        .Bind(b => (configure ?? (q => q))(b.Using<TContext>().EFCoreQuery())),
      Context(factory)
    );

  /// <summary>A single-row <c>b.Using&lt;TContext&gt;().EFCoreEntity()</c> item.</summary>
  public static IItem<T> Entity<T, TContext>(
    string label,
    IDbContextFactory<TContext> factory,
    Func<EFCoreEntityBinding<T, TContext>, EFCoreEntityBinding<T, TContext>>? configure = null
  )
    where T : class
    where TContext : DbContext =>
    TestItems.Bind(
      Item.Of<T>(label).Bind(b => (configure ?? (e => e))(b.Using<TContext>().EFCoreEntity())),
      Context(factory)
    );

  /// <summary>A context factory over <paramref name="create"/>.</summary>
  public static IDbContextFactory<TContext> Factory<TContext>(Func<TContext> create)
    where TContext : DbContext => new DelegateContextFactory<TContext>(create);

  private static ItemAnchor<T, SingleEnvironment> Anchor<T>(
    string label,
    Func<StorageTraits, StorageTraits>? constrain
  )
    where T : notnull =>
    constrain is null ? Item.Of<T>(label) : Item.Of<T>(label).Constrain(constrain);

  private static BindingContext Context<TContext>(IDbContextFactory<TContext> factory)
    where TContext : DbContext =>
    new(services: new ServiceCollection().AddSingleton(factory).BuildServiceProvider());

  private sealed class DelegateContextFactory<TContext>(Func<TContext> create)
    : IDbContextFactory<TContext>
    where TContext : DbContext
  {
    public TContext CreateDbContext() => create();
  }
}
