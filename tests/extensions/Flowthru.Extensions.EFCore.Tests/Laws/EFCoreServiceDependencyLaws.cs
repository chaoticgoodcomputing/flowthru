using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// The shared shape of the EFCore adapters' service dependency laws: each
/// adapter over a fresh SQLite database file.
/// </summary>
public abstract class EFCoreServiceDependencyLaws<T> : IHasServiceDependenciesLaws<T>
  where T : notnull
{
  private string _dbPath = null!;

  /// <summary>The factory for this law's database.</summary>
  protected IDbContextFactory<TestDbContext> Factory { get; private set; } = null!;

  [SetUp]
  public void SetUp() => (Factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown()
  {
    if (File.Exists(_dbPath))
      File.Delete(_dbPath);
  }
}

/// <summary>Runs <see cref="IHasServiceDependenciesLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/>.</summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
public class EFCoreStorageAdapterServiceDependencyLaws
  : EFCoreServiceDependencyLaws<IEnumerable<TestEntity>>
{
  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TestEntity>(() => Factory.CreateDbContext());
}

/// <summary>Runs <see cref="IHasServiceDependenciesLaws{T}"/> against <see cref="EFCoreQueryStorageAdapter{T}"/>.</summary>
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
[TestFixture]
public class EFCoreQueryStorageAdapterServiceDependencyLaws
  : EFCoreServiceDependencyLaws<IEnumerable<TestEntity>>
{
  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreQueryStorageAdapter<TestEntity>(() => Factory.CreateDbContext());
}

/// <summary>Runs <see cref="IHasServiceDependenciesLaws{T}"/> against <see cref="EFCoreSingleStorageAdapter{T}"/>.</summary>
[LawsSubject(typeof(EFCoreSingleStorageAdapter<>))]
[TestFixture]
public class EFCoreSingleStorageAdapterServiceDependencyLaws
  : EFCoreServiceDependencyLaws<TestSingletonEntity>
{
  protected override IStorageAdapter<TestSingletonEntity> CreateAdapter() =>
    new EFCoreSingleStorageAdapter<TestSingletonEntity>(() => Factory.CreateDbContext());
}

/// <summary>
/// Runs <see cref="IHasServiceDependenciesLaws{T}"/> against
/// <see cref="EFCoreFingerprintingStorageAdapter{T}"/>.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
public class EFCoreFingerprintingStorageAdapterServiceDependencyLaws
  : EFCoreServiceDependencyLaws<IEnumerable<TimestampedEntity>>
{
  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TimestampedEntity>(
      () => Factory.CreateDbContext()
    ).WithFingerprintColumn(t => t.UpdatedAt);
}
