using System.Linq.Expressions;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// The adapter <c>EFCoreEntity().WithFingerprintColumn(…)</c> builds: an
/// entity adapter over the single <see cref="TimestampedEntity"/> row, with
/// <see cref="TimestampedEntity.UpdatedAt"/> as its fingerprint column.
/// </summary>
internal static class TimestampedEntityAdapter
{
  private static readonly Expression<Func<TimestampedEntity, DateTime>> UpdatedAt = e =>
    e.UpdatedAt;

  public static EFCoreFingerprintingEntityAdapter<TimestampedEntity> Over(
    IDbContextFactory<TestDbContext> factory
  ) =>
    new(
      new EFCoreSingleStorageAdapter<TimestampedEntity>(() => factory.CreateDbContext()),
      UpdatedAt
    );

  public static EFCoreFingerprintingEntityAdapter<TimestampedEntity> Over(
    Func<TestDbContext> open
  ) => new(new EFCoreSingleStorageAdapter<TimestampedEntity>(open), UpdatedAt);
}

/// <summary>
/// Runs <see cref="IStorageAdapterLaws{T}"/> against the fingerprinting
/// entity adapter (<see cref="EFCoreFingerprintingEntityAdapter{T}"/>) on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingEntityAdapterLaws : IStorageAdapterLaws<TimestampedEntity>
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override IStorageAdapter<TimestampedEntity> CreateWellFormed() =>
    TimestampedEntityAdapter.Over(_databases.Fresh());

  protected override IStorageAdapter<TimestampedEntity> CreateMissingSource() =>
    TimestampedEntityAdapter.Over(_databases.Fresh());

  protected override ValidationErrorType MissingSourceErrorType => ValidationErrorType.EmptyDataset;

  protected override TimestampedEntity SampleData { get; } = Timestamped.Row(1, "alpha", 1);
}

/// <summary>
/// Runs <see cref="ISupportsFingerprintLaws"/> against the fingerprinting
/// entity adapter: the mutation saves the row with a later timestamp.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingEntityAdapterFingerprintLaws : ISupportsFingerprintLaws
{
  private readonly SqliteDatabases _databases = new();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override ISupportsFingerprint CreateProbe()
  {
    var adapter = TimestampedEntityAdapter.Over(_databases.Fresh());
    var saved = adapter.Save(Timestamped.Row(1, "alpha", 1)).Run().GetAwaiter().GetResult();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    return adapter;
  }

  protected override async Task Mutate(ISupportsFingerprint probe)
  {
    var adapter = (EFCoreFingerprintingEntityAdapter<TimestampedEntity>)probe;
    var saved = await adapter.Save(Timestamped.Row(1, "alpha", 5)).Run();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
  }
}

/// <summary>
/// Runs <see cref="ISupportsStagedWriteLaws{T}"/> against the fingerprinting
/// entity adapter on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingEntityStagedWriteLaws : ISupportsStagedWriteLaws<TimestampedEntity>
{
  private readonly SqliteDatabases _databases = new();
  private IDbContextFactory<TestDbContext> _factory = null!;

  [SetUp]
  public void SetUp() => _factory = _databases.Fresh();

  [TearDown]
  public void TearDown() => _databases.DeleteAll();

  protected override IStorageAdapter<TimestampedEntity> CreateAdapter() =>
    TimestampedEntityAdapter.Over(_factory);

  protected override TimestampedEntity Stored { get; } = Timestamped.Row(1, "stored", 1);

  protected override TimestampedEntity Staged { get; } = Timestamped.Row(2, "staged", 2);
}

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against the fingerprinting
/// entity adapter.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
public class EFCoreFingerprintingEntityServiceDependencyLaws
  : EFCoreServiceDependencyLaws<TimestampedEntity>
{
  protected override IStorageAdapter<TimestampedEntity> CreateAdapter() =>
    TimestampedEntityAdapter.Over(Factory);
}

/// <summary>
/// Runs <see cref="IHasSingleWriterStoreLaws{T}"/> against the fingerprinting
/// entity adapter on SQLite.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingEntitySingleWriterStoreLaws
  : IHasSingleWriterStoreLaws<TimestampedEntity>
{
  private TwoSqliteFiles _files = null!;

  [SetUp]
  public void SetUp() => _files = new TwoSqliteFiles();

  [TearDown]
  public void TearDown() => _files.Dispose();

  protected override IStorageAdapter<TimestampedEntity> CreateAdapter() =>
    TimestampedEntityAdapter.Over(_files.Factory);

  protected override IStorageAdapter<TimestampedEntity> CreateAdapterOverAnotherStore() =>
    TimestampedEntityAdapter.Over(_files.Other);

  protected override bool ExpectedSingleWriter => true;
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against the fingerprinting
/// entity adapter on SQLite, a provider with no namespace Flowthru can own.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingEntityAdapter<>))]
[TestFixture]
public class EFCoreFingerprintingEntityProvisioningLaws : ISupportsProvisioningLaws
{
  private readonly List<string> _paths = [];

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    foreach (var path in _paths)
      File.Delete(path);
  }

  protected override Task<ISupportsProvisioning> CreateUnprovisioned()
  {
    var path = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-laws-{Guid.NewGuid():N}.db");
    _paths.Add(path);
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseSqlite($"Data Source={path}")
      .Options;
    return Task.FromResult<ISupportsProvisioning>(
      TimestampedEntityAdapter.Over(() => new TestDbContext(options))
    );
  }
}
