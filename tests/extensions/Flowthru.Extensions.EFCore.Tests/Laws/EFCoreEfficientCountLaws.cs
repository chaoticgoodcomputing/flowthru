using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>An isolated SQLite database per law, for the EF Core count laws.</summary>
public abstract class EFCoreCountLawsBase<TRow> : IHasEfficientCountLaws<IEnumerable<TRow>>
{
  protected IDbContextFactory<TestDbContext> Factory { get; private set; } = null!;
  private string _dbPath = null!;

  [SetUp]
  public void CreateDatabase() => (Factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void DeleteDatabase()
  {
    try
    {
      File.Delete(_dbPath);
    }
    catch (IOException) { }
  }

  protected override int CountOf(IEnumerable<TRow> value) => value.Count();
}

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="EFCoreStorageAdapter{T}"/>, whole and filtered: the count
/// follows the query.
/// </summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture(false)]
[TestFixture(true)]
[Category("EFCore")]
public class EFCoreTableEfficientCountLaws(bool filtered) : EFCoreCountLawsBase<TestEntity>
{
  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    filtered
      ? new EFCoreStorageAdapter<TestEntity>(
        () => Factory.CreateDbContext(),
        allowEmptyData: true,
        queryCustomizer: q => q.Where(e => e.Value > 0)
      )
      : new EFCoreStorageAdapter<TestEntity>(() => Factory.CreateDbContext(), allowEmptyData: true);

  protected override IStorageAdapter<IEnumerable<TestEntity>>? CreateWriter() =>
    filtered ? new EFCoreStorageAdapter<TestEntity>(() => Factory.CreateDbContext()) : null;

  protected override IEnumerable<TestEntity> SampleData => EFCoreCountRows.Entities;
}

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="EFCoreQueryStorageAdapter{T}"/>, whole and filtered.
/// </summary>
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
[TestFixture(false)]
[TestFixture(true)]
[Category("EFCore")]
public class EFCoreQueryEfficientCountLaws(bool filtered) : EFCoreCountLawsBase<TestEntity>
{
  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    filtered
      ? new EFCoreQueryStorageAdapter<TestEntity>(
        () => Factory.CreateDbContext(),
        allowEmptyData: true,
        queryCustomizer: q => q.Where(e => e.Value > 0)
      )
      : new EFCoreQueryStorageAdapter<TestEntity>(
        () => Factory.CreateDbContext(),
        allowEmptyData: true
      );

  protected override IStorageAdapter<IEnumerable<TestEntity>>? CreateWriter() =>
    filtered ? new EFCoreQueryStorageAdapter<TestEntity>(() => Factory.CreateDbContext()) : null;

  protected override IEnumerable<TestEntity> SampleData => EFCoreCountRows.Entities;
}

/// <summary>
/// Runs <see cref="IHasEfficientCountLaws{T}"/> against
/// <see cref="EFCoreFingerprintingStorageAdapter{T}"/>, which counts through
/// the adapter it wraps.
/// </summary>
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreFingerprintingEfficientCountLaws : EFCoreCountLawsBase<TimestampedEntity>
{
  protected override IStorageAdapter<IEnumerable<TimestampedEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TimestampedEntity>(
      () => Factory.CreateDbContext(),
      allowEmptyData: true
    ).WithFingerprintColumn(e => e.UpdatedAt);

  protected override IEnumerable<TimestampedEntity> SampleData { get; } =
    [
      new()
      {
        Id = 1,
        Name = "one",
        UpdatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
      },
      new()
      {
        Id = 2,
        Name = "two",
        UpdatedAt = new DateTime(2026, 1, 2, 0, 0, 0, DateTimeKind.Utc),
      },
    ];
}

internal static class EFCoreCountRows
{
  // The filtered fixtures hide the row with a negative value.
  public static IReadOnlyList<TestEntity> Entities { get; } =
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
      new()
      {
        Id = 3,
        Name = "three",
        Value = 3,
      },
    ];
}
