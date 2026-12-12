using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Internal;
using Flowthru.Extensions.EFCore.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Tests;

/// <summary>
/// The four bulk saves on PostgreSQL: binary <c>COPY</c>, <c>TRUNCATE</c>
/// and the <c>MERGE</c> from a temporary table, each in one transaction, a
/// staged one's included. Runs only when <c>FLOWTHRU_PG_TEST_CONNSTRING</c>
/// points at a server; each test gets a database of its own.
/// </summary>
/// <remarks>
/// The server-version tests assert what the server's major version implies,
/// so run them against PostgreSQL 17 and against 16 (or older) to cover both
/// sides of the check.
/// </remarks>
[TestFixture]
[Category("RequiresDocker")]
public class BulkSavePostgresTests
{
  private const string ServerVariable = "FLOWTHRU_PG_TEST_CONNSTRING";

  private string _admin = null!;
  private string _dbName = null!;
  private IDbContextFactory<TestDbContext> _factory = null!;
  private ServiceProvider _services = null!;

  [SetUp]
  public async Task SetUp()
  {
    var admin = Environment.GetEnvironmentVariable(ServerVariable);
    Assume.That(admin, Is.Not.Null.And.Not.Empty, $"Set {ServerVariable} to run.");
    _admin = admin!;
    _dbName = $"bulk_{Guid.NewGuid():N}";
    await using (var connection = new NpgsqlConnection(_admin))
    {
      await connection.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{_dbName}\"", connection);
      await create.ExecuteNonQueryAsync();
    }
    var options = new DbContextOptionsBuilder<TestDbContext>()
      .UseNpgsql(new NpgsqlConnectionStringBuilder(_admin) { Database = _dbName }.ConnectionString)
      .Options;
    _factory = new PgFactory(options);
    _services = new ServiceCollection().AddSingleton(_factory).BuildServiceProvider();
    await using var ctx = _factory.CreateDbContext();
    await ctx.Database.EnsureCreatedAsync();
    ctx.Items.AddRange(BulkSaveTests.Row(1, "one"), BulkSaveTests.Row(2, "two"));
    await ctx.SaveChangesAsync();
  }

  [TearDown]
  public async Task TearDown()
  {
    if (_services is null)
      return;
    await _services.DisposeAsync();
    NpgsqlConnection.ClearAllPools();
    await using var connection = new NpgsqlConnection(_admin);
    await connection.OpenAsync();
    await using var drop = new NpgsqlCommand(
      $"DROP DATABASE IF EXISTS \"{_dbName}\" WITH (FORCE)",
      connection
    );
    await drop.ExecuteNonQueryAsync();
  }

  private static async Task<T> Ok<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success success => success.Value,
      EffResult<T>.Failure failed => throw new AssertionException(
        $"Expected success, got {failed.Error}."
      ),
    };

  private async Task<int> ServerMajor()
  {
    await using var ctx = _factory.CreateDbContext();
    await ctx.Database.OpenConnectionAsync();
    return EFCoreBulk.MajorVersion(ctx.Database.GetDbConnection().ServerVersion)!.Value;
  }

  private IStorageAdapter<IEnumerable<TestEntity>> Table(BulkSave save) =>
    Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b =>
        b.Using<TestDbContext>()
          .EFCoreTable()
          .WithBulkSave(save, new BulkSaveOptions { KeepIdentity = true })
      )
      .Binding!.CreateAdapter(new BindingContext(services: _services).ForItem("Items"));

  private async Task<IReadOnlyList<string>> Stored()
  {
    await using var ctx = _factory.CreateDbContext();
    return BulkSaveTests.Names(await ctx.Items.AsNoTracking().ToListAsync()).ToList();
  }

  private static readonly TestEntity[] Incoming =
  [
    BulkSaveTests.Row(2, "two, changed"),
    BulkSaveTests.Row(3, "three"),
  ];

  private static IEnumerable<TestCaseData> SavesAndResults()
  {
    yield return new TestCaseData(
      BulkSave.TruncateAndInsert,
      new[] { "2:two, changed", "3:three" }
    ).SetArgDisplayNames("TruncateAndInsert");
    yield return new TestCaseData(
      BulkSave.InsertOrUpdate,
      new[] { "1:one", "2:two, changed", "3:three" }
    ).SetArgDisplayNames("InsertOrUpdate");
    yield return new TestCaseData(
      BulkSave.InsertOrUpdateOrDelete,
      new[] { "2:two, changed", "3:three" }
    ).SetArgDisplayNames("InsertOrUpdateOrDelete");
  }

  [Test]
  public async Task Insert_AppendsWithBinaryCopy()
  {
    await Ok(
      Table(BulkSave.Insert).Save([BulkSaveTests.Row(3, "three"), BulkSaveTests.Row(4, "four")])
    );

    Assert.That(await Stored(), Is.EqualTo(new[] { "1:one", "2:two", "3:three", "4:four" }));
  }

  [Test]
  public async Task Insert_WithoutKeepIdentity_TheServerNumbersTheRows()
  {
    // The seeded rows carry explicit ids, which PostgreSQL's identity
    // sequence never saw: start from an empty table.
    await using (var seeded = _factory.CreateDbContext())
      await seeded.Items.ExecuteDeleteAsync();
    var adapter = Item.Of<IEnumerable<TestEntity>>("Items")
      .Bind(b => b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.Insert))
      .Binding!.CreateAdapter(new BindingContext(services: _services).ForItem("Items"));

    await Ok(adapter.Save([BulkSaveTests.Row(0, "a"), BulkSaveTests.Row(0, "b")]));

    await using var ctx = _factory.CreateDbContext();
    var ids = await ctx.Items.Select(e => e.Id).ToListAsync();
    Assert.That(ids, Is.Unique.And.Count.EqualTo(2).And.All.GreaterThan(0));
  }

  [TestCaseSource(nameof(SavesAndResults))]
  public async Task ABulkSave_WritesWhatItsStrategySays(BulkSave save, string[] expected)
  {
    var needs = save switch
    {
      BulkSave.InsertOrUpdate => 15,
      BulkSave.InsertOrUpdateOrDelete => 17,
      _ => 0,
    };
    Assume.That(await ServerMajor(), Is.GreaterThanOrEqualTo(needs), $"Needs PostgreSQL {needs}.");

    await Ok(Table(save).Save(Incoming));

    Assert.That(await Stored(), Is.EqualTo(expected));
  }

  [TestCase(BulkSave.InsertOrUpdate)]
  [TestCase(BulkSave.TruncateAndInsert)]
  public async Task ABulkSave_Stages_AndDiscardRollsItBack(BulkSave save)
  {
    var adapter = (ISupportsStagedWrite<IEnumerable<TestEntity>>)Table(save);

    var staged = await Ok(adapter.Stage(Incoming));
    var read = BulkSaveTests.Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Discard());

    Assert.That(read, Does.Contain("2:two, changed").And.Contain("3:three"));
    Assert.That(await Stored(), Is.EqualTo(new[] { "1:one", "2:two" }));
  }

  [TestCase(BulkSave.InsertOrUpdate)]
  [TestCase(BulkSave.TruncateAndInsert)]
  public async Task ABulkSave_Published_IsCommitted(BulkSave save)
  {
    var adapter = (ISupportsStagedWrite<IEnumerable<TestEntity>>)Table(save);

    var staged = await Ok(adapter.Stage(Incoming));
    var read = BulkSaveTests.Names(await Ok(staged.Load())).ToList();
    await Ok(staged.Publish());

    Assert.That(await Stored(), Is.EqualTo(read));
  }

  [Test]
  public async Task TheBulkSink_StreamsIntoPostgres()
  {
    var sink = BulkSink.Insert<TestEntity, TestDbContext>(
      _factory,
      new BulkSaveOptions { BatchSize = 2, KeepIdentity = true }
    );

    var rows = Enumerable.Range(10, 5).Select(i => BulkSaveTests.Row(i, $"row-{i}"));
    await Ok(FlowSource.FromEnumerable(rows).Compile().Into(sink));

    Assert.That(await Stored(), Has.Count.EqualTo(7));
  }

  [TestCase(BulkSave.TruncateAndInsert, 0)]
  [TestCase(BulkSave.InsertOrUpdate, 15)]
  [TestCase(BulkSave.InsertOrUpdateOrDelete, 17)]
  public async Task OwnedTypes_AreWrittenByEveryStrategy(BulkSave save, int needs)
  {
    Assume.That(await ServerMajor(), Is.GreaterThanOrEqualTo(needs), $"Needs PostgreSQL {needs}.");
    var options = new DbContextOptionsBuilder<OwnedDbContext>()
      .UseNpgsql(new NpgsqlConnectionStringBuilder(_admin) { Database = _dbName }.ConnectionString)
      .Options;
    IDbContextFactory<OwnedDbContext> factory = new OwnedDbContextFactory(options);
    await using (var ctx = factory.CreateDbContext())
    {
      // EnsureCreated does nothing on a database that has tables already.
      await ctx.Database.ExecuteSqlRawAsync(ctx.Database.GenerateCreateScript());
      ctx.Samples.AddRange(BulkSaveTests.Sampled(1, "one", 1), BulkSaveTests.Sampled(2, "two", 2));
      await ctx.SaveChangesAsync();
    }
    await using var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
    var adapter = Item.Of<IEnumerable<Sample>>("Samples")
      .Bind(b => b.Using<OwnedDbContext>().EFCoreTable().WithBulkSave(save))
      .Binding!.CreateAdapter(new BindingContext(services: services).ForItem("Samples"));
    Sample[] incoming =
    [
      BulkSaveTests.Sampled(2, "two, changed", 22, note: "changed"),
      BulkSaveTests.Sampled(3, "three", 3),
    ];

    await Ok(adapter.Save(incoming));

    await using var check = factory.CreateDbContext();
    var stored = await check.Samples.AsNoTracking().OrderBy(s => s.Id).ToListAsync();
    Assert.That(
      stored,
      Is.EqualTo(
        save == BulkSave.InsertOrUpdate
          ? [BulkSaveTests.Sampled(1, "one", 1), .. incoming]
          : incoming
      )
    );
  }

  // ── The server's version, checked before the run ──────────────────────

  [TestCase(BulkSave.InsertOrUpdate, 15)]
  [TestCase(BulkSave.InsertOrUpdateOrDelete, 17)]
  public async Task TheServerRefusal_MatchesTheServersVersion(BulkSave save, int needs)
  {
    var major = await ServerMajor();
    await using var ctx = _factory.CreateDbContext();

    var refusal = await EFCoreBulk.ServerRefusal(ctx, save, default);

    if (major >= needs)
      Assert.That(refusal, Is.Null);
    else
    {
      Assert.That(refusal, Is.Not.Null);
      Assert.That(refusal!.DiagnosticCode, Is.EqualTo("FTEF3002"));
      Assert.That(refusal.Message, Does.Contain($"PostgreSQL {needs} or later"));
    }
  }

  public sealed class SyncCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestEntity>> Items =>
      Declare(
        Item.Of<IEnumerable<TestEntity>>("Items")
          .Bind(b =>
            b.Using<TestDbContext>().EFCoreTable().WithBulkSave(BulkSave.InsertOrUpdateOrDelete)
          )
      );

    public IItem<IEnumerable<TestEntity>> Source =>
      Declare(Item.Of<IEnumerable<TestEntity>>("Source").Bind(b => b.Memory()));
  }

  [Test]
  public async Task PreFlight_ChecksTheServerRunsTheBulkSavesMerge()
  {
    var major = await ServerMajor();
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b => b.RegisterCatalog<SyncCatalog>());
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<SyncCatalog>();
    var flow = FlowBuilder.CreateFlow(
      "sync",
      f =>
        f.AddStep<IEnumerable<TestEntity>, IEnumerable<TestEntity>>(
          "sync",
          rows => rows,
          catalog.Source,
          catalog.Items
        )
    );

    var result = await PreFlightPipeline
      .RunWithReport(flow, inspectionLevel: InspectionLevel.Shallow, services: sp)
      .Run();
    var report = ((EffResult<PreFlightReport>.Success)result).Value;

    var failed = report.Outcome is Validated<PreFlightError, FlowUnit>.Invalid invalid
      ? invalid
        .Errors.OfType<PreFlightError.CheckFailed>()
        .Where(e => e.CheckLabel == EFCoreBulk.ServerShouldRunMergeDelete)
        .ToList()
      : [];
    if (major >= 17)
      Assert.That(failed, Is.Empty);
    else
      Assert.That(failed.Single().Detail, Does.Contain("FTEF3002"));
  }

  private sealed class PgFactory(DbContextOptions<TestDbContext> options)
    : IDbContextFactory<TestDbContext>
  {
    public TestDbContext CreateDbContext() => new(options);
  }
}
