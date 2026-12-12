using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// Provisioning on a provider with no namespaces Flowthru can own (SQLite):
/// a run still creates the missing table an item writes, adds only, and
/// claims nothing <c>flowthru clean</c> could drop.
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

    Assert.That(result, Is.EqualTo(ProvisionResult.NothingCreated));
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
