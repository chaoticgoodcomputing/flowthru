using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// Provisioning on a provider with no namespaces Flowthru can own (SQLite):
/// a run still creates the missing table an item writes, adds only, and
/// claims only that table, identified by its definition, which
/// <c>flowthru clean</c> may drop from the file.
/// </summary>
[TestFixture]
public class EFCoreProvisioningTests
{
  private string _dbPath = null!;
  private DbContextOptions<TestDbContext> _options = null!;

  [SetUp]
  public void SetUp()
  {
    _dbPath = Path.Combine(Path.GetTempPath(), $"flowthru-efcore-prov-{Guid.NewGuid():N}.db");
    _options = new DbContextOptionsBuilder<TestDbContext>()
      .UseSqlite($"Data Source={_dbPath}")
      .Options;
  }

  [TearDown]
  public void TearDown()
  {
    SqliteConnection.ClearAllPools();
    File.Delete(_dbPath);
  }

  private EFCoreStorageAdapter<TestEntity> Adapter() => new(() => new TestDbContext(_options));

  private long CountTables(string name)
  {
    using var connection = new SqliteConnection($"Data Source={_dbPath}");
    connection.Open();
    using var command = connection.CreateCommand();
    command.CommandText =
      $"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{name}'";
    return (long)command.ExecuteScalar()!;
  }

  private static async Task<T> Run<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success ok => ok.Value,
      EffResult<T>.Failure err => throw new AssertionException(err.Error.ToString()),
      _ => throw new InvalidOperationException(),
    };

  [Test]
  public async Task Provision_CreatesTheMissingTable_WhenOtherTablesExist()
  {
    // A table of the context already exists, which EnsureCreated gives up on.
    using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
    {
      connection.Open();
      using var command = connection.CreateCommand();
      command.CommandText = "CREATE TABLE \"Singleton\" (\"Id\" INTEGER PRIMARY KEY)";
      command.ExecuteNonQuery();
    }
    var adapter = Adapter();

    var result = await Run(adapter.Provision());

    Assert.That(result.CreatedNamespaceObjectId, Is.Null);
    Assert.That(
      result.CreatedTables.Select(t => t.Table.Name),
      Is.EqualTo(new[] { "Items" }),
      "Only the table it created is claimed, not the one that existed."
    );
    Assert.That(CountTables("Items"), Is.EqualTo(1));
    Assert.That(adapter.Namespace, Is.Null, "SQLite has no namespace Flowthru can own.");
    await Run(
      adapter.Save(
        [
          new TestEntity
          {
            Id = 1,
            Name = "a",
            Value = 1,
          },
        ]
      )
    );
    Assert.That((await Run(adapter.Load())).Count(), Is.EqualTo(1));
  }

  [Test]
  public async Task Provision_LeavesAnExistingTableAndItsRowsAlone()
  {
    var adapter = Adapter();
    await Run(adapter.Provision());
    await Run(
      adapter.Save(
        [
          new TestEntity
          {
            Id = 1,
            Name = "a",
            Value = 1,
          },
        ]
      )
    );

    await Run(adapter.Provision());

    Assert.That((await Run(adapter.Load())).Select(e => e.Id), Is.EqualTo(new[] { 1 }));
  }

  [Test]
  public async Task Provision_ReportsTheTableItCreated_IdentifiedByItsDefinition()
  {
    var adapter = Adapter();

    var created = (await Run(adapter.Provision())).CreatedTables.Single();

    Assert.That(created.Table, Is.EqualTo(adapter.Table));
    Assert.That(created.Table.Display, Does.StartWith("table \"Items\" in SQLite database"));
    Assert.That(created.ObjectId, Does.StartWith("sha256:"));
    Assert.That(await Run(adapter.IdentifyTable(created.Table)), Is.EqualTo(created.ObjectId));
  }

  [Test]
  public async Task DropTable_RefusesATableCreatedAgainWithAnotherDefinition()
  {
    var adapter = Adapter();
    var created = (await Run(adapter.Provision())).CreatedTables.Single();
    using (var connection = new SqliteConnection($"Data Source={_dbPath}"))
    {
      connection.Open();
      using var command = connection.CreateCommand();
      command.CommandText =
        "DROP TABLE \"Items\"; CREATE TABLE \"Items\" (\"Id\" INTEGER PRIMARY KEY, \"Other\" TEXT)";
      command.ExecuteNonQuery();
    }

    var result = await adapter.DropTable(created.Table, created.ObjectId).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(result.ToString(), Does.Contain("nothing was dropped"));
    Assert.That(CountTables("Items"), Is.EqualTo(1));
  }

  [Test]
  public async Task ATableOfAnotherDatabase_IsNeitherLookedUpNorDropped()
  {
    var adapter = Adapter();
    var created = (await Run(adapter.Provision())).CreatedTables.Single();
    var elsewhere = created.Table with
    {
      Key = created.Table.Key.Replace(_dbPath, "/elsewhere.db"),
    };

    Assert.That(
      await adapter.IdentifyTable(elsewhere).Run(),
      Is.InstanceOf<EffResult<string?>.Failure>()
    );
    Assert.That(
      await adapter.DropTable(elsewhere, created.ObjectId).Run(),
      Is.InstanceOf<EffResult<FlowUnit>.Failure>()
    );
    Assert.That(CountTables("Items"), Is.EqualTo(1));
  }

  [Test]
  public async Task AnAdapterWithNoNamespace_RefusesToDropOne()
  {
    var adapter = Adapter();

    Assert.That(await Run(adapter.IdentifyNamespace()), Is.Null);
    Assert.That(
      await adapter.DropNamespace("1").Run(),
      Is.InstanceOf<EffResult<FlowUnit>.Failure>()
    );
  }

  [Test]
  public async Task AnInMemoryStore_HasNothingToProvision()
  {
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseInMemoryDatabase($"prov-{Guid.NewGuid():N}")
      .Options;
    var adapter = new EFCoreStorageAdapter<TestEntity>(() => new TestDbContext(options));

    Assert.That(await Run(adapter.Provision()), Is.EqualTo(ProvisionResult.NothingCreated));
    Assert.That(adapter.Namespace, Is.Null);
    Assert.That(adapter.Table, Is.Null, "an InMemory store has no table to own");
  }

  [Test]
  public async Task TheWriteTargetProbe_PassesForATableARunWouldCreate()
  {
    // A dry run doesn't provision: the probe sees the table missing, and a
    // run would create it before writing.
    var probe = await Run(Adapter().ProbeWriteTarget());

    Assert.That(probe.IsValid, Is.True, probe.ToString());
    Assert.That(CountTables("Items"), Is.Zero, "The probe creates nothing.");
  }

  [Test]
  public async Task TheWriteTargetProbe_OfAReadOnlyView_StillFailsOnAMissingTable()
  {
    var view = new EFCoreStorageAdapter<TestEntity>(
      () => new TestDbContext(_options),
      queryCustomizer: q => q.Where(e => e.Id > 0)
    );

    Assert.That((await Run(view.ProbeWriteTarget())).IsValid, Is.False);
  }
}

/// <summary>
/// <c>flowthru clean</c> on SQLite: a run records each table it created in
/// the file, Flowthru's own state table included, and clean drops exactly
/// those from it, the state table last. A table no run created stays.
/// </summary>
[TestFixture]
[NonParallelizable]
public class EFCoreSqliteCleanTests
{
  public sealed class ShopCatalog(string dir) : CatalogAbstract("Shop")
  {
    public IItem<IEnumerable<TestEntity>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Incoming")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "incoming.json")))
      );

    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items").Bind(b => b.Using<StateDbContext>().EFCoreTable())
      );
  }

  private SqliteFile _file = null!;
  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _file = new SqliteFile();
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-sqlite-clean-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(
      Path.Combine(_dir, "incoming.json"),
      """[{"Id":1,"Name":"a","Value":1.0},{"Id":2,"Name":"b","Value":2.0}]"""
    );
  }

  [TearDown]
  public void TearDown()
  {
    _file.Dispose();
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    services.AddSingleton(_file.Factory<StateDbContext>(o => new StateDbContext(o)));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ShopCatalog(_dir));
      b.RegisterFlow<ShopCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
              p.AddStep(
                "load",
                (IEnumerable<TestEntity> r) => r,
                c.Incoming,
                c.Items,
                codeVersion: null
              )
          )
      );
      b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")));
      b.UseRecordedMetadataStorage(m =>
        m.Json().Using<StateDbContext>().EFCoreDocument("metadata")
      );
    });
    return services.BuildServiceProvider();
  }

  private async Task RunAsync()
  {
    await using var sp = Host();
    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("main");
    Assert.That(result.IsSuccess, Is.True, () => result.ToString());
  }

  private async Task<CleanPlan> CleanAsync(bool apply)
  {
    await using var sp = Host();
    var cleaner = sp.GetRequiredService<NamespaceCleaner>();
    return apply ? await cleaner.ApplyAsync() : await cleaner.PlanAsync();
  }

  private long Tables(string name) =>
    _file.Count($"SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '{name}'");

  [Test]
  public async Task Clean_DropsTheTablesARunCreated_FromTheFile_TheStateTableLast()
  {
    await RunAsync();
    _file.Count("CREATE TABLE audit (id INTEGER); SELECT 0");

    var plan = await CleanAsync(apply: false);
    Assert.That(
      plan.Tables.Select(t => (t.Table.Name, t.Action)),
      Is.EqualTo(new[] { ("Items", CleanAction.Drop), ("flowthru_state", CleanAction.Drop) }),
      "The state table, which holds the records, goes last."
    );
    Assert.That(plan.Namespaces, Is.Empty, "SQLite has no namespace Flowthru can own.");
    Assert.That(Tables("Items"), Is.EqualTo(1), "A plan drops nothing.");

    var applied = await CleanAsync(apply: true);

    Assert.That(applied.Tables.All(t => t.Done && t.Failure is null), Is.True);
    Assert.That(Tables("Items"), Is.Zero);
    Assert.That(Tables("flowthru_state"), Is.Zero);
    Assert.That(Tables("audit"), Is.EqualTo(1), "A table no run created stays.");
  }

  [Test]
  public async Task ATableThatExistedBeforeTheRun_IsNeverDropped()
  {
    _file.Count(
      "CREATE TABLE \"Items\" (\"Id\" INTEGER NOT NULL PRIMARY KEY, \"Name\" TEXT NOT NULL, "
        + "\"Value\" REAL NOT NULL); SELECT 0"
    );
    await RunAsync();

    var applied = await CleanAsync(apply: true);

    Assert.That(applied.Tables.Select(t => t.Table.Name), Is.EqualTo(new[] { "flowthru_state" }));
    Assert.That(Tables("Items"), Is.EqualTo(1));
  }

  [Test]
  public async Task Clean_IsSafeToRepeat_AndTheNextRunProvisionsAgain()
  {
    await RunAsync();
    await CleanAsync(apply: true);

    var again = await CleanAsync(apply: true);
    Assert.That(
      again.Tables.Select(t => t.Table.Name),
      Is.EqualTo(new[] { "flowthru_state" }),
      "Taking the state lock creates the state table again, and clean drops it again."
    );
    Assert.That(Tables("flowthru_state"), Is.Zero);
    await RunAsync();

    Assert.That(Tables("Items"), Is.EqualTo(1));
    Assert.That((await CleanAsync(apply: false)).Tables, Has.Count.EqualTo(2));
  }
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against each EF Core adapter
/// on SQLite, a provider with no namespace Flowthru can own: the table, query
/// and entity adapters, and the table adapter with a fingerprint column.
/// </summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[LawsSubject(typeof(EFCoreQueryStorageAdapter<>))]
[LawsSubject(typeof(EFCoreSingleStorageAdapter<>))]
[LawsSubject(typeof(EFCoreFingerprintingStorageAdapter<>))]
[LawsSubject(typeof(EFCoreProvisioning))]
[TestFixtureSource(nameof(Adapters))]
public class EFCoreSqliteProvisioningLaws(string adapter) : ISupportsProvisioningLaws
{
  private static readonly Dictionary<
    string,
    Func<Func<TestDbContext>, ISupportsProvisioning>
  > Factories =
    new()
    {
      ["EFCoreStorageAdapter"] = open => new EFCoreStorageAdapter<TestEntity>(open),
      ["EFCoreQueryStorageAdapter"] = open => new EFCoreQueryStorageAdapter<TestEntity>(open),
      ["EFCoreSingleStorageAdapter"] = open => new EFCoreSingleStorageAdapter<TestSingletonEntity>(
        open
      ),
      ["EFCoreFingerprintingStorageAdapter"] = open =>
        new EFCoreStorageAdapter<TimestampedEntity>(open).WithFingerprintColumn(e => e.UpdatedAt),
    };

  public static IEnumerable<string> Adapters => Factories.Keys;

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
    return Task.FromResult(Factories[adapter](() => new TestDbContext(options)));
  }
}
