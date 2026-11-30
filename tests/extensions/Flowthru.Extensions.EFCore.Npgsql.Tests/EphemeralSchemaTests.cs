using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Npgsql.Tests.Fixtures;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// <see cref="EFCoreLifecycleExtensions.EphemeralSchema"/> against a real
/// PostgreSQL server: the schema name is quoted as an identifier, so an
/// embedded double quote can't close it and run a second statement. Gated
/// like <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class EphemeralSchemaTests
{
  private PostgreSqlContainer? _container;
  private string _adminConnectionString = null!;

  [OneTimeSetUp]
  public async Task StartContainer()
  {
    var external = Environment.GetEnvironmentVariable(
      NpgsqlRawCopyTransferTests.ExternalServerVariable
    );
    if (!string.IsNullOrWhiteSpace(external))
    {
      _adminConnectionString = external;
      return;
    }

    Assume.That(
      TestCapabilities.Docker.IsAvailable(),
      $"[{TestCapabilities.Docker.Name}] {TestCapabilities.Docker.MissingMessage} "
        + $"(or point {NpgsqlRawCopyTransferTests.ExternalServerVariable} at an existing PostgreSQL server)"
    );
    _container = new PostgreSqlBuilder().WithImage("postgres:16-alpine").Build();
    await _container.StartAsync();
    _adminConnectionString = _container.GetConnectionString();
  }

  [OneTimeTearDown]
  public async Task StopContainer()
  {
    if (_container is not null)
      await _container.DisposeAsync();
  }

  [Test]
  public async Task SchemaName_WithAnEmbeddedQuote_IsOneIdentifier()
  {
    var connectionString = await CreateDatabaseAsync();
    var tag = Guid.NewGuid().ToString("N")[..8];
    var injected = $"pwned_{tag}";
    // Unescaped, this closes the identifier and creates a second schema.
    var schemaName = $"staging_{tag}\"; CREATE SCHEMA \"{injected}";
    var resource = Factory(connectionString)
      .EphemeralSchema(schemaName, o => o.DdlFilter = _ => "SELECT 1;");

    var existedInside = false;
    var result = await resource
      .Use(_ =>
        FlowIO.LiftAsync(
          async _ =>
          {
            existedInside = await SchemaExistsAsync(connectionString, schemaName);
            return FlowUnit.Default;
          },
          source: "test-body"
        )
      )
      .Run();

    Assert.That(result, Is.InstanceOf<EffResult<FlowUnit>.Success>(), () => result.ToString());
    Assert.That(existedInside, Is.True, "Acquire creates the schema under its literal name.");
    Assert.That(await SchemaExistsAsync(connectionString, injected), Is.False);
    Assert.That(
      await SchemaExistsAsync(connectionString, schemaName),
      Is.False,
      "Release drops the literal schema."
    );
  }

  [Test]
  public async Task UseEphemeralSchema_ProvisionsTheSchemaAndItsTablesAroundTheRun()
  {
    var connectionString = await CreateDatabaseAsync();
    var tablesDuringRun = -1L;
    var services = new ServiceCollection();
    services.AddDbContextFactory<StagingSchemaContext>(o => o.UseNpgsql(connectionString));
    services.AddFlowthru(b =>
    {
      b.UseEphemeralSchema<StagingSchemaContext>(StagingSchemaContext.SchemaName);
      b.RegisterFlow(
        "probe",
        () =>
          FlowBuilder.CreateFlow(
            "probe",
            p =>
              p.AddStep(
                "count",
                () =>
                  tablesDuringRun = CountTables(connectionString, StagingSchemaContext.SchemaName)
              )
          )
      );
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.IsSuccess, Is.True, () => string.Join("; ", result.StepResults));
    Assert.That(tablesDuringRun, Is.EqualTo(1), "The model's table exists in the schema.");
    Assert.That(
      await SchemaExistsAsync(connectionString, StagingSchemaContext.SchemaName),
      Is.False
    );
  }

  /// <summary>A context whose tables live in the <c>staging</c> schema.</summary>
  public sealed class StagingSchemaContext(DbContextOptions<StagingSchemaContext> options)
    : DbContext(options)
  {
    public const string SchemaName = "staging";

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
      modelBuilder.HasDefaultSchema(SchemaName);
      modelBuilder.Entity<TransferRecord>(e =>
      {
        e.HasKey(r => r.Id);
        e.ToTable("transfer_records");
      });
    }
  }

  private static long CountTables(string connectionString, string schema)
  {
    using var connection = new NpgsqlConnection(connectionString);
    connection.Open();
    using var command = new NpgsqlCommand(
      "SELECT count(*) FROM information_schema.tables WHERE table_schema = @s",
      connection
    );
    command.Parameters.AddWithValue("s", schema);
    return (long)command.ExecuteScalar()!;
  }

  private static IDbContextFactory<TransferDbContext> Factory(string connectionString) =>
    new Factory<TransferDbContext>(
      new DbContextOptionsBuilder<TransferDbContext>().UseNpgsql(connectionString).Options,
      options => new TransferDbContext(options)
    );

  private static async Task<bool> SchemaExistsAsync(string connectionString, string schema)
  {
    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(
      "SELECT 1 FROM information_schema.schemata WHERE schema_name = @s",
      connection
    );
    command.Parameters.AddWithValue("s", schema);
    return await command.ExecuteScalarAsync() is not null;
  }

  private async Task<string> CreateDatabaseAsync()
  {
    var dbName = $"ephemeral_{Guid.NewGuid():N}";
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
}
