using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.PreFlight.EFCore;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// <c>.WithBulkSave(…)</c> on SQLite: the binding reports each strategy's
/// write mode, the saves SQLite runs write the table, and the ones it can't
/// run refuse the item when it binds.
/// </summary>
[TestFixture]
[Category("EFCore")]
public class BulkSaveTests
{
  private IDbContextFactory<TestDbContext> _factory = null!;
  private string _dbPath = null!;
  private ServiceProvider _services = null!;

  [SetUp]
  public async Task SetUp()
  {
    (_factory, _dbPath) = TestDbContextFactoryBuilder.Build();
    _services = new ServiceCollection().AddSingleton(_factory).BuildServiceProvider();
    await using var ctx = _factory.CreateDbContext();
    ctx.Items.AddRange(Row(1, "one"), Row(2, "two"));
    await ctx.SaveChangesAsync();
  }

  [TearDown]
  public async Task TearDown()
  {
    await _services.DisposeAsync();
    try
    {
      File.Delete(_dbPath);
    }
    catch (IOException) { }
  }

  internal static TestEntity Row(int id, string name) =>
    new()
    {
      Id = id,
      Name = name,
      Value = id * 1.5,
    };

  private static async Task<T> Ok<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success success => success.Value,
      EffResult<T>.Failure failed => throw new AssertionException(
        $"Expected success, got {failed.Error}."
      ),
    };

  internal static IEnumerable<string> Names(IEnumerable<TestEntity> rows) =>
    rows.OrderBy(r => r.Id).Select(r => $"{r.Id}:{r.Name}");

  private BindingContext Context => new BindingContext(services: _services).ForItem("Items");

  // TestEntity's int key is generated on add by EF Core's convention, so the
  // writes that check ids keep the rows' own.
  private static readonly BulkSaveOptions KeepIds = new() { KeepIdentity = true };

  private IStorageAdapter<IEnumerable<TestEntity>> Table(
    BulkSave save,
    BulkSaveOptions? options = null
  ) =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(save, options))
      .Binding!.CreateAdapter(Context);

  // ── The binding ───────────────────────────────────────────────────────

  private static IEnumerable<TestCaseData> SavesAndModes()
  {
    yield return new TestCaseData(BulkSave.Insert, WriteMode.Append).SetArgDisplayNames("Insert");
    yield return new TestCaseData(
      BulkSave.TruncateAndInsert,
      WriteMode.Overwrite
    ).SetArgDisplayNames("TruncateAndInsert");
    yield return new TestCaseData(BulkSave.InsertOrUpdate, WriteMode.Merge).SetArgDisplayNames(
      "InsertOrUpdate"
    );
    yield return new TestCaseData(
      BulkSave.InsertOrUpdateOrDelete,
      WriteMode.Overwrite
    ).SetArgDisplayNames("InsertOrUpdateOrDelete");
  }

  [TestCaseSource(nameof(SavesAndModes))]
  public void WithBulkSave_ReportsTheSavesWriteMode(BulkSave save, WriteMode expected)
  {
    var table = Item.Of<IEnumerable<TestEntity>>("Rows")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(save))
      .Binding!;
    var query = Item.Of<IEnumerable<TestEntity>>("Rows")
      .Bind(b => b.Using<TestDbContext>().EFCoreQuery().WithBulkSave(save))
      .Binding!;

    Assert.That(table.Traits.WriteMode, Is.EqualTo(expected));
    Assert.That(query.Traits.WriteMode, Is.EqualTo(expected));
  }

  [Test]
  public void WithBulkSave_KeepsTheStrategyAndOptions()
  {
    var options = new BulkSaveOptions { BatchSize = 500, TimeoutSeconds = 30 };

    var binding = Item.Of<IEnumerable<TestEntity>>("Rows")
      .Bind(b =>
        b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.TruncateAndInsert, options)
      )
      .Binding!;

    var table = (EFCoreTableBinding<TestEntity, TestDbContext>)binding;
    Assert.That(table.BulkStrategy, Is.EqualTo(BulkSave.TruncateAndInsert));
    Assert.That(table.BulkOptions, Is.EqualTo(options));
    Assert.That(table.SaveFunc, Is.Not.Null);
  }

  [Test]
  public void WithBulkSave_WithoutOptions_UsesTheDefaults()
  {
    var table = new EFCoreTableBinding<TestEntity, TestDbContext>().WithBulkSave(BulkSave.Insert);

    Assert.That(table.BulkOptions, Is.EqualTo(new BulkSaveOptions()));
    Assert.That(table.BulkOptions!.BatchSize, Is.EqualTo(2000));
  }

  [Test]
  public void WithSave_AfterWithBulkSave_ReplacesTheBulkSave()
  {
    static Task Custom(TestDbContext db, IEnumerable<TestEntity> rows, CancellationToken ct) =>
      Task.CompletedTask;

    var table = new EFCoreTableBinding<TestEntity, TestDbContext>()
      .WithBulkSave(BulkSave.InsertOrUpdate)
      .WithSave(Custom, WriteMode.Append);

    Assert.That(table.BulkStrategy, Is.Null);
    Assert.That(table.BulkOptions, Is.Null);
    Assert.That(table.SaveWriteMode, Is.EqualTo(WriteMode.Append));
    Assert.That(
      table.ResourceChecks.Select(c => c.Label),
      Has.None.EqualTo(EFCoreBulk.ServerShouldRunMerge)
    );
  }

  [Test]
  public void WithBulkSave_AnUndefinedStrategy_Throws() =>
    Assert.That(
      () => new EFCoreTableBinding<TestEntity, TestDbContext>().WithBulkSave((BulkSave)42),
      Throws.InstanceOf<ArgumentOutOfRangeException>()
    );

  [Test]
  public void TheMatchingSaves_AddTheServerVersionCheck()
  {
    IReadOnlyList<string> Labels(BulkSave save) =>
      new EFCoreTableBinding<TestEntity, TestDbContext>()
        .WithBulkSave(save)
        .ResourceChecks.Select(c => c.Label)
        .ToList();

    var plain = EFCoreChecks.For<TestDbContext>().Select(c => c.Label).ToList();
    Assert.Multiple(() =>
    {
      Assert.That(Labels(BulkSave.Insert), Is.EqualTo(plain));
      Assert.That(Labels(BulkSave.TruncateAndInsert), Is.EqualTo(plain));
      Assert.That(
        Labels(BulkSave.InsertOrUpdate),
        Is.EqualTo(plain.Append(EFCoreBulk.ServerShouldRunMerge))
      );
      Assert.That(
        Labels(BulkSave.InsertOrUpdateOrDelete),
        Is.EqualTo(plain.Append(EFCoreBulk.ServerShouldRunMergeDelete))
      );
    });
  }

  // ── The writes SQLite runs ────────────────────────────────────────────

  [Test]
  public async Task Insert_AppendsToTheStoredRows()
  {
    var adapter = Table(BulkSave.Insert, KeepIds);

    await Ok(adapter.Save([Row(3, "three"), Row(4, "four")]));

    Assert.That(
      Names(await Ok(adapter.Load())),
      Is.EqualTo(new[] { "1:one", "2:two", "3:three", "4:four" })
    );
  }

  [Test]
  public async Task Insert_WritesEveryColumn()
  {
    var adapter = Table(BulkSave.Insert, KeepIds);

    await Ok(adapter.Save([Row(3, "three")]));

    var stored = (await Ok(adapter.Load())).Single(r => r.Id == 3);
    Assert.That(stored, Is.EqualTo(Row(3, "three")));
  }

  [Test]
  public async Task Insert_InSeveralBatches_WritesEveryRow()
  {
    var adapter = Table(BulkSave.Insert, KeepIds with { BatchSize = 7 });
    var rows = Enumerable.Range(3, 50).Select(i => Row(i, $"row-{i}")).ToList();

    await Ok(adapter.Save(rows));

    Assert.That((await Ok(adapter.Load())).Count(), Is.EqualTo(52));
  }

  [Test]
  public async Task KeepIdentity_WritesTheRowsOwnKeys()
  {
    var adapter = Table(BulkSave.TruncateAndInsert, KeepIds);
    var rows = Enumerable.Range(101, 100).Select(i => Row(i, $"row-{i}")).ToList();

    await Ok(adapter.Save(rows));

    Assert.That(
      (await Ok(adapter.Load())).Select(r => r.Id).Order(),
      Is.EqualTo(Enumerable.Range(101, 100))
    );
  }

  [Test]
  public async Task WithoutKeepIdentity_TheDatabaseAssignsGeneratedKeys()
  {
    // The pattern the SpaceflightsStagingSchema example relies on: rows
    // arrive with Id = 0 and the database numbers them.
    var adapter = Table(BulkSave.Insert);

    await Ok(adapter.Save([Row(0, "three"), Row(0, "four")]));

    var ids = (await Ok(adapter.Load())).Select(r => r.Id).ToList();
    Assert.That(ids, Is.Unique.And.Count.EqualTo(4).And.All.GreaterThan(0));
  }

  [Test]
  public async Task KeyNeverGenerated_IsWrittenAsIs()
  {
    var dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-bulk-natural-{Guid.NewGuid():N}.db");
    try
    {
      var options = new DbContextOptionsBuilder<NaturalKeyContext>()
        .UseSqlite($"Data Source={dbPath}")
        .Options;
      IDbContextFactory<NaturalKeyContext> factory = new NaturalKeyFactory(options);
      await using (var ctx = factory.CreateDbContext())
        await ctx.Database.EnsureCreatedAsync();
      await using var services = new ServiceCollection()
        .AddSingleton(factory)
        .BuildServiceProvider();
      var adapter = Item.Of<IEnumerable<TestEntity>>("Items")
        .Bind(b => b.Using<NaturalKeyContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
        .Binding!.CreateAdapter(new BindingContext(services: services).ForItem("Items"));

      await Ok(adapter.Save([Row(40, "forty"), Row(41, "forty-one")]));

      Assert.That(
        Names(await Ok(adapter.Load())),
        Is.EqualTo(new[] { "40:forty", "41:forty-one" })
      );
    }
    finally
    {
      Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
      File.Delete(dbPath);
    }
  }

  [Test]
  public async Task TruncateAndInsert_ReplacesTheStoredRows()
  {
    var adapter = Table(BulkSave.TruncateAndInsert, KeepIds);

    await Ok(adapter.Save([Row(2, "two, again"), Row(3, "three")]));

    Assert.That(Names(await Ok(adapter.Load())), Is.EqualTo(new[] { "2:two, again", "3:three" }));
  }

  [Test]
  public async Task TruncateAndInsert_OfNoRows_EmptiesTheTable()
  {
    var adapter = Table(BulkSave.TruncateAndInsert);

    await Ok(adapter.Save([]));

    await using var ctx = _factory.CreateDbContext();
    Assert.That(await ctx.Items.CountAsync(), Is.Zero);
  }

  [Test]
  public async Task AFailedBulkSave_LeavesTheTableAsItWas()
  {
    var adapter = Table(BulkSave.TruncateAndInsert, KeepIds);

    // The second row's key collides with the first: the truncate and the
    // first row roll back with it.
    var result = await adapter.Save([Row(5, "five"), Row(5, "five again")]).Run();

    Assert.That(result, Is.Not.InstanceOf<EffResult<FlowUnit>.Success>());
    Assert.That(Names(await Ok(adapter.Load())), Is.EqualTo(new[] { "1:one", "2:two" }));
  }

  [Test]
  public async Task Query_TruncateAndInsert_ReplacesTheStoredRows()
  {
    var adapter = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>().EFCoreQuery().WithBulkSave(BulkSave.TruncateAndInsert, KeepIds)
      )
      .Binding!.CreateAdapter(Context);

    await Ok(adapter.Save([Row(7, "seven")]));

    await using var ctx = _factory.CreateDbContext();
    Assert.That(
      Names(await ctx.Items.AsNoTracking().ToListAsync()),
      Is.EqualTo(new[] { "7:seven" })
    );
  }

  // ── Owned types ───────────────────────────────────────────────────────

  internal static Sample Sampled(int id, string label, double mass, string? note = null) =>
    new()
    {
      Id = id,
      Label = label,
      Measurements = new()
      {
        Mass = mass,
        Unit = "kg",
        Calibration = new() { Year = 2020 + id },
      },
      Note = note is null ? null : new() { Text = note },
    };

  private static async Task WithOwnedDatabase(
    Func<IDbContextFactory<OwnedDbContext>, BindingContext, Task> test
  )
  {
    var dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-bulk-owned-{Guid.NewGuid():N}.db");
    try
    {
      IDbContextFactory<OwnedDbContext> factory = new OwnedDbContextFactory(
        new DbContextOptionsBuilder<OwnedDbContext>().UseSqlite($"Data Source={dbPath}").Options
      );
      await using (var ctx = factory.CreateDbContext())
        await ctx.Database.EnsureCreatedAsync();
      await using var services = new ServiceCollection()
        .AddSingleton(factory)
        .BuildServiceProvider();
      await test(factory, new BindingContext(services: services).ForItem("Samples"));
    }
    finally
    {
      Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
      File.Delete(dbPath);
    }
  }

  [TestCase(BulkSave.Insert)]
  [TestCase(BulkSave.TruncateAndInsert)]
  public Task OwnedTypesInTheOwnersTable_AreWritten(BulkSave save) =>
    WithOwnedDatabase(
      async (factory, context) =>
      {
        var adapter = Item.Of<IEnumerable<Sample>>("Samples")
          .Bind(b => b.Using<OwnedDbContext>().EFCoreTable().WithBulkSave(save))
          .Binding!.CreateAdapter(context);
        Sample[] rows = [Sampled(1, "a", 1.5, note: "checked"), Sampled(2, "b", 2.5)];

        await Ok(adapter.Save(rows));

        await using var ctx = factory.CreateDbContext();
        Assert.That(
          await ctx.Samples.AsNoTracking().OrderBy(s => s.Id).ToListAsync(),
          Is.EqualTo(rows)
        );
      }
    );

  [Test]
  public Task OwnedTypes_AreWrittenByTheSink() =>
    WithOwnedDatabase(
      async (factory, _) =>
      {
        Sample[] rows = [Sampled(1, "a", 1.5, note: "checked"), Sampled(2, "b", 2.5)];

        await Ok(
          FlowSource
            .FromEnumerable(rows)
            .Compile()
            .Into(BulkSink.Insert<Sample, OwnedDbContext>(factory))
        );

        await using var ctx = factory.CreateDbContext();
        Assert.That(
          await ctx.Samples.AsNoTracking().OrderBy(s => s.Id).ToListAsync(),
          Is.EqualTo(rows)
        );
      }
    );

  [Test]
  public Task AnOwnedCollection_RefusesTheItemWhenItBinds() =>
    WithOwnedDatabase(
      (_, context) =>
      {
        var binding = Item.Of<IEnumerable<Batch>>("Batches")
          .Bind(b => b.Using<OwnedDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
          .Binding!;

        var refused = Assert.Throws<BindingRefusedException>(() => binding.CreateAdapter(context));

        Assert.That(refused!.Error.DiagnosticCode, Is.EqualTo("FTEF3001"));
        Assert.That(refused.Message, Does.Contain("Readings (an owned collection)"));
        return Task.CompletedTask;
      }
    );

  [Test]
  public Task AnOwnedTypeThatMayBeNull_WithValueProperties_RefusesTheItem() =>
    WithOwnedDatabase(
      (_, context) =>
      {
        var binding = Item.Of<IEnumerable<Reading>>("Readings")
          .Bind(b => b.Using<OwnedDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
          .Binding!;

        var refused = Assert.Throws<BindingRefusedException>(() => binding.CreateAdapter(context));

        Assert.That(refused!.Error.DiagnosticCode, Is.EqualTo("FTEF3001"));
        Assert.That(refused.Message, Does.Contain("Calibration (an owned type that may be null"));
        return Task.CompletedTask;
      }
    );

  // ── Staged ────────────────────────────────────────────────────────────

  private static IEnumerable<TestCaseData> SqliteSaves()
  {
    yield return new TestCaseData(BulkSave.Insert).SetArgDisplayNames("Insert");
    yield return new TestCaseData(BulkSave.TruncateAndInsert).SetArgDisplayNames(
      "TruncateAndInsert"
    );
  }

  [TestCaseSource(nameof(SqliteSaves))]
  public async Task ABulkSave_Stages_AndReadsBackInsideTheTransaction(BulkSave save)
  {
    var adapter = (ISupportsStagedWrite<IEnumerable<TestEntity>>)Table(save, KeepIds);

    var staged = await Ok(adapter.Stage([Row(3, "three")]));
    var read = Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Discard());

    Assert.That(read, Does.Contain("3:three"));
    await using var ctx = _factory.CreateDbContext();
    Assert.That(
      Names(await ctx.Items.AsNoTracking().ToListAsync()),
      Is.EqualTo(new[] { "1:one", "2:two" })
    );
  }

  [TestCaseSource(nameof(SqliteSaves))]
  public async Task ABulkSave_Published_IsCommitted(BulkSave save)
  {
    var adapter = (ISupportsStagedWrite<IEnumerable<TestEntity>>)Table(save, KeepIds);

    var staged = await Ok(adapter.Stage([Row(3, "three")]));
    var read = Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Publish());

    await using var ctx = _factory.CreateDbContext();
    Assert.That(Names(await ctx.Items.AsNoTracking().ToListAsync()), Is.EqualTo(read));
  }

  // ── Refused when the item binds ───────────────────────────────────────

  [TestCase(BulkSave.InsertOrUpdate)]
  [TestCase(BulkSave.InsertOrUpdateOrDelete)]
  public void OnSqlite_TheMatchingSaves_RefuseTheItemWhenItBinds(BulkSave save)
  {
    var refused = Assert.Throws<BindingRefusedException>(() => Table(save));

    var error = (EFCorePreFlightError.BulkSaveUnsupported)refused!.Error;
    Assert.That(error.DiagnosticCode, Is.EqualTo("FTEF3001"));
    Assert.That(error.Save, Is.EqualTo(save));
    Assert.That(error.ItemLabel, Is.EqualTo("Items"));
    Assert.That(error.Message, Does.Contain("SQLite has no MERGE"));
  }

  [Test]
  public void OnSqlite_InsertOrUpdateOrDelete_PointsAtTruncateAndInsert()
  {
    var refused = Assert.Throws<BindingRefusedException>(
      () => Table(BulkSave.InsertOrUpdateOrDelete)
    );

    Assert.That(refused!.Message, Does.Contain("BulkSave.TruncateAndInsert"));
  }

  [TestCase(BulkSave.Insert)]
  [TestCase(BulkSave.TruncateAndInsert)]
  [TestCase(BulkSave.InsertOrUpdate)]
  [TestCase(BulkSave.InsertOrUpdateOrDelete)]
  public void OnANonRelationalProvider_EveryBulkSave_RefusesTheItem(BulkSave save)
  {
    IDbContextFactory<TestDbContext> inMemory = new InMemoryFactory(
      new DbContextOptionsBuilder<TestDbContext>()
        .UseInMemoryDatabase($"bulk-{Guid.NewGuid():N}")
        .Options
    );
    using var services = new ServiceCollection().AddSingleton(inMemory).BuildServiceProvider();
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(save))
      .Binding!;

    var refused = Assert.Throws<BindingRefusedException>(
      () => binding.CreateAdapter(new BindingContext(services: services).ForItem("Items"))
    );

    Assert.That(refused!.Error.DiagnosticCode, Is.EqualTo("FTEF3001"));
    Assert.That(refused.Message, Does.Contain("isn't a relational database"));
  }

  [Test]
  public void WithoutABulkSave_TheItemBindsOnAnyProvider()
  {
    IDbContextFactory<TestDbContext> inMemory = new InMemoryFactory(
      new DbContextOptionsBuilder<TestDbContext>()
        .UseInMemoryDatabase($"bulk-{Guid.NewGuid():N}")
        .Options
    );
    using var services = new ServiceCollection().AddSingleton(inMemory).BuildServiceProvider();
    var binding = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable())
      .Binding!;

    Assert.That(
      () => binding.CreateAdapter(new BindingContext(services: services).ForItem("Items")),
      Throws.Nothing
    );
  }

  public sealed class UpsertCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Source =>
      Declare(Item.Of<IEnumerable<TestEntity>>("Source").Bind(b => b.Memory()));

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.InsertOrUpdate))
      );
  }

  [Test]
  public async Task OnSqlite_AnUpsertingItem_FailsHermeticPreFlight_WithFTEF3001()
  {
    var ran = false;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<UpsertCatalog>();
      b.RegisterFlow<UpsertCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            f =>
              f.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
                "upsert",
                rows =>
                {
                  ran = true;
                  return rows;
                },
                c.Source,
                c.Items
              )
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = ValidationDepth.Hermetic });

    Assert.That(result.IsSuccess, Is.False);
    var cause = (
      (RuntimeError.PreFlightFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
    ).Cause;
    var external = (PreFlightError.External)cause;
    Assert.That(external.Cause.DiagnosticCode, Is.EqualTo("FTEF3001"));
    Assert.That(external.Message, Does.Contain("Items").And.Contain("InsertOrUpdate"));
    Assert.That(ran, Is.False);
  }

  // ── Server versions ───────────────────────────────────────────────────

  [TestCase("16.4 (Debian 16.4-1.pgdg120+1)", 16)]
  [TestCase("17.0", 17)]
  [TestCase(" 15", 15)]
  [TestCase("16.00.1000", 16)]
  [TestCase("", null)]
  [TestCase("unknown", null)]
  [TestCase(null, null)]
  public void MajorVersion_ReadsTheLeadingNumber(string? version, int? expected) =>
    Assert.That(EFCoreBulk.MajorVersion(version), Is.EqualTo(expected));

  [Test]
  public async Task OnSqlite_TheServerCheck_HasNothingToRefuse()
  {
    await using var ctx = _factory.CreateDbContext();

    // SQLite's matching saves are refused when the item binds; the server
    // check has nothing to add.
    Assert.That(await EFCoreBulk.ServerRefusal(ctx, BulkSave.InsertOrUpdate, default), Is.Null);
  }

  private sealed class NaturalKeyContext(DbContextOptions<NaturalKeyContext> options)
    : DbContext(options)
  {
    public DbSet<TestEntity> Items => Set<TestEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
      modelBuilder.Entity<TestEntity>().Property(e => e.Id).ValueGeneratedNever();
  }

  private sealed class NaturalKeyFactory(DbContextOptions<NaturalKeyContext> options)
    : IDbContextFactory<NaturalKeyContext>
  {
    public NaturalKeyContext CreateDbContext() => new(options);
  }

  private sealed class InMemoryFactory(DbContextOptions<TestDbContext> options)
    : IDbContextFactory<TestDbContext>
  {
    public TestDbContext CreateDbContext() => new(options);
  }
}
