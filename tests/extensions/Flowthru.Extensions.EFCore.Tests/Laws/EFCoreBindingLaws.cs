using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/>.
/// Its resource checks (database reachable, entities keyed) exercise the law
/// that every resource check is on a declared service.
/// </summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
public class EFCoreTableBindingLaws : IBindingLaws<IEnumerable<TestEntity>>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Items");

  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };

  protected override IEnumerable<IEnumerable<TestEntity>> SampleValues() =>
    [
      [
        new TestEntity
        {
          Id = 1,
          Name = "one",
          Value = 1.5,
        },
        new TestEntity
        {
          Id = 2,
          Name = "two",
          Value = -2,
        },
      ],
    ];

  /// <summary>A table's rows come back in no particular order.</summary>
  protected override void AssertSameValue(
    IEnumerable<TestEntity> expected,
    IEnumerable<TestEntity> actual
  ) => Assert.That(actual, Is.EquivalentTo(expected));

  [Test]
  public void ContributesResourceChecks() =>
    Assert.That(CreateBinding().ResourceChecks, Is.Not.Empty);
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/>.</summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
public class EFCoreQueryBindingLaws : IBindingLaws<IEnumerable<TestEntity>>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Items");

  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };

  protected override IEnumerable<IEnumerable<TestEntity>> SampleValues() =>
    [
      [
        new TestEntity
        {
          Id = 1,
          Name = "one",
          Value = 1.5,
        },
        new TestEntity
        {
          Id = 2,
          Name = "two",
          Value = -2,
        },
      ],
    ];

  /// <summary>A table's rows come back in no particular order.</summary>
  protected override void AssertSameValue(
    IEnumerable<TestEntity> expected,
    IEnumerable<TestEntity> actual
  ) => Assert.That(actual, Is.EquivalentTo(expected));
}

/// <summary>Runs <see cref="IBindingLaws{T}"/> against <see cref="EFCoreEntityBinding{T, TContext}"/>.</summary>
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[TestFixture]
public class EFCoreEntityBindingLaws : IBindingLaws<TestSingletonEntity>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Singleton");

  protected override IBinding<TestSingletonEntity> CreateBinding() =>
    Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

  protected override IReadOnlyDictionary<string, string> ChangedValues() =>
    new Dictionary<string, string> { ["AllowEmpty"] = "true" };

  protected override IEnumerable<TestSingletonEntity> SampleValues() =>
    [new TestSingletonEntity { Id = 1, Description = "the one" }];
}
