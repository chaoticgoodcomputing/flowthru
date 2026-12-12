using System.Text.Json;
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

/// <summary>A context that keeps Flowthru's state, in <c>public</c> or in a schema of its own.</summary>
public sealed class StateKeepingDbContext(
  DbContextOptions<StateKeepingDbContext> options,
  string? schema
) : DbContext(options)
{
  public string? StateSchema { get; } = schema;

  protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.AddFlowthruState(schema: StateSchema);
}

/// <summary>Keys the model cache by the state schema, so each schema gets its own model.</summary>
internal sealed class StateSchemaModelCacheKey
  : Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory
{
  public object Create(DbContext context, bool designTime) =>
    (context.GetType(), (context as StateKeepingDbContext)?.StateSchema, designTime);
}

/// <summary>The EF Core document store over PostgreSQL databases.</summary>
internal static class PostgresStateStores
{
  public static IDbContextFactory<StateKeepingDbContext> Factory(
    string connectionString,
    string? schema = null
  ) =>
    new Factory<StateKeepingDbContext>(
      new DbContextOptionsBuilder<StateKeepingDbContext>()
        .UseNpgsql(connectionString)
        .ReplaceService<
          Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory,
          StateSchemaModelCacheKey
        >()
        .Options,
      options => new StateKeepingDbContext(options, schema)
    );

  public static IStorageMedium Over(
    IDbContextFactory<StateKeepingDbContext> factory,
    string key = "metadata"
  )
  {
    var services = new ServiceCollection().AddSingleton(factory).BuildServiceProvider();
    return new EFCoreDocumentMedium<StateKeepingDbContext>(key).CreateMedium(
      new BindingContext(services: services)
    );
  }

  public static async Task<ProvisionResult> ProvisionAsync(IStorageMedium store) =>
    await ((ISupportsProvisioning)store).Provision().Run() switch
    {
      EffResult<ProvisionResult>.Success ok => ok.Value,
      EffResult<ProvisionResult>.Failure failed => throw new AssertionException($"{failed}"),
    };
}

/// <summary>
/// Runs <see cref="ISupportsStateLockLaws"/> against the EF Core document
/// store on PostgreSQL: the primary key lets one concurrent creator win, and
/// the version column, a concurrency token, lets one concurrent replacer win.
/// </summary>
[Category("RequiresDocker")]
public class NpgsqlStateDocumentLockLaws : ISupportsStateLockLaws
{
  private StagingServer _server = null!;

  [OneTimeSetUp]
  public async Task StartServer() => _server = await StagingServer.StartAsync();

  [OneTimeTearDown]
  public async Task StopServer()
  {
    if (_server is not null)
      await _server.DisposeAsync();
  }

  protected override Func<ISupportsStateLock> NewStore()
  {
    var connectionString = _server.CreateEmptyDatabaseAsync().GetAwaiter().GetResult();
    var factory = PostgresStateStores.Factory(connectionString);
    PostgresStateStores.ProvisionAsync(PostgresStateStores.Over(factory)).GetAwaiter().GetResult();
    return () => (ISupportsStateLock)PostgresStateStores.Over(factory);
  }
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against the EF Core document
/// store on PostgreSQL, keeping the state table in a schema of its own, the
/// namespace Flowthru creates and may drop. Each subject gets a fresh database.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlStateDocumentProvisioningLaws : ISupportsProvisioningLaws
{
  private const string Schema = "flowthru";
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
      PostgresStateStores.Over(PostgresStateStores.Factory(connectionString, Schema));
    _databases[store] = connectionString;
    return store;
  }

  protected override async Task<bool> RecreateNamespace(ISupportsProvisioning subject)
  {
    await using var connection = new NpgsqlConnection(_databases[subject]);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
      $"DROP SCHEMA {Schema} CASCADE; CREATE SCHEMA {Schema}",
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
      $"CREATE TABLE {Schema}.foreign_audit (id int)",
      connection
    );
    await command.ExecuteNonQueryAsync();
    return true;
  }
}

/// <summary>
/// Flowthru's state in PostgreSQL: the state table is created where the
/// model puts it, and recorded as Flowthru's, in <c>public</c> too; a schema
/// of its own that a run created is recorded as well. <c>flowthru clean
/// --apply</c> drops them last, after everything whose records they hold.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlStateDocumentTests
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

  private async Task<object?> ScalarAsync(string sql)
  {
    await using var connection = new NpgsqlConnection(_connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection);
    return await command.ExecuteScalarAsync();
  }

  private async Task<bool> SchemaExistsAsync(string schema) =>
    await ScalarAsync($"SELECT count(*) FROM pg_namespace WHERE nspname = '{schema}'") is 1L;

  [Test]
  public async Task TheStateTableInPublic_IsCreated_AndClaimed_ButPublicNever()
  {
    var store = PostgresStateStores.Over(PostgresStateStores.Factory(_connectionString));

    var created = await PostgresStateStores.ProvisionAsync(store);

    Assert.That(created.CreatedNamespaceObjectId, Is.Null);
    Assert.That(((ISupportsProvisioning)store).Namespace, Is.Null);
    Assert.That(
      created.CreatedTables.Select(t => t.Table.Name),
      Is.EqualTo(new[] { "flowthru_state" })
    );
    Assert.That(
      await ScalarAsync("SELECT to_regclass('public.flowthru_state')::text"),
      Is.EqualTo("flowthru_state")
    );
  }

  [Test]
  public async Task ADocumentAndItsLock_AreSiblingRows()
  {
    var store = PostgresStateStores.Over(PostgresStateStores.Factory(_connectionString));
    await PostgresStateStores.ProvisionAsync(store);

    using (var bytes = new MemoryStream("{}"u8.ToArray()))
      Assert.That(
        await store.WriteStream(bytes).Run(),
        Is.InstanceOf<EffResult<FlowUnit>.Success>()
      );
    await ((ISupportsStateLock)store).WriteLock("held", null).Run();

    Assert.That(
      await ScalarAsync(
        "SELECT string_agg(\"Key\", ',' ORDER BY \"Key\") FROM public.flowthru_state"
      ),
      Is.EqualTo("metadata,metadata.lock")
    );
  }

  public sealed class EmptyCatalog : CatalogAbstract;

  private ServiceProvider Host(string dir, string? schema = "flowthru")
  {
    var services = new ServiceCollection();
    services.AddSingleton(PostgresStateStores.Factory(_connectionString, schema));
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new EmptyCatalog());
      b.RegisterFlow("noop", () => FlowBuilder.CreateFlow("noop", _ => { }));
      b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(dir, "cache.json")));
      b.UseRecordedMetadataStorage(m =>
        m.Json().Using<StateKeepingDbContext>().EFCoreDocument("metadata")
      );
    });
    return services.BuildServiceProvider();
  }

  [Test]
  public async Task AStateSchemaARunCreated_IsRecorded_AndCleanDropsIt()
  {
    var dir = Path.Combine(Path.GetTempPath(), $"flowthru-pg-state-{Guid.NewGuid():N}");
    Directory.CreateDirectory(dir);
    try
    {
      await using (var sp = Host(dir))
      {
        var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("noop");
        Assert.That(result.IsSuccess, Is.True, () => result.ToString());
      }
      Assert.That(await SchemaExistsAsync("flowthru"), Is.True);
      var content = (string)
        (
          await ScalarAsync(
            "SELECT \"Content\" FROM flowthru.flowthru_state WHERE \"Key\" = 'metadata'"
          )
        )!;
      var root = JsonDocument.Parse(content).RootElement;
      Assert.That(
        root.GetProperty("OwnedNamespaces").EnumerateObject().Select(p => p.Name.Split('|')[^1]),
        Is.EqualTo(new[] { "flowthru" })
      );
      Assert.That(
        root.GetProperty("OwnedTables").EnumerateObject().Select(p => p.Name.Split('|')[^1]),
        Is.EqualTo(new[] { "flowthru_state" })
      );

      CleanPlan applied;
      await using (var sp = Host(dir))
        applied = await sp.GetRequiredService<NamespaceCleaner>().ApplyAsync();

      Assert.That(applied.Tables.Single().Done, Is.True, applied.Tables.Single().Failure);
      Assert.That(applied.Namespaces.Single().Done, Is.True, applied.Namespaces.Single().Failure);
      Assert.That(await SchemaExistsAsync("flowthru"), Is.False);
    }
    finally
    {
      Directory.Delete(dir, recursive: true);
    }
  }

  [Test]
  public async Task AnOwnedStateTableInPublic_IsDroppedLast_AndPublicStays()
  {
    var dir = Path.Combine(Path.GetTempPath(), $"flowthru-pg-state-{Guid.NewGuid():N}");
    Directory.CreateDirectory(dir);
    try
    {
      await using (var sp = Host(dir, schema: null))
      {
        var result = await sp.GetRequiredService<IFlowthruService>().RunAsync("noop");
        Assert.That(result.IsSuccess, Is.True, () => result.ToString());
      }
      Assert.That(
        await ScalarAsync("SELECT to_regclass('public.flowthru_state')::text"),
        Is.EqualTo("flowthru_state")
      );

      CleanPlan plan;
      await using (var sp = Host(dir, schema: null))
        plan = await sp.GetRequiredService<NamespaceCleaner>().PlanAsync();
      CleanPlan applied;
      await using (var sp = Host(dir, schema: null))
        applied = await sp.GetRequiredService<NamespaceCleaner>().ApplyAsync();

      var state = plan.Tables.Single();
      Assert.That(state.Action, Is.EqualTo(CleanAction.Drop));
      Assert.That(state.Table.Display, Does.StartWith("table \"flowthru_state\" on "));
      Assert.That(plan.Namespaces, Is.Empty, "public is never Flowthru's");
      Assert.That(applied.Tables.Single().Done, Is.True, applied.Tables.Single().Failure);
      Assert.That(
        await ScalarAsync("SELECT to_regclass('public.flowthru_state')::text"),
        Is.Null.Or.EqualTo(DBNull.Value)
      );
      Assert.That(await SchemaExistsAsync("public"), Is.True);
    }
    finally
    {
      Directory.Delete(dir, recursive: true);
    }
  }
}
