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
/// <c>landing</c> and <c>public_staging</c> schemas and the tables they write,
/// and record them, a dry run creates nothing, a rerun drops nothing, and
/// <c>flowthru clean</c> drops only what runs created. Flowthru's own state is
/// a table in the same database. Point <c>FLOWTHRU_PG_TEST_CONNSTRING</c> at a
/// server whose role may create databases; each test gets a fresh one.
/// </summary>
[TestFixture]
[NonParallelizable]
public class StagingSchemaTests
{
  private const string ServerVariable = "FLOWTHRU_PG_TEST_CONNSTRING";

  private string _connectionString = null!;

  /// <summary>
  /// The example's root directory, four levels up from this file
  /// (<c>src/SpaceflightsStagingSchema/Tests/</c>): its data and settings are
  /// found from there.
  /// </summary>
  private static string ExampleDirectory([CallerFilePath] string thisFile = "") =>
    Path.GetFullPath(Path.Combine(thisFile, "..", "..", "..", ".."));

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
  }

  private ServiceProvider Host()
  {
    var services = new ServiceCollection();
    Program.ConfigureServices(services, ExampleDirectory(), _connectionString);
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

  /// <summary>A section of the recorded metadata, read from its row of the state table.</summary>
  private async Task<JsonObject> RecordedAsync(string section) =>
    JsonNode.Parse(
      (string)
        (
          await ScalarAsync(
            "SELECT \"Content\" FROM public.flowthru_state WHERE \"Key\" = 'metadata'"
          )
        )!
    )![section]!.AsObject();

  private Task<JsonObject> OwnedNamespacesAsync() => RecordedAsync("OwnedNamespaces");

  private async Task<bool> TableExistsAsync(string qualified) =>
    await ScalarAsync($"SELECT to_regclass('{qualified}')::text") is string;

  [Test]
  public async Task ARun_PublishesProduction_AndRecordsOnlyTheSchemasItCreated()
  {
    await RunAsync();

    Assert.That(await ProductionCompaniesAsync(), Is.GreaterThan(0));
    Assert.That(await SchemaOidAsync("landing"), Is.Not.Null);
    Assert.That(await SchemaOidAsync("public_staging"), Is.Not.Null);
    Assert.That(
      (await OwnedNamespacesAsync()).Select(n => n.Key.Split('|')[^1]),
      Is.EquivalentTo(new[] { "landing", "public_staging" }),
      "public existed before the run, so it is never Flowthru's."
    );
    Assert.That(
      (await RecordedAsync("OwnedTables")).Select(t =>
        t.Key.Split('|')[^2] + "." + t.Key.Split('|')[^1]
      ),
      Is.SupersetOf(
        new[]
        {
          "public.Companies",
          "public_staging.Companies",
          "landing.Companies",
          "public.flowthru_state",
        }
      ),
      "Each table a run created is Flowthru's, the ones in public included."
    );
  }

  [Test]
  public async Task TheStagingTables_AreDerivedFromProduction_WithoutItsForeignKeys()
  {
    await RunAsync();

    Assert.That(
      await ScalarAsync("SELECT count(*) FROM public_staging.\"Companies\""),
      Is.EqualTo(await ProductionCompaniesAsync()),
      "Publishing copies the staging rows and leaves them for inspection."
    );
    Assert.That(
      await ScalarAsync(
        "SELECT count(*) FROM information_schema.table_constraints "
          + "WHERE table_schema = 'public_staging' AND constraint_type = 'FOREIGN KEY'"
      ),
      Is.Zero
    );
    Assert.That(
      await ScalarAsync(
        "SELECT count(*) FROM information_schema.table_constraints "
          + "WHERE table_schema = 'public' AND constraint_type = 'FOREIGN KEY'"
      ),
      Is.EqualTo(2),
      "Production keeps its foreign keys."
    );
  }

  [Test]
  public async Task ARun_KeepsFlowthrusStateInTheDatabase()
  {
    await RunAsync();

    Assert.That(
      await ScalarAsync(
        "SELECT count(*) FROM public.flowthru_state "
          + "WHERE \"Key\" IN ('metadata', 'metadata.lock', 'cache')"
      ),
      Is.EqualTo(3),
      "The recorded metadata, its state lock and the cache manifest are rows of the state table."
    );
  }

  [Test]
  public async Task ADryRun_OnAFreshDatabase_PassesAndCreatesNothing()
  {
    await RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(await SchemaOidAsync("landing"), Is.Null);
    Assert.That(await SchemaOidAsync("public_staging"), Is.Null);
    Assert.That(
      await ScalarAsync("SELECT to_regclass('public.\"Companies\"')::text"),
      Is.Null.Or.EqualTo(DBNull.Value)
    );
    Assert.That(
      await ScalarAsync("SELECT to_regclass('public.flowthru_state')::text"),
      Is.Null.Or.EqualTo(DBNull.Value),
      "Not even Flowthru's state table."
    );
  }

  [Test]
  public async Task ARerun_DropsNothing()
  {
    await RunAsync();
    var landing = await SchemaOidAsync("landing");
    var staging = await SchemaOidAsync("public_staging");
    var companies = await ProductionCompaniesAsync();

    await RunAsync();

    Assert.That(await SchemaOidAsync("landing"), Is.EqualTo(landing));
    Assert.That(await SchemaOidAsync("public_staging"), Is.EqualTo(staging));
    Assert.That(await ProductionCompaniesAsync(), Is.EqualTo(companies));
  }

  [Test]
  public async Task Clean_ShowsThePlan_ThenDropsWhatRunsCreated_TheStateTableLast()
  {
    await RunAsync();

    var plan = await CleanAsync(apply: false);
    Assert.That(plan.HasProblems, Is.False);
    Assert.That(plan.Tables.Select(t => t.Action), Is.All.EqualTo(CleanAction.Drop));
    Assert.That(
      plan.Tables.Select(t => t.Table.Display),
      Has.Some.StartsWith("table \"public\".\"Companies\"")
    );
    Assert.That(plan.Tables[^1].Table.Name, Is.EqualTo("flowthru_state"));
    Assert.That(plan.Namespaces.Select(n => n.Action), Is.All.EqualTo(CleanAction.Drop));
    Assert.That(plan.Namespaces, Has.Count.EqualTo(2));
    Assert.That(await SchemaOidAsync("landing"), Is.Not.Null, "A plan drops nothing.");

    var applied = await CleanAsync(apply: true);

    Assert.That(
      applied
        .Tables.Where(t => !t.Done || t.Failure is not null)
        .Select(t => $"{t.Table}: {t.Failure}"),
      Is.Empty
    );
    Assert.That(applied.Namespaces.Select(n => n.Done), Is.All.True);
    Assert.That(await SchemaOidAsync("landing"), Is.Null);
    Assert.That(await SchemaOidAsync("public_staging"), Is.Null);
    Assert.That(await TableExistsAsync("public.\"Companies\""), Is.False);
    Assert.That(await TableExistsAsync("public.flowthru_state"), Is.False);
    Assert.That(await SchemaOidAsync("public"), Is.Not.Null, "public existed before the run.");
  }

  [Test]
  public async Task Clean_KeepsATableNoRunCreated()
  {
    await ScalarAsync("CREATE TABLE public.notes (id int); SELECT 1");
    await ScalarAsync("CREATE SCHEMA landing; CREATE TABLE landing.audit (id int); SELECT 1");
    await RunAsync();

    var applied = await CleanAsync(apply: true);

    Assert.That(await TableExistsAsync("public.notes"), Is.True);
    Assert.That(await TableExistsAsync("landing.audit"), Is.True);
    Assert.That(await TableExistsAsync("landing.\"Companies\""), Is.False);
    Assert.That(
      applied.Namespaces.Single(n => n.Namespace.Display.StartsWith("schema \"landing\"")).Action,
      Is.EqualTo(CleanAction.Keep),
      "landing existed before the run, so it is never Flowthru's."
    );
    Assert.That(await SchemaOidAsync("landing"), Is.Not.Null);
    Assert.That(await SchemaOidAsync("public_staging"), Is.Null);
  }
}
