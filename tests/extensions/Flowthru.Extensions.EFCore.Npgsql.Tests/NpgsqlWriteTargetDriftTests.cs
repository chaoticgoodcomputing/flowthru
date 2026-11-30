using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Data.Storage.EFCore.Npgsql;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Prelude;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Testcontainers.PostgreSql;

namespace Flowthru.Extensions.EFCore.Npgsql.Tests;

/// <summary>
/// Column-type drift on an EF Core write target, against a real PostgreSQL
/// table. Only a facet difference on the same base type (<c>numeric(18,6)</c>
/// against <c>numeric</c>, <c>varchar(20)</c> against <c>varchar</c>), which
/// writes still succeed against, is the
/// <see cref="EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel"/>
/// warning. Any other type mismatch fails at INSERT, so it fails
/// <see cref="BuiltinChecks.WriteTargetShouldBeReachable"/> at pre-flight.
/// Gated like <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlWriteTargetDriftTests
{
  private PostgreSqlContainer? _container;
  private string _adminConnectionString = null!;

  public sealed class DriftCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<DriftRecord>> Records =>
      Declare(
        Item.Of<IEnumerable<DriftRecord>>("Records")
          .Bind(b => b.Using<DriftDbContext>().NpgsqlTable())
      );
  }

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
  public async Task FacetOnlyDrift_IsAWarning_AndTheWriteTargetStaysReachable()
  {
    var run = await RunWriteTargetChecks(
      "id integer PRIMARY KEY, price numeric NOT NULL, code varchar NOT NULL, status integer NOT NULL"
    );

    Assert.That(run.Probe.IsValid, Is.True, () => Describe(run.Probe));
    var warning = run.Warnings.Single();
    Assert.That(warning.Label, Is.EqualTo(EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel));
    Assert.That(warning.Outcome, Is.EqualTo(CheckOutcome.Failed));
  }

  [Test]
  public async Task BaseTypeDrift_FailsTheWriteTarget()
  {
    // status is an integer in the model but text in the table: INSERT fails.
    var run = await RunWriteTargetChecks(
      "id integer PRIMARY KEY, price numeric(18,6) NOT NULL, code varchar(20) NOT NULL, status text NOT NULL"
    );

    Assert.That(run.Probe.IsValid, Is.False);
    Assert.That(
      run.Probe.Errors.Single().ErrorType,
      Is.EqualTo(ValidationErrorType.SchemaMismatch)
    );
    Assert.That(run.Probe.Errors.Single().Message, Does.Contain("status"));
  }

  [Test]
  public async Task MixedDrift_FailsOnTheBaseTypeAndWarnsOnTheFacets()
  {
    var run = await RunWriteTargetChecks(
      "id integer PRIMARY KEY, price numeric NOT NULL, code varchar(20) NOT NULL, status text NOT NULL"
    );

    var blocking = run.Probe.Errors.Single();
    Assert.That(blocking.ErrorType, Is.EqualTo(ValidationErrorType.SchemaMismatch));
    Assert.That(blocking.Message, Does.Contain("status").And.Not.Contain("price"));
    var warning = run.Warnings.Single();
    Assert.That(warning.Outcome, Is.EqualTo(CheckOutcome.Failed));
    Assert.That(warning.Detail, Does.Contain("price").And.Not.Contain("status"));
  }

  private async Task<BuiltinCheckRun> RunWriteTargetChecks(string columns)
  {
    var connectionString = await CreateDatabaseAsync(columns);
    var services = new ServiceCollection();
    services.AddDbContextFactory<DriftDbContext>(o => o.UseNpgsql(connectionString));
    services.AddFlowthru(b => b.RegisterCatalog<DriftCatalog>());
    await using var sp = services.BuildServiceProvider();
    var item = (IHasBuiltinChecks)sp.GetRequiredService<DriftCatalog>().Records;

    var result = await item.RunBuiltinChecks(BuiltinProbe.WriteTarget).Run();

    Assert.That(
      result,
      Is.InstanceOf<EffResult<BuiltinCheckRun>.Success>(),
      () => result.ToString()
    );
    return ((EffResult<BuiltinCheckRun>.Success)result).Value;
  }

  private async Task<string> CreateDatabaseAsync(string columns)
  {
    var dbName = $"drift_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(_adminConnectionString))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{dbName}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    var connectionString = new NpgsqlConnectionStringBuilder(_adminConnectionString)
    {
      Database = dbName,
    }.ConnectionString;
    await using (var connection = new NpgsqlConnection(connectionString))
    {
      await connection.OpenAsync();
      await using var table = new NpgsqlCommand(
        $"CREATE TABLE drift_records ({columns})",
        connection
      );
      await table.ExecuteNonQueryAsync();
    }
    return connectionString;
  }

  private static string Describe(ValidationResult result) =>
    string.Join("; ", result.Errors.Select(e => $"{e.ErrorType}: {e.Message}"));
}

/// <summary>An entity whose columns carry store-type facets.</summary>
[FlowthruSchema]
public partial record DriftRecord
{
  public required int Id { get; init; }
  public required decimal Price { get; init; }
  public required string Code { get; init; }
  public required int Status { get; init; }
}

/// <summary>
/// Maps <see cref="DriftRecord"/> with explicit facets: <c>numeric(18,6)</c>
/// and <c>varchar(20)</c>.
/// </summary>
public sealed class DriftDbContext : DbContext
{
  public DriftDbContext(DbContextOptions<DriftDbContext> options)
    : base(options) { }

  public DbSet<DriftRecord> Records => Set<DriftRecord>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    modelBuilder.Entity<DriftRecord>(e =>
    {
      e.HasKey(r => r.Id);
      e.ToTable("drift_records");
      e.Property(r => r.Id).HasColumnName("id");
      e.Property(r => r.Price).HasColumnName("price").HasColumnType("numeric(18,6)");
      e.Property(r => r.Code).HasColumnName("code").HasColumnType("varchar(20)");
      e.Property(r => r.Status).HasColumnName("status");
    });
  }
}
