using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Flowthru.Tests.Kits.Validation;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests.Laws;

/// <summary>
/// Runs <see cref="IFlowSinkLaws{T}"/> against
/// <see cref="EFCoreBulkSink{T, TContext}"/> over an on-disk SQLite database,
/// three rows a batch.
/// </summary>
[LawsSubject(typeof(EFCoreBulkSink<,>))]
[TestFixture]
[Category("EFCore")]
public class EFCoreBulkSinkLaws : IFlowSinkLaws<TestEntity>
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void OpenDatabase() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void CloseDatabase()
  {
    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
  }

  protected override IFlowSink<TestEntity> CreateSink() =>
    BulkSink.Insert<TestEntity, TestDbContext>(
      _factory,
      new BulkSaveOptions { BatchSize = 3, KeepIdentity = true }
    );

  protected override IReadOnlyList<TestEntity> SampleRows =>
    [
      .. Enumerable
        .Range(1, 7)
        .Select(i => new TestEntity
        {
          Id = i,
          Name = $"row-{i}",
          Value = i,
        }),
    ];

  protected override async Task<IReadOnlyList<TestEntity>> ReadPublishedAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.Items.AsNoTracking().ToListAsync();
  }

  protected override object? KeyOf(TestEntity row) => (row.Id, row.Name);
}

/// <summary>Runs <see cref="IExtensionPreFlightErrorLaws"/> against every <see cref="EFCorePreFlightError"/>.</summary>
[LawsSubject(typeof(EFCorePreFlightError))]
[TestFixture]
[Category("EFCore")]
public class EFCorePreFlightErrorLaws : IExtensionPreFlightErrorLaws
{
  protected override IEnumerable<IExtensionPreFlightError> Variants =>
    [
      new EFCorePreFlightError.BulkSaveUnsupported(
        "Orders",
        BulkSave.InsertOrUpdate,
        "Microsoft.EntityFrameworkCore.Sqlite",
        "SQLite has no MERGE."
      ),
      new EFCorePreFlightError.BulkSaveUnsupported(
        "Lines",
        BulkSave.Insert,
        "Microsoft.EntityFrameworkCore.InMemory",
        "it isn't a relational database."
      ),
      new EFCorePreFlightError.BulkSaveServerTooOld(
        "ShopDbContext",
        BulkSave.InsertOrUpdateOrDelete,
        "PostgreSQL 16.4",
        "PostgreSQL 17 or later"
      ),
      new EFCorePreFlightError.BulkSaveServerTooOld(
        "ShopDbContext",
        BulkSave.InsertOrUpdate,
        "PostgreSQL 14.1",
        "PostgreSQL 15 or later"
      ),
      new EFCorePreFlightError.BulkSaveVariesByEnvironment(
        "Orders",
        [new("Development", null), new("Production", BulkSave.InsertOrUpdate)]
      ),
    ];
}

/// <summary>
/// Runs <see cref="IStagedWriteBindingLaws{T}"/> against an
/// <see cref="EFCoreTableBinding{TRow, TContext}"/> whose save is a bulk save.
/// </summary>
[LawsSubject(typeof(EFCoreTableBinding<,>))]
[TestFixture]
public class EFCoreTableBulkSaveStagedWriteBindingLaws
  : EFCoreStagedWriteBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreTable()
          .WithBulkSave(BulkSave.TruncateAndInsert, new BulkSaveOptions { KeepIdentity = true })
      )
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

/// <summary>
/// Runs <see cref="IStagedWriteBindingLaws{T}"/> against an
/// <see cref="EFCoreQueryBinding{TRow, TContext}"/> whose save is a bulk save.
/// </summary>
[LawsSubject(typeof(EFCoreQueryBinding<,>))]
[TestFixture]
public class EFCoreQueryBulkSaveStagedWriteBindingLaws
  : EFCoreStagedWriteBindingLaws<IEnumerable<TestEntity>>
{
  protected override IBinding<IEnumerable<TestEntity>> CreateBinding() =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreQuery()
          .WithBulkSave(BulkSave.TruncateAndInsert, new BulkSaveOptions { KeepIdentity = true })
      )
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
