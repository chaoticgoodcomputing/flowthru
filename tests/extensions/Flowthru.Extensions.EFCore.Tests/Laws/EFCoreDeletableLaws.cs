using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>Runs <see cref="IDeletableBindingLaws{T}"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreTableDeletableLaws : IDeletableBindingLaws<IEnumerable<TestEntity>>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Transient");

  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

  protected override IEnumerable<TestEntity> Sample => EFCoreDeletes.Rows;
}

/// <summary>Runs <see cref="IDeletableBindingLaws{T}"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryDeletableLaws : IDeletableBindingLaws<IEnumerable<TestEntity>>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Transient");

  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
      .Binding!;

  protected override IEnumerable<TestEntity> Sample => EFCoreDeletes.Rows;
}

/// <summary>Runs <see cref="IDeletableBindingLaws{T}"/> against <see cref="EFCoreEntityBinding{T, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreEntityDeletableLaws : IDeletableBindingLaws<TestSingletonEntity>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Transient");

  protected override IBinding<TestSingletonEntity> CreateBinding() =>
    Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;

  protected override TestSingletonEntity Sample => new() { Id = 1, Description = "one" };
}

/// <summary>
/// Runs <see cref="ISupportsDeleteLaws"/> against the delete an EF Core table
/// binding builds, on SQLite. A query that filters the table can't delete.
/// </summary>
[LawsSubject(typeof(EFCoreDelete<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreDeleteLaws : ISupportsDeleteLaws
{
  private SqliteHost _host = null!;
  private readonly Dictionary<ISupportsDelete, IStorageAdapter<IEnumerable<TestEntity>>> _tables =
  [];

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost()
  {
    _tables.Clear();
    _host.Dispose();
  }

  private ISupportsDelete Delete(
    Func<
      EFCoreTableBinding<TestEntity, TestDbContext>,
      EFCoreTableBinding<TestEntity, TestDbContext>
    >? configure = null
  )
  {
    var context = _host.Context("Items");
    var binding = (configure ?? (t => t))(
      (EFCoreTableBinding<TestEntity, TestDbContext>)
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable())
          .Binding!
    );
    var delete = binding.CreateDelete(context);
    // Exists is judged on the whole table, whatever the delete's filter.
    _tables[delete] = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!.CreateAdapter(context);
    return delete;
  }

  private async Task Seed(ISupportsDelete subject) =>
    Assert.That(
      await _tables[subject].Save(EFCoreDeletes.Rows).Run(),
      Is.InstanceOf<EffResult<FlowUnit>.Success>()
    );

  protected override ISupportsDelete CreateEmpty() => Delete();

  protected override async Task<ISupportsDelete> CreateHoldingData()
  {
    var subject = Delete();
    await Seed(subject);
    return subject;
  }

  protected override async Task<ISupportsDelete?> CreateUndeletable()
  {
    var subject = Delete(t => t.WithQuery(rows => rows.Where(r => r.Value > 1)));
    await Seed(subject);
    return subject;
  }

  protected override FlowIO<bool> Exists(ISupportsDelete subject) => _tables[subject].Exists();
}

internal static class EFCoreDeletes
{
  public static readonly TestEntity[] Rows =
  [
    new()
    {
      Id = 1,
      Name = "one",
      Value = 1,
    },
    new()
    {
      Id = 2,
      Name = "two",
      Value = 2,
    },
  ];
}
