using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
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
/// Column-type drift on an EF Core item's stored table, read at pre-flight,
/// against a real PostgreSQL table (issue #153). The read probes follow the
/// write-target rule (<see cref="NpgsqlWriteTargetDriftTests"/>): a facet
/// difference on the same base type (<c>numeric(18,6)</c> against
/// <c>numeric</c>), which reads still succeed against, is the
/// <see cref="EFCoreChecks.ColumnTypesShouldMatchTheModel"/> warning; any
/// other type mismatch fails <see cref="BuiltinChecks.ShouldConformToSchema"/>.
/// <c>ItemFactory</c>-built items get the same split. Gated like
/// <see cref="NpgsqlRawCopyTransferTests"/>: point
/// <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a server, or have Docker.
/// </summary>
[TestFixture]
[Category("RequiresDocker")]
public class NpgsqlReadDriftTests
{
  private const string FacetOnly =
    "id integer PRIMARY KEY, price numeric NOT NULL, code varchar NOT NULL, status integer NOT NULL";
  private const string BaseType =
    "id integer PRIMARY KEY, price numeric(18,6) NOT NULL, code varchar(20) NOT NULL, status text NOT NULL";
  private const string Mixed =
    "id integer PRIMARY KEY, price numeric NOT NULL, code varchar(20) NOT NULL, status text NOT NULL";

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

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  public async Task FacetOnlyDrift_IsAWarning_AndTheReadPasses(InspectionLevel depth)
  {
    var run = await RunDeclared(FacetOnly, depth);

    Assert.That(run.Probe.IsValid, Is.True, () => Describe(run.Probe));
    var warning = run.Warnings.Single();
    Assert.That(warning.Label, Is.EqualTo(EFCoreChecks.ColumnTypesShouldMatchTheModel));
    Assert.That(warning.Severity, Is.EqualTo(CheckSeverity.Warn));
    Assert.That(warning.Outcome, Is.EqualTo(CheckOutcome.Failed));
    Assert.That(warning.Detail, Does.Contain("price").And.Contain("code"));
  }

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  public async Task BaseTypeDrift_FailsSchemaConformance(InspectionLevel depth)
  {
    var run = await RunDeclared(BaseType, depth);

    var error = run.Probe.Errors.Single();
    Assert.That(error.ErrorType, Is.EqualTo(ValidationErrorType.SchemaMismatch));
    Assert.That(error.Message, Does.Contain("status"));
    Assert.That(
      run.Warnings.Single().Outcome,
      Is.EqualTo(CheckOutcome.Passed),
      () => run.Warnings.Single().Detail ?? ""
    );
  }

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  public async Task MixedDrift_FailsOnTheBaseTypeAndWarnsOnTheFacets(InspectionLevel depth)
  {
    var run = await RunDeclared(Mixed, depth);

    var blocking = run.Probe.Errors.Single();
    Assert.That(blocking.ErrorType, Is.EqualTo(ValidationErrorType.SchemaMismatch));
    Assert.That(blocking.Message, Does.Contain("status").And.Not.Contain("price"));
    var warning = run.Warnings.Single();
    Assert.That(warning.Outcome, Is.EqualTo(CheckOutcome.Failed));
    Assert.That(warning.Detail, Does.Contain("price").And.Not.Contain("status"));
  }

  [TestCase(InspectionLevel.Shallow)]
  [TestCase(InspectionLevel.Deep)]
  [TestCase(InspectionLevel.Target)]
  public async Task TableCreatedFromTheModel_ReportsNoDrift(InspectionLevel depth)
  {
    // Issue #153's repro: the schema reader reports numeric(18,6) as
    // "numeric" and varchar(20) as "character varying", so a table that
    // matches the model by construction used to report facet drift.
    var connectionString = await CreateDatabaseAsync(columns: null);
    await using (var context = NewContext(connectionString))
    {
      await context.Database.EnsureCreatedAsync();
      context.Records.Add(
        new DriftRecord
        {
          Id = 1,
          Price = 9.5m,
          Code = "A1",
          Status = 1,
        }
      );
      await context.SaveChangesAsync();
    }

    var run = await RunBuiltinChecks(DeclaredItem(connectionString), depth);

    Assert.That(run.Probe.IsValid, Is.True, () => Describe(run.Probe));
    Assert.That(
      run.Warnings.Single().Outcome,
      Is.EqualTo(CheckOutcome.Passed),
      () => run.Warnings.Single().Detail ?? ""
    );
  }

  [Test]
  public async Task FacetOnlyDrift_OnAnEmptyTable_StillFailsTheEmptinessCheck()
  {
    var connectionString = await CreateDatabaseAsync(FacetOnly, seed: false);

    var run = await RunBuiltinChecks(DeclaredItem(connectionString), InspectionLevel.Shallow);

    Assert.That(run.Probe.Errors.Single().ErrorType, Is.EqualTo(ValidationErrorType.EmptyDataset));
    Assert.That(run.Warnings.Single().Outcome, Is.EqualTo(CheckOutcome.Failed));
  }

  [Test]
  public async Task ItemFactoryTable_SplitsReadDrift()
  {
    var connectionString = await CreateDatabaseAsync(Mixed);
    var item = ItemFactory.Enumerable.EFCore<DriftRecord, DriftDbContext>(
      "Records",
      () => NewContext(connectionString)
    );

    var run = await RunBuiltinChecks((IHasBuiltinChecks)item, InspectionLevel.Shallow);

    Assert.That(run.Probe.Errors.Single().Message, Does.Contain("status"));
    Assert.That(
      run.Warnings.Single().Label,
      Is.EqualTo(EFCoreChecks.ColumnTypesShouldMatchTheModel)
    );
    Assert.That(run.Warnings.Single().Detail, Does.Contain("price"));
  }

  [Test]
  public async Task ItemFactoryTable_SplitsWriteTargetDrift()
  {
    var connectionString = await CreateDatabaseAsync(FacetOnly);
    var item = ItemFactory.Enumerable.EFCore<DriftRecord, DriftDbContext>(
      "Records",
      () => NewContext(connectionString)
    );

    var run = await RunBuiltinChecks((IHasBuiltinChecks)item, InspectionLevel.Target);

    Assert.That(run.Probe.IsValid, Is.True, () => Describe(run.Probe));
    Assert.That(
      run.Warnings.Single().Label,
      Is.EqualTo(EFCoreChecks.WriteTargetColumnTypesShouldMatchTheModel)
    );
    Assert.That(run.Warnings.Single().Outcome, Is.EqualTo(CheckOutcome.Failed));
  }

  [Test]
  public async Task ItemFactorySingleton_SplitsReadDrift()
  {
    var connectionString = await CreateDatabaseAsync(FacetOnly);
    var item = ItemFactory.Singleton.EFCore<DriftRecord, DriftDbContext>(
      "Record",
      () => NewContext(connectionString)
    );

    var run = await RunBuiltinChecks((IHasBuiltinChecks)item, InspectionLevel.Shallow);

    Assert.That(run.Probe.IsValid, Is.True, () => Describe(run.Probe));
    Assert.That(run.Warnings.Single().Outcome, Is.EqualTo(CheckOutcome.Failed));
  }

  private async Task<BuiltinCheckRun> RunDeclared(string columns, InspectionLevel depth) =>
    await RunBuiltinChecks(DeclaredItem(await CreateDatabaseAsync(columns)), depth);

  private static IHasBuiltinChecks DeclaredItem(string connectionString)
  {
    var services = new ServiceCollection();
    services.AddDbContextFactory<DriftDbContext>(o => o.UseNpgsql(connectionString));
    services.AddFlowthru(b => b.RegisterCatalog<DriftCatalog>());
    var sp = services.BuildServiceProvider();
    return (IHasBuiltinChecks)sp.GetRequiredService<DriftCatalog>().Records;
  }

  private static async Task<BuiltinCheckRun> RunBuiltinChecks(
    IHasBuiltinChecks item,
    InspectionLevel depth
  )
  {
    var result = await item.RunBuiltinChecks(depth).Run();
    Assert.That(
      result,
      Is.InstanceOf<EffResult<BuiltinCheckRun>.Success>(),
      () => result.ToString()
    );
    return ((EffResult<BuiltinCheckRun>.Success)result).Value;
  }

  private static DriftDbContext NewContext(string connectionString) =>
    new(new DbContextOptionsBuilder<DriftDbContext>().UseNpgsql(connectionString).Options);

  /// <summary>
  /// A fresh database with <c>drift_records</c> created from
  /// <paramref name="columns"/>, or an empty database when it is <c>null</c>.
  /// </summary>
  private async Task<string> CreateDatabaseAsync(string? columns, bool seed = true)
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
    if (columns is null)
      return connectionString;
    await using (var connection = new NpgsqlConnection(connectionString))
    {
      await connection.OpenAsync();
      await using var table = new NpgsqlCommand(
        $"CREATE TABLE drift_records ({columns})",
        connection
      );
      await table.ExecuteNonQueryAsync();
      if (seed)
      {
        // One row, so the read probes read rows past the shape check.
        await using var row = new NpgsqlCommand(
          "INSERT INTO drift_records (id, price, code, status) VALUES (1, 9.5, 'A1', 1)",
          connection
        );
        await row.ExecuteNonQueryAsync();
      }
    }
    return connectionString;
  }

  private static string Describe(ValidationResult result) =>
    string.Join("; ", result.Errors.Select(e => $"{e.ErrorType}: {e.Message}"));
}
