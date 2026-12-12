using Flowthru.Data.Catalog;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IStagedWriteBindingLaws{T}"/> against an EF Core store on
/// SQLite, with its context factory from the host's services.
/// </summary>
[Category("EFCore")]
public abstract class EFCoreStagedWriteBindingLaws<T> : IStagedWriteBindingLaws<T>
  where T : notnull
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;
  private ServiceProvider _services = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    _services = new ServiceCollection().AddSingleton(_factory).BuildServiceProvider();
  }

  [TearDown]
  public void TearDown()
  {
    _services.Dispose();
    File.Delete(_dbPath);
  }

  protected override BindingContext Context =>
    new BindingContext(services: _services).ForItem("Staged");
}

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/>.</summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
public class EFCoreTableStagedWriteBindingLaws
  : EFCoreStagedWriteBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

  protected override IEnumerable<TestEntity> Stored { get; } =
    [
      new()
      {
        Id = 1,
        Name = "stored",
        Value = 1.5,
      },
    ];

  protected override IEnumerable<TestEntity> Staged { get; } =
    [
      new()
      {
        Id = 2,
        Name = "staged",
        Value = 2.25,
      },
      new()
      {
        Id = 3,
        Name = "also staged",
        Value = -4,
      },
    ];
}

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/>.</summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
public class EFCoreQueryStagedWriteBindingLaws
  : EFCoreStagedWriteBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

  protected override IEnumerable<TestEntity> Stored { get; } =
    [
      new()
      {
        Id = 1,
        Name = "stored",
        Value = 1.5,
      },
    ];

  protected override IEnumerable<TestEntity> Staged { get; } =
    [
      new()
      {
        Id = 2,
        Name = "staged",
        Value = 2.25,
      },
    ];
}

/// <summary>Runs <see cref="IStagedWriteBindingLaws{T}"/> against <see cref="EFCoreEntityBinding{T, TContext}"/>.</summary>
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[TestFixture]
public class EFCoreEntityStagedWriteBindingLaws : EFCoreStagedWriteBindingLaws<TestSingletonEntity>
{
  protected override IBinding<TestSingletonEntity> CreateBinding() =>
    Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

  protected override TestSingletonEntity Stored { get; } = new() { Id = 1, Description = "stored" };

  protected override TestSingletonEntity Staged { get; } = new() { Id = 2, Description = "staged" };
}
