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
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// Provisioning on PostgreSQL: a run creates the schema and tables an EF
/// Core item writes when they are missing, and only adds. A schema it
/// created is identified by its <c>pg_namespace</c> OID and each table by
/// its <c>pg_class</c> OID, which <c>flowthru clean</c> checks again before
/// it drops them: the tables, then the schema only once it is empty.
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

  private Task<long?> TableOidAsync(string schema, string table) =>
    ScalarAsync<long?>($"SELECT to_regclass('{schema}.{table}')::oid::bigint");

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
    Assert.That(
      result.CreatedTables.Select(t => t.Table.Name),
      Is.EquivalentTo(new[] { "shipments", "carriers" })
    );
    Assert.That(
      result.CreatedTables.Single(t => t.Table.Name == "shipments").ObjectId,
      Is.EqualTo((await TableOidAsync("warehouse", "shipments")).ToString())
    );
    Assert.That(adapter.Table!.Display, Does.StartWith("table \"warehouse\".\"shipments\" on "));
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
  public async Task Provision_InAnExistingSchema_ClaimsTheTable_ButNotTheSchema()
  {
    await ExecuteAsync("CREATE SCHEMA warehouse");

    var result = await Run(Adapter<Carrier>().Provision());

    Assert.That(result.CreatedNamespaceObjectId, Is.Null);
    Assert.That(result.CreatedTables.Single().Table.Name, Is.EqualTo("carriers"));
    Assert.That(await TableExistsAsync("warehouse", "carriers"), Is.True);
  }

  [Test]
  public async Task ATableInPublic_HasNoNamespace_ButIsCreatedAndClaimed()
  {
    var adapter = Adapter<TransferRecord>();

    var result = await Run(adapter.Provision());

    Assert.That(adapter.Namespace, Is.Null, "public is never Flowthru's.");
    Assert.That(result.CreatedNamespaceObjectId, Is.Null);
    Assert.That(result.CreatedTables.Single().Table, Is.EqualTo(adapter.Table));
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
  public async Task DropNamespace_NeverDropsWhatTheSchemaHolds()
  {
    var adapter = Adapter<Carrier>();
    var created = (await Run(adapter.Provision())).CreatedNamespaceObjectId!;

    var result = await adapter.DropNamespace(created).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(result.ToString(), Does.Contain("still holds"));
    Assert.That(await TableExistsAsync("warehouse", "carriers"), Is.True);
  }

  [Test]
  public async Task DropNamespace_DropsTheSchema_OnceEmpty_WhileItsOidMatches()
  {
    var adapter = Adapter<Carrier>();
    var provisioned = await Run(adapter.Provision());
    var created = provisioned.CreatedNamespaceObjectId!;
    var table = provisioned.CreatedTables.Single();

    await Run(adapter.DropTable(table.Table, table.ObjectId));
    Assert.That(await Run(adapter.IdentifyNamespace()), Is.EqualTo(created));
    Assert.That(await Run(adapter.ListNamespace()), Is.Empty);
    await Run(adapter.DropNamespace(created));

    Assert.That(await SchemaOidAsync("warehouse"), Is.Null);
    Assert.That(await Run(adapter.IdentifyNamespace()), Is.Null);
  }

  [Test]
  public async Task DropTable_RefusesATableRecreatedUnderTheSameName()
  {
    var adapter = Adapter<Carrier>();
    var table = (await Run(adapter.Provision())).CreatedTables.Single();
    await ExecuteAsync(
      "DROP TABLE warehouse.carriers; CREATE TABLE warehouse.carriers (\"Id\" int, \"Name\" text)"
    );

    var result = await adapter.DropTable(table.Table, table.ObjectId).Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Failure>());
    Assert.That(result.ToString(), Does.Contain("nothing was dropped"));
    Assert.That(await TableExistsAsync("warehouse", "carriers"), Is.True);
  }

  [Test]
  public async Task DropTable_NeverDropsWhatDependsOnIt()
  {
    var adapter = Adapter<Shipment>();
    var created = (await Run(adapter.Provision())).CreatedTables;
    var carriers = created.Single(t => t.Table.Name == "carriers");
    var shipments = created.Single(t => t.Table.Name == "shipments");

    var refused = await adapter.DropTable(carriers.Table, carriers.ObjectId).Run();
    await Run(adapter.DropTable(shipments.Table, shipments.ObjectId));
    await Run(adapter.DropTable(carriers.Table, carriers.ObjectId));

    Assert.That(refused, Is.InstanceOf<EffResult<FlowUnit>.Failure>(), "shipments references it");
    Assert.That(await TableExistsAsync("warehouse", "carriers"), Is.False);
    Assert.That(await TableExistsAsync("warehouse", "shipments"), Is.False);
  }

  [Test]
  public async Task ListNamespace_ListsTablesAndEveryOtherObject_ButNotWhatATableOwns()
  {
    var adapter = Adapter<Carrier>();
    await Run(adapter.Provision());
    await ExecuteAsync(
      "CREATE VIEW warehouse.recent AS SELECT 1 AS x; "
        + "CREATE TABLE warehouse.audit (id serial PRIMARY KEY)"
    );

    var listed = await Run(adapter.ListNamespace());

    Assert.That(
      listed.Select(o => o.Display),
      Is.EquivalentTo(
        new[]
        {
          "table \"warehouse\".\"audit\"",
          "table \"warehouse\".\"carriers\"",
          "view \"warehouse\".\"recent\"",
        }
      ),
      "The serial's sequence goes with its table, so it isn't listed."
    );
    Assert.That(
      listed.Select(o => o.Key),
      Does.Contain(adapter.Table!.Key),
      "A table is keyed as the table itself is."
    );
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
        b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(Dir, "cache.json")));
        b.UseRecordedMetadataStorage(m => m.Json().AtPath(Path.Combine(Dir, "metadata.json")));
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

    public async Task<IReadOnlyList<Adoption>> AdoptAsync(params string[] items)
    {
      await using var sp = Host();
      return await sp.GetRequiredService<NamespaceCleaner>().AdoptAsync(items);
    }

    /// <summary>Migrate the recorded metadata; returns the version it was migrated from.</summary>
    public async Task<int?> MigrateAsync()
    {
      await using var sp = Host();
      var plan = await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);
      return plan.Documents.Single().FromVersion;
    }

    /// <summary>
    /// Rewrite the recorded metadata as a version 3 document holds it: the
    /// namespace records alone, with no table records.
    /// </summary>
    public void RewriteAsVersion3()
    {
      var path = Path.Combine(Dir, "metadata.json");
      var document = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
      document["SchemaVersion"] = 3;
      document.Remove("OwnedTables");
      foreach (var (_, record) in document["OwnedNamespaces"]!.AsObject())
        record!.AsObject().Remove("TablesUnrecorded");
      File.WriteAllText(path, document.ToJsonString());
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
  public async Task ARun_CreatesTheStagingSchema_AndCleanDropsWhatItCreated_TablesFirst()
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
    Assert.That(
      plan.Tables.Select(t => (t.Item, t.Action)),
      Is.EquivalentTo(
        new[] { ("Records.Staging", CleanAction.Drop), ("Records", CleanAction.Drop) }
      ),
      "The run created both tables, the one in public too."
    );
    var staging = plan.Namespaces.Single();
    Assert.That(staging.Action, Is.EqualTo(CleanAction.Drop));
    Assert.That(staging.Items, Is.EqualTo(new[] { "Records.Staging" }));
    Assert.That(await SchemaOidAsync("staging"), Is.Not.Null, "A plan drops nothing.");

    var applied = await run.CleanAsync(apply: true);

    Assert.That(applied.Namespaces.Single().Done, Is.True, applied.Namespaces.Single().Failure);
    Assert.That(applied.Tables.All(t => t.Done), Is.True);
    Assert.That(await SchemaOidAsync("staging"), Is.Null);
    Assert.That(await TableExistsAsync("public", "transfer_records"), Is.False);
    Assert.That(await SchemaOidAsync("public"), Is.Not.Null, "public is never dropped.");
  }

  [Test]
  public async Task ATableNoRunCreated_InPublic_SurvivesClean()
  {
    await Run(Adapter<TransferRecord>().Provision());
    using var run = new HostedRun(_connectionString);
    await run.RunAsync();

    var applied = await run.CleanAsync(apply: true);

    Assert.That(applied.Tables.Select(t => t.Item), Is.EqualTo(new[] { "Records.Staging" }));
    Assert.That(
      await ScalarAsync<long>("SELECT count(*) FROM public.transfer_records"),
      Is.EqualTo(3),
      "Flowthru didn't create it, so its rows stay."
    );
  }

  [Test]
  public async Task AForeignTableInAnAdoptedSchema_Survives_AndTheSchemaGoesOnceEmpty()
  {
    await ExecuteAsync("CREATE SCHEMA staging; CREATE TABLE staging.audit (id int)");
    using var run = new HostedRun(_connectionString);
    await run.RunAsync();
    var adopted = await run.AdoptAsync("Records.Staging");
    Assert.That(adopted.Single().Outcome, Is.EqualTo(AdoptionOutcome.Adopted));

    var plan = await run.CleanAsync(apply: false);
    var applied = await run.CleanAsync(apply: true);

    Assert.That(
      plan.Tables.Single(t => t.Item == "Records.Staging").Action,
      Is.EqualTo(CleanAction.Drop),
      "The run created staging.transfer_records in the schema it later adopted."
    );
    var schema = applied.Namespaces.Single();
    Assert.That(schema.Action, Is.EqualTo(CleanAction.Keep));
    Assert.That(schema.Reason, Does.Contain("table \"staging\".\"audit\""));
    Assert.That(await TableExistsAsync("staging", "audit"), Is.True, "Flowthru didn't create it.");
    Assert.That(await TableExistsAsync("staging", "transfer_records"), Is.False);
    Assert.That(await SchemaOidAsync("staging"), Is.Not.Null);
    Assert.That(applied.HasProblems, Is.False);

    await ExecuteAsync("DROP TABLE staging.audit");
    var emptied = await run.CleanAsync(apply: true);

    Assert.That(emptied.Namespaces.Single().Done, Is.True, emptied.Namespaces.Single().Failure);
    Assert.That(await SchemaOidAsync("staging"), Is.Null);
  }

  [Test]
  public async Task RecordsFromBeforeTablesWereRecorded_AreMigrated_AndCleanStillEmptiesTheSchema()
  {
    using var run = new HostedRun(_connectionString);
    await run.RunAsync();
    await ExecuteAsync("CREATE TABLE staging.audit (id int)");
    run.RewriteAsVersion3();

    Assert.That(await run.MigrateAsync(), Is.EqualTo(3));
    var plan = await run.CleanAsync(apply: false);
    await run.CleanAsync(apply: true);

    var staged = plan.Tables.Single();
    Assert.That(staged.Item, Is.EqualTo("Records.Staging"));
    Assert.That(staged.Reason, Does.Contain("before it recorded"));
    Assert.That(await TableExistsAsync("staging", "transfer_records"), Is.False);
    Assert.That(await TableExistsAsync("staging", "audit"), Is.True, "Flowthru didn't create it.");
    Assert.That(
      await TableExistsAsync("public", "transfer_records"),
      Is.True,
      "Version 3 recorded no table in public, so it stays."
    );

    await ExecuteAsync("DROP TABLE staging.audit");
    await run.CleanAsync(apply: true);

    Assert.That(await SchemaOidAsync("staging"), Is.Null);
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
[LawsSubject(typeof(NpgsqlCopyStorageAdapter<>))]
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

  protected override async Task<bool> AddForeignTable(ISupportsProvisioning subject)
  {
    await using var connection = new NpgsqlConnection(_databases[subject]);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
      "CREATE TABLE warehouse.foreign_audit (id int)",
      connection
    );
    await command.ExecuteNonQueryAsync();
    return true;
  }
}
