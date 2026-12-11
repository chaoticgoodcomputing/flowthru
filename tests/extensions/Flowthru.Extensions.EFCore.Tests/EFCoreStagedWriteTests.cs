using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// An EF Core binding stages a write as a transaction, so a failed
/// <c>AfterWrite</c> check rolls the write back instead of leaving it committed
/// and marked invalid. The checks read inside the transaction.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreStagedWriteTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;
  private string _inputPath = null!;

  [SetUp]
  public void SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    _inputPath = Path.Combine(Path.GetTempPath(), $"flowthru-staged-input-{Guid.NewGuid():N}.json");
  }

  [TearDown]
  public void TearDown()
  {
    foreach (var path in new[] { _dbPath, _inputPath })
    {
      try
      {
        File.Delete(path);
      }
      catch (IOException) { }
    }
  }

  // ── Traits ────────────────────────────────────────────────────────────

  [Test]
  public void EveryEFCoreBinding_StagesWritesThroughItsHalves_WhateverItsWriteMode()
  {
    static Task Upsert(TestDbContext db, IEnumerable<TestEntity> rows, CancellationToken ct) =>
      Task.CompletedTask;

    IEnumerable<object> bindings =
    [
      Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<TestDbContext>().EFCoreTable())
        .Binding!,
      Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithSave(Upsert, WriteMode.Merge))
        .Binding!,
      Item.Of<TestSingletonEntity>("Singleton")
        .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
        .Binding!,
    ];

    // A format half that stages, on a medium half that can hold the stage.
    Assert.That(
      bindings.Select(b =>
        b.GetType()
          .GetInterfaces()
          .Any(i =>
            i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IStagedWriteBinding<>)
          )
        && b is IStagingMedium
      ),
      Is.All.True
    );
  }

  // ── A step's merging save ─────────────────────────────────────────────

  private static readonly TestEntity[] Seeded =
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

  private static async Task Upsert(
    TestDbContext db,
    IEnumerable<TestEntity> rows,
    CancellationToken ct
  )
  {
    foreach (var row in rows)
    {
      if (await db.Items.AnyAsync(e => e.Id == row.Id, ct))
        db.Items.Update(row);
      else
        db.Items.Add(row);
    }
    await db.SaveChangesAsync(ct);
  }

  public sealed class MergingCatalog : CatalogAbstract
  {
    public static string InputPath { get; set; } = "";

    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(Item.Of<IEnumerable<TestEntity>>("Incoming").Bind(b => b.Json().AtPath(InputPath)));

    // Checked after the merge: the step's rows alone always pass.
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Check(
            condition: r => r.RowCount().MustBeLessOrEqualTo(2),
            label: "the table should hold at most two rows",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithSave(Upsert, WriteMode.Merge))
      );

    public IItem<TestSingletonEntity> Singleton =>
      Declare(
        Item.Of<TestSingletonEntity>("Singleton")
          .Check(
            condition: s => s.Description != "rejected",
            label: "the description should not be rejected",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      );
  }

  private async Task<FlowResult> RunMergeAsync(params TestEntity[] incoming)
  {
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(incoming));
    MergingCatalog.InputPath = _inputPath;
    await using var sp = Host();
    var catalog = sp.GetRequiredService<MergingCatalog>();
    var flow = FlowBuilder.CreateFlow(
      "merge",
      b =>
        b.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
          "merge",
          rows => rows,
          catalog.Incoming,
          catalog.Items
        )
    );
    return await flow.RunAsync();
  }

  private async Task<FlowResult> RunTwoOutputsAsync(
    string description,
    params TestEntity[] incoming
  )
  {
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(incoming));
    MergingCatalog.InputPath = _inputPath;
    await using var sp = Host();
    var catalog = sp.GetRequiredService<MergingCatalog>();
    var flow = FlowBuilder.CreateFlow(
      "both",
      b =>
        b.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>, TestSingletonEntity>(
          "both",
          rows => (rows, new TestSingletonEntity { Id = 1, Description = description }),
          catalog.Incoming,
          (catalog.Items, catalog.Singleton)
        )
    );
    return await flow.RunAsync();
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b => b.RegisterCatalog<MergingCatalog>());
    return services.BuildServiceProvider();
  }

  private async Task SeedAsync()
  {
    await using var db = _factory.CreateDbContext();
    db.Items.AddRange(Seeded);
    db.Singleton.Add(new TestSingletonEntity { Id = 1, Description = "seeded" });
    await db.SaveChangesAsync();
  }

  private async Task<List<TestEntity>> StoredItemsAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.Items.AsNoTracking().OrderBy(e => e.Id).ToListAsync();
  }

  private async Task<string> StoredDescriptionAsync()
  {
    await using var db = _factory.CreateDbContext();
    return (await db.Singleton.AsNoTracking().SingleAsync()).Description;
  }

  private static RuntimeError.CheckFailed CheckFailure(FlowResult result)
  {
    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    return (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
  }

  [Test]
  public async Task AFailedAfterWriteCheck_OnAMergingSave_RollsTheWriteBack()
  {
    await SeedAsync();

    var result = await RunMergeAsync(
      new TestEntity
      {
        Id = 3,
        Name = "three",
        Value = 3,
      }
    );

    var cause = CheckFailure(result);
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(cause.ItemLabel, Is.EqualTo("Items"));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
  }

  [Test]
  public async Task APassingAfterWriteCheck_OnAMergingSave_CommitsTheWrite()
  {
    await SeedAsync();
    var changed = new TestEntity
    {
      Id = 2,
      Name = "two, changed",
      Value = 22,
    };

    var result = await RunMergeAsync(changed);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(new[] { Seeded[0], changed }));
  }

  /// <summary>
  /// SQLite admits one writer: two outputs over one database stage into one
  /// transaction, so the second doesn't wait on the first, and a failure in
  /// either rolls both back.
  /// </summary>
  [Test]
  public async Task TwoOutputsOverOneSqliteDatabase_OneFailing_RollsBothBack()
  {
    await SeedAsync();

    var result = await RunTwoOutputsAsync(
      "rejected",
      new TestEntity
      {
        Id = 1,
        Name = "one, changed",
        Value = 11,
      }
    );

    var cause = CheckFailure(result);
    Assert.That(cause.ItemLabel, Is.EqualTo("Singleton"));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("seeded"));
  }

  [Test]
  public async Task TwoOutputsOverOneSqliteDatabase_BothPassing_CommitsBoth()
  {
    await SeedAsync();
    var changed = new TestEntity
    {
      Id = 1,
      Name = "one, changed",
      Value = 11,
    };

    var result = await RunTwoOutputsAsync("accepted", changed);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(new[] { changed, Seeded[1] }));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("accepted"));
  }

  // ── An unstaged output beside a staged one ────────────────────────────

  public sealed class MixedCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Incoming")
          .Bind(b => b.Json().AtPath(MergingCatalog.InputPath))
      );

    // Staged: checked after the merge.
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Check(
            condition: r => r.RowCount().MustBeLessOrEqualTo(2),
            label: "the table should hold at most two rows",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithSave(Upsert, WriteMode.Merge))
      );

    // Unstaged: no AfterWrite check, over the same SQLite file.
    public IItem<TestSingletonEntity> Singleton =>
      Declare(
        Item.Of<TestSingletonEntity>("Singleton")
          .Bind(b =>
            FailSingletonSave
              ? b.Using<TestDbContext>()
                .EFCoreEntity()
                .WithSave(
                  (_, _, _) => throw new InvalidOperationException("the singleton save failed")
                )
              : b.Using<TestDbContext>().EFCoreEntity()
          )
      );

    public static bool FailSingletonSave { get; set; }
  }

  private Task<FlowResult> RunMixedOutputsAsync(bool stagedFirst, params TestEntity[] incoming) =>
    RunMixedOutputsAsync(stagedFirst, failSingletonSave: false, incoming);

  private async Task<FlowResult> RunMixedOutputsAsync(
    bool stagedFirst,
    bool failSingletonSave,
    params TestEntity[] incoming
  )
  {
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(incoming));
    MergingCatalog.InputPath = _inputPath;
    MixedCatalog.FailSingletonSave = failSingletonSave;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b => b.RegisterCatalog<MixedCatalog>());
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<MixedCatalog>();
    var singleton = new TestSingletonEntity { Id = 1, Description = "written" };
    var flow = FlowBuilder.CreateFlow(
      "mixed",
      b =>
      {
        if (stagedFirst)
        {
          b.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>, TestSingletonEntity>(
            "mixed",
            rows => (rows, singleton),
            catalog.Incoming,
            (catalog.Items, catalog.Singleton)
          );
        }
        else
        {
          b.AddStep<IEnumerable<TestEntity>, TestSingletonEntity, IEnumerable<TestEntity>>(
            "mixed",
            rows => (singleton, rows),
            catalog.Incoming,
            (catalog.Singleton, catalog.Items)
          );
        }
      }
    );
    return await flow.RunAsync();
  }

  /// <summary>
  /// An unstaged write stays in its store whichever output comes first: a
  /// failed check on a staged output over the same SQLite file rolls back only
  /// the staged write.
  /// </summary>
  [TestCase(true)]
  [TestCase(false)]
  public async Task AnUnstagedOutputOverAStagedOnesSqliteDatabase_StaysWhenTheStagedOneFails_InEitherOrder(
    bool stagedFirst
  )
  {
    await SeedAsync();

    var result = await RunMixedOutputsAsync(
      stagedFirst,
      new TestEntity
      {
        Id = 3,
        Name = "three",
        Value = 3,
      }
    );

    Assert.That(CheckFailure(result).ItemLabel, Is.EqualTo("Items"));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("written"));
  }

  [TestCase(true)]
  [TestCase(false)]
  public async Task AnUnstagedOutputOverAStagedOnesSqliteDatabase_CommitsBesideIt_InEitherOrder(
    bool stagedFirst
  )
  {
    await SeedAsync();
    var changed = new TestEntity
    {
      Id = 2,
      Name = "two, changed",
      Value = 22,
    };

    var result = await RunMixedOutputsAsync(stagedFirst, changed);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(new[] { Seeded[0], changed }));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("written"));
  }

  /// <summary>
  /// An unstaged save held until the staged output's transaction ends still
  /// fails the step when it fails, whichever output comes first.
  /// </summary>
  [TestCase(true)]
  [TestCase(false)]
  public async Task AFailingUnstagedSaveBesideAStagedOne_FailsTheStep_InEitherOrder(
    bool stagedFirst
  )
  {
    await SeedAsync();

    var result = await RunMixedOutputsAsync(
      stagedFirst,
      failSingletonSave: true,
      new TestEntity
      {
        Id = 2,
        Name = "two, changed",
        Value = 22,
      }
    );

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failed.Error.ToString(), Does.Contain("the singleton save failed"));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("seeded"));
  }
}

// ── Laws ──────────────────────────────────────────────────────────────────

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/> on SQLite.</summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreTableStagedWriteLaws : ISupportsStagedWriteLaws<IEnumerable<TestEntity>>
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown() => File.Delete(_dbPath);

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreStorageAdapter<TestEntity>(() => _factory.CreateDbContext());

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

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="EFCoreQueryStorageAdapter{T}"/> on SQLite.</summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreQueryStagedWriteLaws : ISupportsStagedWriteLaws<IEnumerable<TestEntity>>
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown() => File.Delete(_dbPath);

  protected override IStorageAdapter<IEnumerable<TestEntity>> CreateAdapter() =>
    new EFCoreQueryStorageAdapter<TestEntity>(() => _factory.CreateDbContext());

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

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="EFCoreSingleStorageAdapter{T}"/> on SQLite.</summary>
[TestFixture]
[Category("EFCore")]
public class EFCoreEntityStagedWriteLaws : ISupportsStagedWriteLaws<TestSingletonEntity>
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;

  [SetUp]
  public void SetUp() => (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();

  [TearDown]
  public void TearDown() => File.Delete(_dbPath);

  protected override IStorageAdapter<TestSingletonEntity> CreateAdapter() =>
    new EFCoreSingleStorageAdapter<TestSingletonEntity>(() => _factory.CreateDbContext());

  protected override TestSingletonEntity Stored { get; } = new() { Id = 1, Description = "stored" };

  protected override TestSingletonEntity Staged { get; } = new() { Id = 2, Description = "staged" };
}
