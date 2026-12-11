using System.Text.Json;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// Provisioning on PostgreSQL: a run creates the schema and tables an EF
/// Core item writes when they are missing, and only adds. A schema it
/// created is identified by its <c>pg_namespace</c> OID, which
/// <c>flowthru clean</c> checks again before it drops the schema.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlProvisioningTests
{
  private StagingServer _server = null!;
  private string _connectionString = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task SetUp() => _connectionString = await _server.CreateEmptyDatabaseAsync();

  private WarehouseDbContext Warehouse() =>
    new(new DbContextOptionsBuilder<WarehouseDbContext>().UseNpgsql(_connectionString).Options);

  private EFCoreStorageAdapter<TRow> Adapter<TRow>(
    Func<IQueryable<TRow>, IQueryable<TRow>>? query = null
  )
    where TRow : class => new(() => Warehouse(), queryCustomizer: query);

  private async Task<T?> ScalarAsync<T>(string sql)
  {
    await using var connection = new NpgsqlConnection(_connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection);
    var value = await command.ExecuteScalarAsync();
    return value is null or DBNull
      ? default
      : (T)Convert.ChangeType(value, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T));
  }

  private async Task ExecuteAsync(string sql)
  {
    await using var connection = new NpgsqlConnection(_connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection);
    await command.ExecuteNonQueryAsync();
  }

  private Task<long?> SchemaOidAsync(string schema) =>
    ScalarAsync<long?>($"SELECT oid::bigint FROM pg_namespace WHERE nspname = '{schema}'");

  private async Task<bool> TableExistsAsync(string schema, string table) =>
    await ScalarAsync<long>(
      "SELECT count(*) FROM information_schema.tables "
        + $"WHERE table_schema = '{schema}' AND table_name = '{table}'"
    ) == 1;

  private static async Task<T> Run<T>(FlowIO<T> io)
  {
    var result = await io.Run();
    return result switch
    {
      EffResult<T>.Success ok => ok.Value,
      EffResult<T>.Failure err => throw new AssertionException(err.Error.ToString()),
      _ => throw new InvalidOperationException(),
    };
  }

  // ── The adapter ────────────────────────────────────────────────────────

  [Test]
  public async Task Provision_CreatesTheSchemaAndTables_AndReportsTheSchemasOid()
  {
    var adapter = Adapter<Shipment>();

    var result = await Run(adapter.Provision());

    var oid = await SchemaOidAsync("warehouse");
    Assert.That(oid, Is.Not.Null);
    Assert.That(result.CreatedNamespaceObjectId, Is.EqualTo(oid.ToString()));
    Assert.That(await TableExistsAsync("warehouse", "shipments"), Is.True);
    Assert.That(
      await TableExistsAsync("warehouse", "carriers"),
      Is.True,
      "The table its foreign key references is created too."
    );
    Assert.That(adapter.Namespace!.Key, Does.EndWith("|warehouse"));
    Assert.That(adapter.Namespace.Display, Does.StartWith("schema \"warehouse\" on "));
  }

  [Test]
  public async Task TheNamespaceKey_CarriesNoCredentials()
  {
    var password = new NpgsqlConnectionStringBuilder(_connectionString).Password;
    var key = Adapter<Shipment>().Namespace!.Key;

    Assert.That(key, Does.Contain(new NpgsqlConnectionStringBuilder(_connectionString).Database));
    Assert.That(key, Does.Not.Contain("password").IgnoreCase);
    // Compare the key's parts, not substrings: a short password like "pg"
    // is a substring of "postgres".
    if (!string.IsNullOrEmpty(password))
      Assert.That(key.Split('|', ':', '/', ';', '=', ','), Has.None.EqualTo(password));
  }

  [Test]
  public async Task Provision_IsAddOnly_SoARepeatCreatesNothingAndKeepsTheRows()
  {
    var adapter = Adapter<Carrier>();
    await Run(adapter.Provision());
    await ExecuteAsync("INSERT INTO warehouse.carriers (\"Id\", \"Name\") VALUES (1, 'Acme')");

    var again = await Run(adapter.Provision());

    Assert.That(again, Is.EqualTo(ProvisionResult.NothingCreated));
    Assert.That(await ScalarAsync<long>("SELECT count(*) FROM warehouse.carriers"), Is.EqualTo(1));
  }

  [Test]
  public async Task Provision_InAnExistingSchema_CreatesTheTable_ButClaimsNothing()
  {
    await ExecuteAsync("CREATE SCHEMA warehouse");

    var result = await Run(Adapter<Carrier>().Provision());

    Assert.That(result, Is.EqualTo(ProvisionResult.NothingCreated));
    Assert.That(await TableExistsAsync("warehouse", "carriers"), Is.True);
  }

  [Test]
  public async Task ATableInPublic_HasNoNamespace_ButIsStillCreated()
  {
    var adapter = Adapter<TransferRecord>();

    var result = await Run(adapter.Provision());

    Assert.That(adapter.Namespace, Is.Null, "public is never Flowthru's.");
    Assert.That(result, Is.EqualTo(ProvisionResult.NothingCreated));
    Assert.That(await TableExistsAsync("public", "transfer_records"), Is.True);
  }

  [Test]
  public async Task AFilteredView_ProvisionsNothing()
  {
    var result = await Run(Adapter<Carrier>(q => q.Where(c => c.Id > 0)).Provision());

    Assert.That(result, Is.EqualTo(ProvisionResult.NothingCreated));
    Assert.That(await SchemaOidAsync("warehouse"), Is.Null);
  }

  [Test]
  public async Task DropNamespace_DropsTheSchema_WhileItsOidMatches()
  {
    var adapter = Adapter<Shipment>();
    var created = (await Run(adapter.Provision())).CreatedNamespaceObjectId!;

    Assert.That(await Run(adapter.IdentifyNamespace()), Is.EqualTo(created));
    await Run(adapter.DropNamespace(created));

    Assert.That(await SchemaOidAsync("warehouse"), Is.Null);
    Assert.That(await Run(adapter.IdentifyNamespace()), Is.Null);
  }

  [Test]
  public async Task DropNamespace_RefusesASchemaRecreatedUnderTheSameName()
  {
    var adapter = Adapter<Carrier>();
    var created = (await Run(adapter.Provision())).CreatedNamespaceObjectId!;
    await ExecuteAsync("DROP SCHEMA warehouse CASCADE; CREATE SCHEMA warehouse");

    var result = await adapter.DropNamespace(created).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(result.ToString(), Does.Contain("nothing was dropped"));
    Assert.That(await SchemaOidAsync("warehouse"), Is.Not.Null);
  }

  // ── A run, then clean ─────────────────────────────────────────────────

  public sealed class ShippingCatalog(string dir) : CatalogAbstract("Shipping")
  {
    public IItem<IEnumerable<TransferRecord>> Incoming =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Incoming")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "incoming.json")))
      );

    public IItem<IEnumerable<TransferRecord>> Records =>
      Declare(
        Item.Of<IEnumerable<TransferRecord>>("Records")
          .Staged(b => b.Using<StagingTransferDbContext>().NpgsqlTable())
          .Bind(b => b.Using<WarehouseDbContext>().NpgsqlTable())
      );
  }

  private sealed class HostedRun : IDisposable
  {
    public HostedRun(string connectionString)
    {
      Directory.CreateDirectory(Dir);
      File.WriteAllText(
        Path.Combine(Dir, "incoming.json"),
        JsonSerializer.Serialize(NpgsqlRawCopyTransferTests.MakeRows(1, 3))
      );
      ConnectionString = connectionString;
    }

    public string Dir { get; } =
      Path.Combine(Path.GetTempPath(), $"flowthru-pg-provision-{Guid.NewGuid():N}");

    public string ConnectionString { get; }

    public ServiceProvider Host()
    {
      var services = new ServiceCollection();
      services.AddDbContextFactory<WarehouseDbContext>(o => o.UseNpgsql(ConnectionString));
      services.AddDbContextFactory<StagingTransferDbContext>(o => o.UseNpgsql(ConnectionString));
      services.AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new ShippingCatalog(Dir));
        b.RegisterFlow<ShippingCatalog>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p =>
                p.AddStep(
                  "conform",
                  (IEnumerable<TransferRecord> r) => r,
                  c.Incoming,
                  c.Records,
                  codeVersion: null
                )
            )
        );
        b.UseCacheStorage(_ =>
          ItemFactory.Singleton.Json<CacheManifest>(
            "flowthru.cache",
            Path.Combine(Dir, "cache.json")
          )
        );
        b.UseRecordedMetadataStorage(_ =>
          ItemFactory.Singleton.Json<RecordedMetadata>(
            "flowthru.metadata",
            Path.Combine(Dir, "metadata.json")
          )
        );
      });
      return services.BuildServiceProvider();
    }

    public async Task<FlowResult> RunAsync(ExecutionOptions? options = null)
    {
      await using var sp = Host();
      return await sp.GetRequiredService<IFlowthruService>()
        .RunAsync((string?)null, options ?? ExecutionOptions.Default);
    }

    public async Task<CleanPlan> CleanAsync(bool apply)
    {
      await using var sp = Host();
      var cleaner = sp.GetRequiredService<NamespaceCleaner>();
      return apply ? await cleaner.ApplyAsync() : await cleaner.PlanAsync();
    }

    public void Dispose()
    {
      try
      {
        Directory.Delete(Dir, recursive: true);
      }
      catch (IOException) { }
    }
  }

  [Test]
  public async Task ARun_CreatesTheStagingSchema_AndCleanDropsOnlyIt()
  {
    using var run = new HostedRun(_connectionString);

    var result = await run.RunAsync();

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await SchemaOidAsync("staging"), Is.Not.Null);
    Assert.That(
      await ScalarAsync<long>("SELECT count(*) FROM public.transfer_records"),
      Is.EqualTo(3)
    );

    var plan = await run.CleanAsync(apply: false);
    var staging = plan.Namespaces.Single();
    Assert.That(staging.Action, Is.EqualTo(CleanAction.Drop));
    Assert.That(staging.Items, Is.EqualTo(new[] { "Records.Staging" }));
    Assert.That(await SchemaOidAsync("staging"), Is.Not.Null, "A plan drops nothing.");

    var applied = await run.CleanAsync(apply: true);

    Assert.That(applied.Namespaces.Single().Done, Is.True, applied.Namespaces.Single().Failure);
    Assert.That(await SchemaOidAsync("staging"), Is.Null);
    Assert.That(
      await ScalarAsync<long>("SELECT count(*) FROM public.transfer_records"),
      Is.EqualTo(3),
      "The published table is untouched."
    );
  }

  [Test]
  public async Task ARerun_DropsNothing_AndADryRunCreatesNothing()
  {
    using var run = new HostedRun(_connectionString);

    await run.RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });
    Assert.That(await SchemaOidAsync("staging"), Is.Null, "A dry run creates nothing.");

    await run.RunAsync();
    var oid = await SchemaOidAsync("staging");
    var rerun = await run.RunAsync();
    await run.RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(rerun.IsSuccess, Is.True, () => string.Join("; ", rerun.StepResults));
    Assert.That(await SchemaOidAsync("staging"), Is.EqualTo(oid), "Runs never drop anything.");
  }
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against an EF Core table in
/// a PostgreSQL schema, through the Npgsql binary-COPY adapter that
/// forwards to it. Each subject gets a fresh database.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlProvisioningLaws : ISupportsProvisioningLaws
{
  private StagingServer _server = null!;
  private readonly Dictionary<ISupportsProvisioning, string> _databases = [];

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  protected override async Task<ISupportsProvisioning> CreateUnprovisioned()
  {
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    var store = (ISupportsProvisioning)
      BoundNpgsqlItem.AdapterOf<Shipment, WarehouseDbContext>(
        "Shipments",
        () =>
          new WarehouseDbContext(
            new DbContextOptionsBuilder<WarehouseDbContext>().UseNpgsql(connectionString).Options
          )
      );
    _databases[store] = connectionString;
    return store;
  }

  protected override async Task<bool> RecreateNamespace(ISupportsProvisioning subject)
  {
    await using var connection = new NpgsqlConnection(_databases[subject]);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
      "DROP SCHEMA warehouse CASCADE; CREATE SCHEMA warehouse",
      connection
    );
    await command.ExecuteNonQueryAsync();
    return true;
  }
}
