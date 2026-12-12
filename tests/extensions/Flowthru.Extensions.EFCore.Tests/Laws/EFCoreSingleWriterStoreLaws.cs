using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>Two SQLite files, the store under test and another, removed after each law.</summary>
internal sealed class TwoSqliteFiles : IDisposable
{
  public TwoSqliteFiles()
  {
    (Factory, _path) = TestDbContextFactoryBuilder.Build();
    (Other, _otherPath) = TestDbContextFactoryBuilder.Build();
  }

  private readonly string _path;
  private readonly string _otherPath;

  public IDbContextFactory<TestDbContext> Factory { get; }

  public IDbContextFactory<TestDbContext> Other { get; }

  public static IDbContextFactory<TestDbContext> InMemory() =>
    new TestSqliteFactory(
      new DbContextOptionsBuilder<TestDbContext>()
        .UseInMemoryDatabase($"flowthru-single-writer-{Guid.NewGuid():N}")
        .Options
    );

  public void Dispose()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_path);
    File.Delete(_otherPath);
  }
}

/// <summary>Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreTableSingleWriterStoreLaws : IHasSingleWriterStoreLaws<IEnumerable<TestEntity>>
{
  private TwoSqliteFiles _files = null!;

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown() => _files.Dispose();

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TestEntity>(() => _files.Factory.CreateDbContext());

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapterOverAnotherStore() =>
    new EFCoreStorageAdapter<TestEntity>(() => _files.Other.CreateDbContext());

  protected override bool ExpectedSingleWriter => true;
}

/// <summary>
/// Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against
/// <see cref="EFCoreStorageAdapter{T}"/> over an injected SQLite context, which
/// can't stage but still writes the single-writer database.
/// </summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreInjectedContextSingleWriterStoreLaws
  : IHasSingleWriterStoreLaws<IEnumerable<TestEntity>>
{
  private TwoSqliteFiles _files = null!;
  private readonly List<DbContext> _contexts = [];

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown()
  {
    foreach (var context in _contexts)
      context.Dispose();
    _contexts.Clear();
    _files.Dispose();
  }

  private TestDbContext Track(TestDbContext context)
  {
    _contexts.Add(context);
    return context;
  }

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TestEntity>(Track(_files.Factory.CreateDbContext()));

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapterOverAnotherStore() =>
    new EFCoreStorageAdapter<TestEntity>(Track(_files.Other.CreateDbContext()));

  protected override bool ExpectedSingleWriter => true;
}

/// <summary>Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against <see cref="EFCoreQueryStorageAdapter{T}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQuerySingleWriterStoreLaws : IHasSingleWriterStoreLaws<IEnumerable<TestEntity>>
{
  private TwoSqliteFiles _files = null!;

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown() => _files.Dispose();

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreQueryStorageAdapter<TestEntity>(() => _files.Factory.CreateDbContext());

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapterOverAnotherStore() =>
    new EFCoreQueryStorageAdapter<TestEntity>(() => _files.Other.CreateDbContext());

  protected override bool ExpectedSingleWriter => true;
}

/// <summary>Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against <see cref="EFCoreSingleStorageAdapter{T}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreSingleStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreEntitySingleWriterStoreLaws : IHasSingleWriterStoreLaws<TestSingletonEntity>
{
  private TwoSqliteFiles _files = null!;

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown() => _files.Dispose();

  protected override IStorageAdapter<TestSingletonEntity> CreateAdapter() =>
    new EFCoreSingleStorageAdapter<TestSingletonEntity>(() => _files.Factory.CreateDbContext());

  protected override IStorageAdapter<TestSingletonEntity> CreateAdapterOverAnotherStore() =>
    new EFCoreSingleStorageAdapter<TestSingletonEntity>(() => _files.Other.CreateDbContext());

  protected override bool ExpectedSingleWriter => true;
}

/// <summary>
/// Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against
/// <see cref="EFCoreStorageAdapter{T}"/> on EF Core's in-memory provider,
/// which admits concurrent writers.
/// </summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreInMemorySingleWriterStoreLaws
  : IHasSingleWriterStoreLaws<IEnumerable<TestEntity>>
{
  private readonly IDbContextFactory<TestDbContext> _factory = TwoSqliteFiles.InMemory();

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TestEntity>(() => _factory.CreateDbContext());

  protected override IStorageAdapter<IEnumerable<TestEntity>>? CreateAdapterOverAnotherStore() =>
    null;

  protected override bool ExpectedSingleWriter => false;
}

/// <summary>
/// Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against the adapter an
/// <c>EFCoreTable().WithFingerprintColumn(…)</c> binding builds, on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingSingleWriterStoreLaws
  : IHasSingleWriterStoreLaws<IEnumerable<TimestampedEntity>>
{
  private TwoSqliteFiles _files = null!;

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown() => _files.Dispose();

  private static IStorageAdapter<IEnumerable<TimestampedEntity>> Bound(
    IDbContextFactory<TestDbContext> factory
  ) =>
    Item.Of<IEnumerable<TimestampedEntity>>("ts")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt))
      .Binding!.CreateAdapter(
        new BindingContext(
          services: new ServiceCollection().AddSingleton(factory).BuildServiceProvider()
        )
      );

  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateAdapter() =>
    Bound(_files.Factory);

  protected override IStorageAdapter<
    IEnumerable<TimestampedEntity>
  > CreateAdapterOverAnotherStore() => Bound(_files.Other);

  protected override bool ExpectedSingleWriter => true;
}
