using System.Collections.Concurrent;
using System.Text.Json;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Tests.Kits.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// A PostgreSQL table declared <c>.Staged()</c> derives its staging table:
/// the same table in <c>{schema}_staging</c>, through the item's own context
/// type. A run creates the staging schema and table (without foreign keys)
/// and records the schema, the item's checks audit the staged rows, Core
/// publishes them with an <c>INSERT … SELECT</c> inside the database, and
/// <c>flowthru clean</c> drops the staging schema.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlDerivedStagingTests
{
  private StagingServer _server = null!;
  private string _connectionString = null!;
  private string _dir = null!;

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
    _connectionString = await _server.CreateEmptyDatabaseAsync();
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-pg-derived-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
  }

  [TearDown]
  public void TearDown()
  {
    try
    {
      Directory.Delete(_dir, recursive: true);
    }
    catch (IOException) { }
  }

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

  private Task<long?> SchemaOidAsync(string schema) =>
    ScalarAsync<long?>($"SELECT oid::bigint FROM pg_namespace WHERE nspname = '{schema}'");

  private async Task<bool> TableExistsAsync(string schema, string table) =>
    await ScalarAsync<long>(
      "SELECT count(*) FROM information_schema.tables "
        + $"WHERE table_schema = '{schema}' AND table_name = '{table}'"
    ) == 1;

  private Task<long> CountAsync(string table) => ScalarAsync<long>($"SELECT count(*) FROM {table}");

  // ── A run, publish, then clean ──────────────────────────────────────────

  public sealed class ShippingCatalog(string dir, string? stagingSchema = null)
    : CatalogAbstract("Shipping")
  {
    public IItem<IEnumerable<Carrier>> IncomingCarriers =>
      Declare(
        Item.Of<IEnumerable<Carrier>>("IncomingCarriers")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "carriers.json")))
      );

    public IItem<IEnumerable<Shipment>> IncomingShipments =>
      Declare(
        Item.Of<IEnumerable<Shipment>>("IncomingShipments")
          .Bind(b => b.Json().AtPath(Path.Combine(dir, "shipments.json")))
      );

    public IItem<IEnumerable<Carrier>> Carriers =>
      Declare(
        Item.Of<IEnumerable<Carrier>>("Carriers")
          .Bind(b => b.Using<WarehouseDbContext>().NpgsqlTable())
      );

    // Staged, under a foreign key to Carriers, which isn't staged: the
    // staging table has no foreign keys, so staging doesn't need carriers.
    public IItem<IEnumerable<Shipment>> Shipments =>
      Declare(
        Item.Of<IEnumerable<Shipment>>("Shipments")
          .CheckEach(
            condition: s => s.CarrierId > 0,
            label: "carrier ids should be positive",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(b =>
            stagingSchema is null
              ? b.Using<WarehouseDbContext>().NpgsqlTable()
              : b.Using<WarehouseDbContext>().NpgsqlTable().WithStagingSchema(stagingSchema)
          )
      );
  }

  private sealed class Captured : ILoggerProvider
  {
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Logger(Lines);

    public void Dispose() { }

    private sealed class Logger(ConcurrentQueue<string> lines) : ILogger
    {
      public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

      public bool IsEnabled(LogLevel logLevel) => true;

      public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter
      ) => lines.Enqueue(formatter(state, exception));
    }
  }

  private ServiceProvider Host(string? stagingSchema = null, Captured? log = null)
  {
    var services = new ServiceCollection();
    services.AddLogging(l =>
    {
      if (log is not null)
        l.AddProvider(log);
    });
    services.AddDbContextFactory<WarehouseDbContext>(o => o.UseNpgsql(_connectionString));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new ShippingCatalog(_dir, stagingSchema));
      b.RegisterFlow<ShippingCatalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p =>
            {
              p.AddStep(
                "carriers",
                (IEnumerable<Carrier> r) => r,
                c.IncomingCarriers,
                c.Carriers,
                codeVersion: null
              );
              p.AddStep<IEnumerable<Shipment>, IEnumerable<Carrier>, IEnumerable<Shipment>>(
                "shipments",
                input => input.Item1,
                (c.IncomingShipments, c.Carriers),
                c.Shipments,
                codeVersion: null
              );
            }
          )
      );
      b.UseCacheStorage(_ =>
        ItemFactory.Singleton.Json<CacheManifest>(
          "flowthru.cache",
          Path.Combine(_dir, "cache.json")
        )
      );
      b.UseRecordedMetadataStorage(_ =>
        ItemFactory.Singleton.Json<RecordedMetadata>(
          "flowthru.metadata",
          Path.Combine(_dir, "metadata.json")
        )
      );
    });
    return services.BuildServiceProvider();
  }

  private async Task<(FlowResult Result, IReadOnlyList<string> Log)> RunAsync(
    IEnumerable<Shipment> shipments,
    string? stagingSchema = null
  )
  {
    File.WriteAllText(
      Path.Combine(_dir, "carriers.json"),
      JsonSerializer.Serialize(
        new[]
        {
          new Carrier { Id = 1, Name = "Acme" },
          new Carrier { Id = 2, Name = "Bolt" },
        }
      )
    );
    File.WriteAllText(Path.Combine(_dir, "shipments.json"), JsonSerializer.Serialize(shipments));
    var log = new Captured();
    await using var sp = Host(stagingSchema, log);
    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync((string?)null, ExecutionOptions.Default);
    return (result, log.Lines.ToList());
  }

  private static readonly Shipment[] Good =
  [
    new() { Id = 10, CarrierId = 1 },
    new() { Id = 11, CarrierId = 2 },
  ];

  [Test]
  public async Task AStagedTable_StagesInADerivedSchema_WithoutForeignKeys_AndPublishesNatively()
  {
    var (result, log) = await RunAsync(Good);

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await TableExistsAsync("warehouse_staging", "shipments"), Is.True);
    Assert.That(
      await TableExistsAsync("warehouse_staging", "carriers"),
      Is.False,
      "A staging table has no foreign keys, so the tables they reference aren't staged."
    );
    Assert.That(
      await ScalarAsync<long>(
        "SELECT count(*) FROM information_schema.table_constraints "
          + "WHERE table_schema = 'warehouse_staging' AND constraint_type = 'FOREIGN KEY'"
      ),
      Is.Zero
    );
    Assert.That(await CountAsync("warehouse.shipments"), Is.EqualTo(2));
    Assert.That(await CountAsync("warehouse_staging.shipments"), Is.EqualTo(2));
    Assert.That(
      log.Any(l => l.Contains("Shipments.Staging → Shipments: Native", StringComparison.Ordinal)),
      Is.True,
      string.Join("\n", log.Where(l => l.Contains('⇪')))
    );
  }

  [Test]
  public async Task AFailedAudit_LeavesThePublishedTable_AndKeepsTheStagedRows()
  {
    await RunAsync(Good);

    var (result, _) = await RunAsync([new() { Id = 12, CarrierId = -1 }]);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(await CountAsync("warehouse.shipments"), Is.EqualTo(2));
    Assert.That(
      await ScalarAsync<long>("SELECT count(*) FROM warehouse_staging.shipments WHERE \"Id\" = 12"),
      Is.EqualTo(1)
    );
    Assert.That(
      File.ReadAllText(Path.Combine(_dir, "metadata.json")),
      Does.Contain("Shipments.Staging")
    );
  }

  [Test]
  public async Task CleanDropsTheStagingSchemaARunCreated()
  {
    await RunAsync(Good);
    var created = await SchemaOidAsync("warehouse_staging");

    await using (var sp = Host())
    {
      var plan = await sp.GetRequiredService<NamespaceCleaner>().PlanAsync();
      var staging = plan.Namespaces.Single(n => n.Namespace.Display.Contains("warehouse_staging"));
      Assert.That(staging.Action, Is.EqualTo(CleanAction.Drop));
      Assert.That(staging.Items, Is.EqualTo(new[] { "Shipments.Staging" }));
    }
    await using (var sp = Host())
      await sp.GetRequiredService<NamespaceCleaner>().ApplyAsync();

    Assert.That(created, Is.Not.Null);
    Assert.That(await SchemaOidAsync("warehouse_staging"), Is.Null);
  }

  [Test]
  public async Task AStagingSchemaThatExistedBefore_IsNeverRecorded()
  {
    await using (var connection = new NpgsqlConnection(_connectionString))
    {
      await connection.OpenAsync();
      await using var command = new NpgsqlCommand("CREATE SCHEMA warehouse_staging", connection);
      await command.ExecuteNonQueryAsync();
    }

    await RunAsync(Good);

    await using var sp = Host();
    var plan = await sp.GetRequiredService<NamespaceCleaner>().PlanAsync();
    Assert.That(
      plan.Namespaces.Single(n => n.Namespace.Display.Contains("warehouse_staging")).Action,
      Is.Not.EqualTo(CleanAction.Drop)
    );
  }

  [Test]
  public async Task WithStagingSchema_StagesInTheNamedSchema()
  {
    var (result, _) = await RunAsync(Good, stagingSchema: "audit");

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(await TableExistsAsync("audit", "shipments"), Is.True);
    Assert.That(await SchemaOidAsync("warehouse_staging"), Is.Null);
    Assert.That(await CountAsync("warehouse.shipments"), Is.EqualTo(2));
  }

  [Test]
  public async Task ATableInNoSchema_StagesInTheStagingSchema()
  {
    using var services = new ServiceCollection()
      .AddDbContextFactory<WarehouseDbContext>(o => o.UseNpgsql(_connectionString))
      .BuildServiceProvider();
    var binding = Item.Of<IEnumerable<TransferRecord>>("Records")
      .Bind(b => b.Using<WarehouseDbContext>().NpgsqlTable())
      .Binding!;
    var staging = ((IStageableBinding)binding).DeriveStaging(
      new StagingRequest<IEnumerable<TransferRecord>>("Records", binding)
    );
    var adapter = staging.CreateAdapter(
      new BindingContext(services: services).ForItem("Records.Staging")
    );

    await ((ISupportsProvisioning)adapter).Provision().Run();

    Assert.That(await TableExistsAsync("staging", "transfer_records"), Is.True);
    Assert.That(await TableExistsAsync("public", "transfer_records"), Is.False);
  }
}

/// <summary>
/// Runs <see cref="IStageableBindingLaws{T}"/> against
/// <see cref="NpgsqlTableBinding{TRow, TContext}"/>, with its context
/// factory in the host's services.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlTableStageableLaws : IStageableBindingLaws<IEnumerable<Shipment>>
{
  private StagingServer _server = null!;
  private ServiceProvider _services = null!;

  [OneTimeSetUp]
  public async Task StartServer()
  {
    _server = await StagingServer.StartAsync();
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    _services = new ServiceCollection()
      .AddDbContextFactory<WarehouseDbContext>(o => o.UseNpgsql(connectionString))
      .BuildServiceProvider();
  }

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_services is not null)
      await _services.DisposeAsync();
    if (_server is not null)
      await _server.DisposeAsync();
  }

  protected override BindingContext Context =>
    new BindingContext(services: _services).ForItem("Orders");

  protected override IBinding<IEnumerable<Shipment>> CreateBinding() =>
    Item.Of<IEnumerable<Shipment>>("Shipments")
      .Bind(b => b.Using<WarehouseDbContext>().NpgsqlTable())
      .Binding!;
}

/// <summary>
/// Runs <see cref="ISupportsNativePublishLaws{TRow}"/> against a PostgreSQL
/// table and its derived staging table in <c>warehouse_staging</c>.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlNativePublishLaws : ISupportsNativePublishLaws<Carrier>
{
  private StagingServer _server = null!;
  private ServiceProvider _services = null!;
  private readonly Dictionary<
    ISupportsNativePublish,
    IStorageAdapter<IEnumerable<Carrier>>
  > _adapters = [];

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  [SetUp]
  public async Task CreateDatabase()
  {
    var connectionString = await _server.CreateEmptyDatabaseAsync();
    _services = new ServiceCollection()
      .AddDbContextFactory<WarehouseDbContext>(o => o.UseNpgsql(connectionString))
      .BuildServiceProvider();
  }

  [TearDown]
  public async Task DropServices()
  {
    _adapters.Clear();
    await _services.DisposeAsync();
  }

  private static IBinding<IEnumerable<Carrier>> Binding() =>
    Item.Of<IEnumerable<Carrier>>("Carriers")
      .Bind(b => b.Using<WarehouseDbContext>().NpgsqlTable())
      .Binding!;

  private ISupportsNativePublish Track(IBinding<IEnumerable<Carrier>> binding, string label)
  {
    var context = new BindingContext(services: _services).ForItem(label);
    var adapter = binding.CreateAdapter(context);
    Ok(((ISupportsProvisioning)adapter).Provision()).GetAwaiter().GetResult();
    var publish = ((INativePublishBinding)binding).CreateNativePublish(context);
    _adapters[publish] = adapter;
    return publish;
  }

  protected override ISupportsNativePublish CreateStore(string name) => Track(Binding(), name);

  protected override ISupportsNativePublish CreateStaging(string name)
  {
    var binding = Binding();
    return Track(
      ((IStageableBinding)binding).DeriveStaging(
        new StagingRequest<IEnumerable<Carrier>>(name, binding)
      ),
      $"{name}.Staging"
    );
  }

  protected override async Task Write(ISupportsNativePublish store, IReadOnlyList<Carrier> rows) =>
    await Ok(_adapters[store].Save(rows));

  protected override async Task<IReadOnlyList<Carrier>> Read(ISupportsNativePublish store) =>
    (await Ok(_adapters[store].Load())).ToList();

  protected override IReadOnlyList<Carrier> Rows() =>
    [new() { Id = 1, Name = "Acme" }, new() { Id = 2, Name = "Bolt" }];

  protected override IReadOnlyList<Carrier> OtherRows() => [new() { Id = 9, Name = "Old" }];

  private static async Task<T> Ok<T>(FlowIO<T> io) =>
    await io.Run() switch
    {
      EffResult<T>.Success ok => ok.Value,
      EffResult<T>.Failure err => throw new AssertionException(err.Error.ToString()),
      _ => throw new InvalidOperationException(),
    };
}
