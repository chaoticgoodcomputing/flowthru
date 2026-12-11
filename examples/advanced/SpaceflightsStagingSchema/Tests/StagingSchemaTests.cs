using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace SpaceflightsStagingSchema.Tests;

/// <summary>
/// The example against a real PostgreSQL server: runs create the
/// <c>landing</c> and <c>staging</c> schemas and record them, a dry run
/// creates nothing, a rerun drops nothing, and <c>flowthru clean</c> drops
/// only what runs created. Point <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a
/// server whose role may create databases; each test gets a fresh one.
/// </summary>
[TestFixture]
[NonParallelizable]
public class StagingSchemaTests
{
  private const string ServerVariable = "FLOWTHRU_PG_TEST_CONNSTRING";

  private string _connectionString = null!;
  private string _stateDirectory = null!;

  /// <summary>The example's project directory: its data and settings are read from there.</summary>
  private static string ProjectDirectory([CallerFilePath] string thisFile = "") =>
    Path.GetDirectoryName(Path.GetDirectoryName(thisFile))!;

  [SetUp]
  public async Task SetUp()
  {
    var server = Environment.GetEnvironmentVariable(ServerVariable);
    if (string.IsNullOrWhiteSpace(server))
      Assert.Ignore($"Set {ServerVariable} to a PostgreSQL server to run these tests.");

    var database = $"spaceflights_{Guid.NewGuid():N}";
    await using (var admin = new NpgsqlConnection(server))
    {
      await admin.OpenAsync();
      await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\"", admin);
      await create.ExecuteNonQueryAsync();
    }
    _connectionString = new NpgsqlConnectionStringBuilder(server)
    {
      Database = database,
    }.ConnectionString;
    _stateDirectory = Path.Combine(Path.GetTempPath(), $"spaceflights-state-{Guid.NewGuid():N}");
  }

  [TearDown]
  public void TearDown()
  {
    if (Directory.Exists(_stateDirectory))
      Directory.Delete(_stateDirectory, recursive: true);
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    Program.ConfigureServices(services, ProjectDirectory(), _connectionString, _stateDirectory);
    return services.BuildServiceProvider();
  }

  private async Task<FlowResult> RunAsync(ExecutionOptions? options = null)
  {
    await using var sp = Host();
    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync((string?)null, options ?? ExecutionOptions.Default);
    Assert.That(result.IsSuccess, Is.True, () => $"The run failed: {result.FirstFailure?.Error}");
    return result;
  }

  private async Task<CleanPlan> CleanAsync(bool apply)
  {
    await using var sp = Host();
    var cleaner = sp.GetRequiredService<NamespaceCleaner>();
    return apply ? await cleaner.ApplyAsync() : await cleaner.PlanAsync();
  }

  private async Task<object?> ScalarAsync(string sql)
  {
    await using var connection = new NpgsqlConnection(_connectionString);
    await connection.OpenAsync();
    await using var command = new NpgsqlCommand(sql, connection);
    return await command.ExecuteScalarAsync();
  }

  private async Task<long?> SchemaOidAsync(string schema) =>
    await ScalarAsync($"SELECT oid::bigint FROM pg_namespace WHERE nspname = '{schema}'") as long?;

  private async Task<long> ProductionCompaniesAsync() =>
    (long)(await ScalarAsync("SELECT count(*) FROM public.\"Companies\""))!;

  private JsonObject OwnedNamespaces() =>
    JsonNode.Parse(File.ReadAllText(Path.Combine(_stateDirectory, "metadata.json")))![
      "OwnedNamespaces"
    ]!.AsObject();

  [Test]
  public async Task ARun_PublishesProduction_AndRecordsOnlyTheSchemasItCreated()
  {
    await RunAsync();

    Assert.That(await ProductionCompaniesAsync(), Is.GreaterThan(0));
    Assert.That(await SchemaOidAsync("landing"), Is.Not.Null);
    Assert.That(await SchemaOidAsync("staging"), Is.Not.Null);
    Assert.That(
      OwnedNamespaces().Select(n => n.Key.Split('|')[^1]),
      Is.EquivalentTo(new[] { "landing", "staging" }),
      "public existed before the run, so it is never Flowthru's."
    );
  }

  [Test]
  public async Task ADryRun_CreatesNothing()
  {
    await using (var sp = Host())
      await sp.GetRequiredService<IFlowthruService>()
        .RunAsync((string?)null, new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(await SchemaOidAsync("landing"), Is.Null);
    Assert.That(await SchemaOidAsync("staging"), Is.Null);
    Assert.That(
      await ScalarAsync("SELECT to_regclass('public.\"Companies\"')::text"),
      Is.Null.Or.EqualTo(DBNull.Value)
    );
  }

  [Test]
  public async Task ARerun_DropsNothing()
  {
    await RunAsync();
    var landing = await SchemaOidAsync("landing");
    var staging = await SchemaOidAsync("staging");
    var companies = await ProductionCompaniesAsync();

    await RunAsync();

    Assert.That(await SchemaOidAsync("landing"), Is.EqualTo(landing));
    Assert.That(await SchemaOidAsync("staging"), Is.EqualTo(staging));
    Assert.That(await ProductionCompaniesAsync(), Is.EqualTo(companies));
  }

  [Test]
  public async Task Clean_ShowsThePlan_ThenDropsLandingAndStaging_AndKeepsProduction()
  {
    await RunAsync();
    var companies = await ProductionCompaniesAsync();

    var plan = await CleanAsync(apply: false);
    Assert.That(plan.Namespaces.Select(n => n.Action), Is.All.EqualTo(CleanAction.Drop));
    Assert.That(plan.Namespaces, Has.Count.EqualTo(2));
    Assert.That(await SchemaOidAsync("landing"), Is.Not.Null, "A plan drops nothing.");

    var applied = await CleanAsync(apply: true);

    Assert.That(applied.Namespaces.Select(n => n.Done), Is.All.True);
    Assert.That(await SchemaOidAsync("landing"), Is.Null);
    Assert.That(await SchemaOidAsync("staging"), Is.Null);
    Assert.That(await ProductionCompaniesAsync(), Is.EqualTo(companies));
    Assert.That(OwnedNamespaces(), Is.Empty);
  }
}
