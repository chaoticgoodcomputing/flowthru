using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IEnvironmentInvariantBindingLaws{T}"/> against every EF
/// Core binding, through <see cref="EFCoreTableBinding{TRow, TContext}"/>: its
/// bulk save is the fact every environment shares.
/// </summary>
[LawsSubject(typeof(EFCoreBinding<,,,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreTableEnvironmentInvariantLaws
  : IEnvironmentInvariantBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
      .Binding!;

  protected override IBinding<IEnumerable<TestEntity>>? CreateDifferentBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;
}

/// <summary>
/// Runs <see cref="IEnvironmentInvariantBindingLaws{T}"/> against
/// <see cref="EFCoreQueryBinding{TRow, TContext}"/>.
/// </summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryEnvironmentInvariantLaws
  : IEnvironmentInvariantBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

  protected override IBinding<IEnumerable<TestEntity>>? CreateDifferentBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreQuery()
          .WithBulkSave(BulkSave.TruncateAndInsert, new BulkSaveOptions { BatchSize = 10 })
      )
      .Binding!;
}
