using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Fresh SQLite databases for one test, each its own file, deleted after the
/// test.
/// </summary>
internal sealed class SqliteDatabases
{
  private readonly List<string> _paths = [];

  /// <summary>A fresh, empty database.</summary>
  public IDbContextFactory<TestDbContext> Fresh()
  {
    var (factory, path) = TestDbContextFactoryBuilder.Build();
    _paths.Add(path);
    return factory;
  }

  public void DeleteAll()
  {
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    foreach (var path in _paths)
    {
      try
      {
        File.Delete(path);
      }
      catch (IOException) { }
    }
    _paths.Clear();
  }
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/>
/// on SQLite. An empty table is EF Core's missing source.
/// </summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<TestEntity>>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  private IStorageAdapter<IEnumerable<TestEntity>> Create()
  {
    var factory = _databases.Fresh();
    return new EFCoreStorageAdapter<TestEntity>(() => factory.CreateDbContext());
  }

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateMissingSource() => Create();

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TestEntity> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "alpha",
        Value = 1.5,
      },
      new()
      {
        Id = 2,
        Name = "beta",
        Value = -2,
      },
    ];
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="EFCoreQueryStorageAdapter{T}"/>
/// on SQLite. An empty table is EF Core's missing source.
/// </summary>
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryStorageAdapterLaws : IStorageAdapterLaws<IEnumerable<TestEntity>>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  private IStorageAdapter<IEnumerable<TestEntity>> Create()
  {
    var factory = _databases.Fresh();
    return new EFCoreQueryStorageAdapter<TestEntity>(() => factory.CreateDbContext());
  }

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateWellFormed() => Create();

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateMissingSource() => Create();

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TestEntity> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "alpha",
        Value = 1.5,
      },
    ];
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against <see cref="EFCoreSingleStorageAdapter{T}"/>
/// on SQLite. An empty table is EF Core's missing source.
/// </summary>
[LawsSubject(typeof(EFCoreSingleStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreSingleStorageAdapterLaws : IStorageAdapterLaws<TestSingletonEntity>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  private IStorageAdapter<TestSingletonEntity> Create()
  {
    var factory = _databases.Fresh();
    return new EFCoreSingleStorageAdapter<TestSingletonEntity>(() => factory.CreateDbContext());
  }

  protected override IStorageAdapter<TestSingletonEntity> CreateWellFormed() => Create();

  protected override IStorageAdapter<TestSingletonEntity> CreateMissingSource() => Create();

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override TestSingletonEntity SampleData { get; } =
    new() { Id = 1, Description = "one" };
}

/// <summary>
/// The fingerprinting EF Core adapter (<c>WithFingerprintColumn</c>) over
/// <see cref="TimestampedEntity"/> rows on SQLite.
/// </summary>
internal static class Timestamped
{
  public static EFCoreFingerprintingStorageAdapter<TimestampedEntity> Adapter(
    IDbContextFactory<TestDbContext> factory
  ) =>
    new EFCoreStorageAdapter<TimestampedEntity>(
      () => factory.CreateDbContext()
    ).WithFingerprintColumn(e => e.UpdatedAt);

  public static TimestampedEntity Row(int id, string name, int minute) =>
    new()
    {
      Id = id,
      Name = name,
      UpdatedAt = new DateTime(2026, 1, 1, 0, minute, 0),
    };
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against
/// <see cref="EFCoreFingerprintingStorageAdapter{T}"/> on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingStorageAdapterLaws
  : IStorageAdapterLaws<IEnumerable<TimestampedEntity>>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateWellFormed() =>
    Timestamped.Adapter(_databases.Fresh());

  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateMissingSource() =>
    Timestamped.Adapter(_databases.Fresh());

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override IEnumerable<TimestampedEntity> SampleData { get; } =
    [Timestamped.Row(1, "alpha", 1), Timestamped.Row(2, "beta", 2)];
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against
/// <see cref="EFCoreFingerprintingStorageAdapter{T}"/>: the mutation saves a
/// row with a later timestamp.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingAdapterFingerprintLaws : ISupportsFingerprintLaws
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override ISupportsFingerprint CreateProbe()
  {
    var adapter = Timestamped.Adapter(_databases.Fresh());
    var saved = adapter.Save([Timestamped.Row(1, "alpha", 1)]).Run().GetAwaiter().GetResult();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    return adapter;
  }

  protected override async Task Mutate(ISupportsFingerprint probe)
  {
    var adapter = (EFCoreFingerprintingStorageAdapter<TimestampedEntity>)probe;
    var saved = await adapter
      .Save([Timestamped.Row(1, "alpha", 1), Timestamped.Row(2, "beta", 5)])
      .Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }
}

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against
/// <see cref="EFCoreFingerprintingStorageAdapter{T}"/> on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingStagedWriteLaws
  : ISupportsStagedWriteLaws<IEnumerable<TimestampedEntity>>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateAdapter() =>
    Timestamped.Adapter(_databases.Fresh());

  protected override IEnumerable<TimestampedEntity> Stored { get; } =
    [Timestamped.Row(1, "stored", 1)];

  protected override IEnumerable<TimestampedEntity> Staged { get; } =
    [Timestamped.Row(2, "staged", 2), Timestamped.Row(3, "also staged", 3)];
}
