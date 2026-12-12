using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>An EF Core table on a SQLite file, with its context factory in the host's services.</summary>
internal sealed class SqliteHost : IDisposable
{
  public SqliteHost()
  {
    (Factory, DbPath) = TestDbContextFactoryBuilder.Build();
    Services = new ServiceCollection().AddSingleton(Factory).BuildServiceProvider();
  }

  public IDbContextFactory<TestDbContext> Factory { get; }

  public string DbPath { get; }

  public ServiceProvider Services { get; }

  public BindingContext Context(string label) =>
    new BindingContext(services: Services).ForItem(label);

  public void Dispose()
  {
    Services.Dispose();
    SqliteConnection.ClearAllPools();
    File.Delete(DbPath);
  }
}

/// <summary>Runs <see cref="IStageableBindingLaws{T}"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreTableStageableLaws : IStageableBindingLaws<IEnumerable<TestEntity>>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Orders");

  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;
}

/// <summary>Runs <see cref="IStageableBindingLaws{T}"/> against <see cref="EFCoreEntityBinding{T, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreEntityStageableLaws : IStageableBindingLaws<TestSingletonEntity>
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Orders");

  protected override IBinding<TestSingletonEntity> CreateBinding() =>
    Item.Of<TestSingletonEntity>("Singleton")
      .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      .Binding!;
}

/// <summary>Runs <see cref="IStageableBindingLaws{T}"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryStageableLaws : IStageableBindingLaws<IEnumerable<TestEntity>>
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
}

/// <summary>Runs <see cref="INativePublishBindingLaws"/> against <see cref="EFCoreTableBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreTableNativePublishBindingLaws : INativePublishBindingLaws
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Published");

  protected override INativePublishBinding CreateBinding() =>
    (INativePublishBinding)
      Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<TestDbContext>().EFCoreTable())
        .Binding!;
}

/// <summary>Runs <see cref="INativePublishBindingLaws"/> against <see cref="EFCoreEntityBinding{T, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreEntityBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreEntityNativePublishBindingLaws : INativePublishBindingLaws
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Published");

  protected override INativePublishBinding CreateBinding() =>
    (INativePublishBinding)
      Item.Of<TestSingletonEntity>("Singleton")
        .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
        .Binding!;
}

/// <summary>Runs <see cref="INativePublishBindingLaws"/> against <see cref="EFCoreQueryBinding{TRow, TContext}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryNativePublishBindingLaws : INativePublishBindingLaws
{
  private SqliteHost _host = null!;

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost() => _host.Dispose();

  protected override BindingContext Context => _host.Context("Published");

  protected override INativePublishBinding CreateBinding() =>
    (INativePublishBinding)
      Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<TestDbContext>().EFCoreQuery())
        .Binding!;
}

/// <summary>
/// Runs <see cref="ISupportsNativePublishLaws{TRow}"/> against an EF Core
/// table on SQLite and its derived staging table, which a native publish
/// copies in with an <c>INSERT … SELECT</c>.
/// </summary>
[LawsSubject(typeof(EFCoreNativePublish))]
[TestFixture]
[Category("EFCore")]
public class EFCoreNativePublishLaws : ISupportsNativePublishLaws<TestEntity>
{
  private SqliteHost _host = null!;
  private readonly Dictionary<
    ISupportsNativePublish,
    IStorageAdapter<IEnumerable<TestEntity>>
  > _adapters = [];

  [SetUp]
  public void StartHost() => _host = new SqliteHost();

  [TearDown]
  public void StopHost()
  {
    _adapters.Clear();
    _host.Dispose();
  }

  private static EFCoreTableBinding<TestEntity, TestDbContext> Binding() =>
    (EFCoreTableBinding<TestEntity, TestDbContext>)
      Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<TestDbContext>().EFCoreTable())
        .Binding!;

  private ISupportsNativePublish Track(IBinding<IEnumerable<TestEntity>> binding, string label)
  {
    var context = _host.Context(label);
    var adapter = binding.CreateAdapter(context);
    Ok(((ISupportsProvisioning)adapter).Provision()).GetAwaiter().GetResult();
    var publish = ((INativePublishBinding)binding).CreateNativePublish(context);
    _adapters[publish] = adapter;
    return publish;
  }

  protected override ISupportsNativePublish CreateStore(string name) => Track(Binding(), name);

  protected override ISupportsNativePublish CreateStaging(string name)
  {
    var binding = Binding();
    return Track(
      binding.DeriveStaging(new StagingRequest<IEnumerable<TestEntity>>(name, binding)),
      $"{name}.Staging"
    );
  }

  protected override async Task Write(
    ISupportsNativePublish store,
    IReadOnlyList<TestEntity> rows
  ) => await Ok(_adapters[store].Save(rows));

  protected override async Task<IReadOnlyList<TestEntity>> Read(ISupportsNativePublish store) =>
    (await Ok(_adapters[store].Load())).ToList();

  protected override IReadOnlyList<TestEntity> Rows() =>
    [
      new()
      {
        Id = 1,
        Name = "one",
        Value = 1.5,
      },
      new()
      {
        Id = 2,
        Name = "two",
        Value = -2,
      },
    ];

  protected override IReadOnlyList<TestEntity> OtherRows() =>
    [
      new()
      {
        Id = 9,
        Name = "old",
        Value = 0,
      },
    ];

  private static async Task<T> Ok<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success ok => ok.Value,
      EffResult<T>.Failure err => throw new AssertionException(err.Error.ToString()),
      _ => throw new InvalidOperationException(),
    };
}
