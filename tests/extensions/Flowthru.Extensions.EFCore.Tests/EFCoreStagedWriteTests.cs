using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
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
        Item.Of<TestSingletonEntity>("Singleton").Bind(b => b.Using<TestDbContext>().EFCoreEntity())
      );

    // Unstaged and fingerprinted, over the same SQLite file.
    public IItem<IEnumerable<TimestampedEntity>> Stamped =>
      Declare(
        Item.Of<IEnumerable<TimestampedEntity>>("Stamped")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithFingerprintColumn(e => e.UpdatedAt))
      );
  }

  private static BuiltFlow MixedFlow(MixedCatalog catalog, bool stagedFirst)
  {
    var singleton = new TestSingletonEntity { Id = 1, Description = "written" };
    return FlowBuilder.CreateFlow(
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
  }

  private async Task<ServiceProvider> MixedHostAsync(bool stagedFirst, params TestEntity[] incoming)
  {
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(incoming));
    MergingCatalog.InputPath = _inputPath;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<MixedCatalog>();
      b.RegisterFlow<MixedCatalog>("mixed", c => MixedFlow(c, stagedFirst));
    });
    return services.BuildServiceProvider();
  }

  private static readonly TestEntity Changed =
    new()
    {
      Id = 2,
      Name = "two, changed",
      Value = 22,
    };

  /// <summary>
  /// A step that stages one write into a SQLite database and writes another
  /// to it directly fails pre-flight (FT3025), whichever output comes first,
  /// and writes nothing.
  /// </summary>
  [TestCase(true)]
  [TestCase(false)]
  public async Task StagedAndUnstagedOutputsOverOneSqliteDatabase_AreRefusedAtPreFlight(
    bool stagedFirst
  )
  {
    await SeedAsync();
    await using var sp = await MixedHostAsync(stagedFirst, Changed);

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("mixed", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    Assert.That(result.PreFlightFailed, Is.True, () => string.Join("; ", result.StepResults));
    var mix = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .OfType<Flowthru.Validation.PreFlight.PreFlightError.StagedWriteMix>()
      .Single();
    Assert.That(mix.Staged, Is.EqualTo(new[] { "Items" }));
    Assert.That(mix.Unstaged, Is.EqualTo(new[] { "Singleton" }));
    Assert.That(mix.Store, Is.EqualTo($"SQLite database '{_dbPath}'"));
    Assert.That(mix.Message, Does.Contain($"into SQLite database '{_dbPath}', which"));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("seeded"));
  }

  /// <summary>
  /// A fingerprinted table still names its SQLite database as its single
  /// writer, so writing it directly beside a staged write into the same
  /// database fails pre-flight (FT3025) too.
  /// </summary>
  [Test]
  public async Task AFingerprintedOutputBesideAStagedOne_IsRefusedAtPreFlight()
  {
    await SeedAsync();
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(new[] { Changed }));
    MergingCatalog.InputPath = _inputPath;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<MixedCatalog>();
      b.RegisterFlow<MixedCatalog>(
        "stamped",
        c =>
          FlowBuilder.CreateFlow(
            "stamped",
            p =>
              p.AddStep<
                IEnumerable<TestEntity>,
                IEnumerable<TestEntity>,
                IEnumerable<TimestampedEntity>
              >(
                "stamped",
                rows => (rows, Array.Empty<TimestampedEntity>()),
                c.Incoming,
                (c.Items, c.Stamped)
              )
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("stamped", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    var mix = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .OfType<Flowthru.Validation.PreFlight.PreFlightError.StagedWriteMix>()
      .Single();
    Assert.That(mix.Staged, Is.EqualTo(new[] { "Items" }));
    Assert.That(mix.Unstaged, Is.EqualTo(new[] { "Stamped" }));
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
  }

  /// <summary>
  /// Run without pre-flight, the mix still fails the step, at once rather than
  /// after the database's busy timeout, naming FT3025, whichever output comes
  /// first. The staged write is never published.
  /// </summary>
  [TestCase(true)]
  [TestCase(false)]
  public async Task StagedAndUnstagedOutputsOverOneSqliteDatabase_FailTheStep_WithoutPreFlight(
    bool stagedFirst
  )
  {
    await SeedAsync();
    await using var sp = await MixedHostAsync(stagedFirst, Changed);
    var flow = MixedFlow(sp.GetRequiredService<MixedCatalog>(), stagedFirst);

    var timer = System.Diagnostics.Stopwatch.StartNew();
    var result = await flow.RunAsync();
    timer.Stop();

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failed.Error.Message, Does.Contain("FT3025"));
    Assert.That(failed.Error.Message, Does.Contain($"SQLite database '{_dbPath}'"));
    Assert.That(timer.Elapsed, Is.LessThan(TimeSpan.FromSeconds(5)), "no lock wait");
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
  }

  // ── A context that can't stage, beside a staged write ────────────────

  /// <summary>
  /// A second context over the same SQLite file whose execution strategy
  /// retries, so it refuses the transaction a staged write needs.
  /// </summary>
  public sealed class RetryingDbContext(DbContextOptions<RetryingDbContext> options)
    : DbContext(options)
  {
    public DbSet<TestSingletonEntity> Singleton => Set<TestSingletonEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
      modelBuilder.Entity<TestSingletonEntity>().HasKey(e => e.Id);
  }

  private sealed class RetryingFactory(string path) : IDbContextFactory<RetryingDbContext>
  {
    public RetryingDbContext CreateDbContext() =>
      new(
        new DbContextOptionsBuilder<RetryingDbContext>()
          .UseSqlite($"Data Source={path}", o => o.ExecutionStrategy(d => new RetryingStrategy(d)))
          .Options
      );
  }

  private sealed class RetryingStrategy(
    Microsoft.EntityFrameworkCore.Storage.ExecutionStrategyDependencies dependencies
  )
    : Microsoft.EntityFrameworkCore.Storage.ExecutionStrategy(
      dependencies,
      maxRetryCount: 3,
      maxRetryDelay: TimeSpan.FromMilliseconds(1)
    )
  {
    protected override bool ShouldRetryOn(Exception exception) => false;
  }

  public sealed class RetryingMixCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Incoming")
          .Bind(b => b.Json().AtPath(MergingCatalog.InputPath))
      );

    // Staged: checked after the merge, through a context that can stage.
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

    // Checked after the write too, but its context retries, so it can't
    // stage and is written directly into the same SQLite file.
    public IItem<TestSingletonEntity> Singleton =>
      Declare(
        Item.Of<TestSingletonEntity>("Singleton")
          .Check(
            condition: s => s.Description != "rejected",
            label: "the description should not be rejected",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<RetryingDbContext>().EFCoreEntity())
      );
  }

  /// <summary>
  /// Through a real catalog, a step whose outputs share one SQLite file, one
  /// staged and one over a context that retries (so it can't stage and is
  /// written directly), fails pre-flight with FT3025 and writes nothing.
  /// </summary>
  [Test]
  public async Task AContextThatCantStage_BesideAStagedOutput_IsRefusedWithFT3025()
  {
    await SeedAsync();
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(new[] { Changed }));
    MergingCatalog.InputPath = _inputPath;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddSingleton<IDbContextFactory<RetryingDbContext>>(new RetryingFactory(_dbPath));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<RetryingMixCatalog>();
      b.RegisterFlow<RetryingMixCatalog>(
        "retrying",
        c =>
          FlowBuilder.CreateFlow(
            "retrying",
            p =>
              p.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>, TestSingletonEntity>(
                "retrying",
                rows => (rows, new TestSingletonEntity { Id = 1, Description = "written" }),
                c.Incoming,
                (c.Items, c.Singleton)
              )
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("retrying", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    Assert.That(result.PreFlightFailed, Is.True, () => string.Join("; ", result.StepResults));
    var failure = result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Single(e => e.Cause is Flowthru.Validation.PreFlight.PreFlightError.StagedWriteMix);
    var mix = (Flowthru.Validation.PreFlight.PreFlightError.StagedWriteMix)failure.Cause;
    Assert.That(mix.Staged, Is.EqualTo(new[] { "Items" }));
    Assert.That(mix.Unstaged, Is.EqualTo(new[] { "Singleton" }));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(mix).DiagnosticCode,
      Is.EqualTo("FT3025")
    );
    Assert.That(await StoredItemsAsync(), Is.EqualTo(Seeded));
    Assert.That(await StoredDescriptionAsync(), Is.EqualTo("seeded"));
  }
}

// ── Laws ──────────────────────────────────────────────────────────────────

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/> on SQLite.</summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[LawsSubject(typeof(EFCoreStaging))]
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
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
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
[LawsSubject(typeof(EFCoreSingleStorageAdapter<>))]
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
