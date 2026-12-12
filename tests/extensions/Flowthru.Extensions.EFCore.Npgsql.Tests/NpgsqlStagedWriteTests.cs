using System.Text.Json;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Prelude;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.Runtime;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// A PostgreSQL server for the staged-write tests, gated like
/// <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
internal sealed class StagingServer : IAsyncDisposable
{
  private readonly PostgreSqlContainer? _container;
  private readonly string _adminConnectionString;

  private StagingServer(PostgreSqlContainer? container, string adminConnectionString)
  {
    _container = container;
    _adminConnectionString = adminConnectionString;
  }

  public static async Task<StagingServer> StartAsync()
  {
    var external = Environment.GetEnvironmentVariable(
      NpgsqlRawCopyTransferTests.ExternalServerVariable
    );
    if (!string.IsNullOrWhiteSpace(external))
      return new StagingServer(null, external);

    Assume.That(
      TestCapabilities.Docker.IsAvailable(),
      $"[{TestCapabilities.Docker.Name}] {TestCapabilities.Docker.MissingMessage} "
        + $"(or point {NpgsqlRawCopyTransferTests.ExternalServerVariable} at an existing PostgreSQL server)"
    );
    var container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    await container.StartAsync();
    return new StagingServer(container, container.GetConnectionString());
  }

  /// <summary>A fresh, empty database; returns its connection string.</summary>
  public async Task<string> CreateEmptyDatabaseAsync()
  {
    var dbName = $"staged_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(_adminConnectionString))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    return new NpgsqlConnectionStringBuilder(_adminConnectionString)
    {
      Database = dbName,
    }.ConnectionString;
  }

  /// <summary>A fresh database with the transfer schema, and a factory over it.</summary>
  public async Task<IDbContextFactory<TransferDbContext>> CreateDatabaseAsync()
  {
    var connectionString = await CreateEmptyDatabaseAsync();
    var factory = new Factory<TransferDbContext>(
      new DbContextOptionsBuilder<TransferDbContext>().UseNpgsql(connectionString).Options,
      options => new TransferDbContext(options)
    );
    await using (var context = factory.CreateDbContext())
      await context.Database.EnsureCreatedAsync();
    return factory;
  }

  public async ValueTask DisposeAsync()
  {
    if (_container is not null)
      await _container.DisposeAsync();
  }
}

/// <summary>
/// Staged writes on PostgreSQL: an EF Core binding stages a write as a
/// transaction, so a failed <c>AfterWrite</c> check on a merging save rolls
/// it back, and the check reads the merged rows inside the transaction.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlStagedWriteTests
{
  private StagingServer _server = null!;
  private IDbContextFactory<TransferDbContext> _factory = null!;
  private string _inputPath = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task SetUp()
  {
    _factory = await _server.CreateDatabaseAsync();
    _inputPath = Path.Combine(Path.GetTempPath(), $"flowthru-pg-staged-{Guid.NewGuid():N}.json");
  }

  [TearDown]
  public void TearDown()
  {
    if (File.Exists(_inputPath))
      File.Delete(_inputPath);
  }

  private static readonly TransferRecord[] Seeded =
  [
    new()
    {
      Id = 1,
      Name = "one",
      Amount = 1,
      Active = true,
    },
    new()
    {
      Id = 2,
      Name = "two",
      Amount = 2,
      Active = true,
    },
  ];

  private static async Task Upsert(
    TransferDbContext db,
    IEnumerable<TransferRecord> rows,
    CancellationToken ct
  )
  {
    foreach (var row in rows)
    {
      if (await db.Records.AnyAsync(r => r.Id == row.Id, ct))
        db.Records.Update(row);
      else
        db.Records.Add(row);
    }
    await db.SaveChangesAsync(ct);
  }

  public sealed class MergingCatalog : CatalogAbstract
  {
    public static string InputPath { get; set; } = "";

    public IItem<IEnumerable<TransferRecord>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Incoming").Bind(b => b.Json().AtPath(InputPath))
      );

    // Checked after the merge: the step's rows alone always pass.
    public IItem<IEnumerable<TransferRecord>> Records =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Check(
            condition: r => r.RowCount().MustBeLessOrEqualTo(2),
            label: "the table should hold at most two rows",
            at: CheckAt.AfterWrite
          )
          .Bind(b => b.Using<TransferDbContext>().NpgsqlTable().WithSave(Upsert, WriteMode.Merge))
      );
  }

  private async Task<FlowResult> RunMergeAsync(params TransferRecord[] incoming)
  {
    await File.WriteAllTextAsync(_inputPath, JsonSerializer.Serialize(incoming));
    MergingCatalog.InputPath = _inputPath;
    var services = new ServiceCollection();
    services.AddSingleton(_factory);
    services.AddFlowthru(b => b.RegisterCatalog<MergingCatalog>());
    await using var sp = services.BuildServiceProvider();
    var catalog = sp.GetRequiredService<MergingCatalog>();
    var flow = FlowBuilder.CreateFlow(
      "merge",
      b =>
        b.AddStep<IEnumerable<TransferRecord>, IEnumerable<TransferRecord>>(
          "merge",
          rows => rows,
          catalog.Incoming,
          catalog.Records
        )
    );
    return await flow.RunAsync();
  }

  private async Task SeedAsync()
  {
    await using var db = _factory.CreateDbContext();
    db.Records.AddRange(Seeded);
    await db.SaveChangesAsync();
  }

  private async Task<List<TransferRecord>> StoredAsync()
  {
    await using var db = _factory.CreateDbContext();
    return await db.Records.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
  }

  [Test]
  public async Task AFailedAfterWriteCheck_OnAMergingSave_RollsTheWriteBack()
  {
    await SeedAsync();

    var result = await RunMergeAsync(
      new TransferRecord
      {
        Id = 3,
        Name = "three",
        Amount = 3,
        Active = false,
      }
    );

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    Assert.That(await StoredAsync(), Is.EqualTo(Seeded));
  }

  [Test]
  public async Task APassingAfterWriteCheck_OnAMergingSave_CommitsTheWrite()
  {
    await SeedAsync();
    var changed = new TransferRecord
    {
      Id = 2,
      Name = "two, changed",
      Amount = 22,
      Active = false,
    };

    var result = await RunMergeAsync(changed);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await StoredAsync(), Is.EqualTo(new[] { Seeded[0], changed }));
  }
}

/// <summary>Shared fixture setup for the PostgreSQL staged-write laws.</summary>
public abstract class PostgresStagedWriteLaws
  : ISupportsStagedWriteLaws<IEnumerable<TransferRecord>>
{
  private StagingServer _server = null!;

  protected IDbContextFactory<TransferDbContext> Factory { get; private set; } = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase() => Factory = await _server.CreateDatabaseAsync();

  protected override IEnumerable<TransferRecord> Stored { get; } =
    [
      new()
      {
        Id = 1,
        Name = "stored",
        Amount = 1.5,
        Active = true,
      },
    ];

  protected override IEnumerable<TransferRecord> Staged { get; } =
    [
      new()
      {
        Id = 2,
        Name = "staged",
        Amount = 2.25,
        Active = false,
      },
      new()
      {
        Id = 3,
        Name = "also staged",
        Amount = -4,
        Active = true,
      },
    ];
}

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="NpgsqlCopyStorageAdapter{T}"/>.</summary>
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlCopyStagedWriteLaws : PostgresStagedWriteLaws
{
  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateAdapter() =>
    new NpgsqlCopyStorageAdapter<TransferRecord>(() => Factory.CreateDbContext());
}

/// <summary>Runs <see cref="ISupportsStagedWriteLaws{T}"/> against <see cref="EFCoreStorageAdapter{T}"/> on PostgreSQL.</summary>
[LawsSubject(typeof(EFCoreStorageAdapter<>))]
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlEFCoreTableStagedWriteLaws : PostgresStagedWriteLaws
{
  protected override IStorageAdapter<IEnumerable<TransferRecord>> CreateAdapter() =>
    new EFCoreStorageAdapter<TransferRecord>(() => Factory.CreateDbContext());
}
