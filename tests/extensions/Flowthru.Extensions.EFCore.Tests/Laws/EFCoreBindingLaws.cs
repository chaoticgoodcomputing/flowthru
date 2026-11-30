using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/>.
/// Its resource checks (database reachable, entities keyed) exercise the law
/// that every resource check is on a declared service.
/// </summary>
[TestFixture]
public class EFCoreTableBindingLaws : IBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };

  [Test]
  public void ContributesResourceChecks() =>
    Assert.That(CreateBinding().ResourceChecks, Is.Not.Empty);
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/>.</summary>
[TestFixture]
public class EFCoreQueryBindingLaws : IBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreEntityBinding{T, TContext}"/>.</summary>
[TestFixture]
public class EFCoreEntityBindingLaws : IBindingLaws<TestSingletonEntity>
{
  protected override IBinding<TestSingletonEntity> CreateBinding() =>
    Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };
}
