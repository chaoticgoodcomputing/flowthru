using System.Text.Json.Nodes;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.State;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// Provisioning and <c>flowthru clean</c>: a run that writes creates the
/// namespaces and tables its items need, before its first write and never on
/// a dry run, and records the ones it created as Flowthru's. Clean drops only
/// a recorded table whose object ID still matches, then only a recorded
/// namespace left empty: never a table Flowthru didn't create, and never
/// with <c>CASCADE</c>.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class ProvisioningAndCleanTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  /// <summary>
  /// <c>Out</c> is table <c>analytics.out</c>; <c>Published</c> is table
  /// <c>public.published</c> and stages in <c>staging.published</c>.
  /// </summary>
  public sealed class WarehouseCatalog(string dir, FakeSchemaServer server)
    : CatalogAbstract("Warehouse")
  {
    public IItem<IEnumerable<Row>> In =>
      Declare(
        Item.Of<IEnumerable<Row>>("In").Bind(b => b.Json().AtPath(Path.Combine(dir, "in.json")))
      );

    public IItem<IEnumerable<Row>> Out =>
      Declare(
        Item.Of<IEnumerable<Row>>("Out")
          .Bind(_ => new FakeSchemaBinding<IEnumerable<Row>>(server, "analytics", "out"))
      );

    public IItem<IEnumerable<Row>> Published =>
      Declare(
        Item.Of<IEnumerable<Row>>("Published")
          .Staged(_ => new FakeSchemaBinding<IEnumerable<Row>>(server, "staging", "published"))
          .Bind(_ => new FakeSchemaBinding<IEnumerable<Row>>(server, "public", "published"))
      );
  }

  private string _dir = null!;
  private FakeSchemaServer _server = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-provisioning-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "in.json"), """[{"Id":"A"},{"Id":"B"}]""");
    _server = new FakeSchemaServer();
    _server.Create("public");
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

  private string MetadataPath => Path.Combine(_dir, "metadata.json");

  private ServiceProvider Host() =>
    new ServiceCollection()
      .AddFlowthru(b =>
      {
        b.RegisterCatalog(_ => new WarehouseCatalog(_dir, _server));
        b.RegisterFlow<WarehouseCatalog>(
          "main",
          c =>
            FlowBuilder.CreateFlow(
              "main",
              p =>
              {
                p.AddStep("copy", (IEnumerable<Row> r) => r, c.In, c.Out, codeVersion: null);
                p.AddStep(
                  "publish",
                  (IEnumerable<Row> r) => r,
                  c.In,
                  c.Published,
                  codeVersion: null
                );
              }
            )
        );
        b.UseCacheStorage(c => c.Json().AtPath(Path.Combine(_dir, "cache.json")));
        b.UseRecordedMetadataStorage(m => m.Json().AtPath(MetadataPath));
      })
      .BuildServiceProvider();

  private async Task<FlowResult> RunAsync(ExecutionOptions? options = null)
  {
    using var sp = Host();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync((string?)null, options ?? ExecutionOptions.Default);
  }

  private JsonObject Section(string name) =>
    JsonNode.Parse(File.ReadAllText(MetadataPath))![name]!.AsObject();

  private JsonObject OwnedNamespaces() => Section("OwnedNamespaces");

  private JsonObject OwnedTables() => Section("OwnedTables");

  private async Task<T> WithCleaner<T>(Func<NamespaceCleaner, Task<T>> use)
  {
    using var sp = Host();
    return await use(sp.GetRequiredService<NamespaceCleaner>());
  }

  private static string Key(string schema, string table) =>
    FakeSchemaServer.TableKey(schema, table);

  // ── Provisioning ───────────────────────────────────────────────────────

  [Test]
  public async Task ARun_CreatesTheMissingNamespacesAndTables_BeforeItsFirstWrite()
  {
    var result = await RunAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.ToString());
    Assert.That(
      _server.Namespaces.Keys,
      Is.EquivalentTo(new[] { "public", "analytics", "staging" })
    );
    Assert.That(
      _server.Tables.Keys,
      Is.EquivalentTo(new[] { "analytics.out", "public.published", "staging.published" })
    );
  }

  [Test]
  public async Task ARun_RecordsTheNamespacesAndTablesItCreated_WithTheirObjectIds()
  {
    await RunAsync();

    var owned = OwnedNamespaces();
    Assert.That(
      owned.Select(o => o.Key),
      Is.EquivalentTo(new[] { "fake|analytics", "fake|staging" })
    );
    var analytics = owned["fake|analytics"]!;
    Assert.That(
      (string?)analytics["ObjectId"],
      Is.EqualTo(_server.Namespaces["analytics"].ToString())
    );
    Assert.That((string?)analytics["Item"], Is.EqualTo("Out"));
    Assert.That((string?)analytics["Catalog"], Is.EqualTo("Warehouse"));
    Assert.That((bool?)analytics["TablesUnrecorded"], Is.Not.True);
    Assert.That((string?)owned["fake|staging"]!["Item"], Is.EqualTo("Published.Staging"));

    var tables = OwnedTables();
    Assert.That(
      tables.Select(t => t.Key),
      Is.EquivalentTo(
        new[] { Key("analytics", "out"), Key("public", "published"), Key("staging", "published") }
      ),
      "A table Flowthru created is Flowthru's wherever it lives, public included."
    );
    var published = tables[Key("public", "published")]!;
    Assert.That(
      (string?)published["ObjectId"],
      Is.EqualTo(_server.Tables["public.published"].ToString())
    );
    Assert.That((string?)published["Item"], Is.EqualTo("Published"));
    Assert.That((string?)published["Schema"], Is.EqualTo("public"));
    Assert.That((string?)published["Name"], Is.EqualTo("published"));
  }

  [Test]
  public async Task ANamespaceOrTableThatAlreadyExisted_IsNotRecorded()
  {
    _server.CreateTable("public", "published");

    await RunAsync();

    Assert.That(OwnedNamespaces().ContainsKey("fake|public"), Is.False);
    Assert.That(OwnedTables().ContainsKey(Key("public", "published")), Is.False);
  }

  [TestCase(ValidationDepth.Hermetic)]
  [TestCase(ValidationDepth.Shallow)]
  [TestCase(ValidationDepth.Deep)]
  public async Task ADryRun_ProvisionsNothing(ValidationDepth depth)
  {
    await RunAsync(new ExecutionOptions { DryRun = DryRunOption.On, ValidationDepth = depth });

    Assert.That(_server.ProvisionCalls, Is.Zero);
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(_server.Tables, Is.Empty);
  }

  [Test]
  public async Task NormalRuns_NeverDropAnything()
  {
    await RunAsync();
    var namespaces = new Dictionary<string, long>(_server.Namespaces);
    var tables = new Dictionary<string, long>(_server.Tables);

    await RunAsync();
    await RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(_server.Dropped, Is.Empty);
    Assert.That(_server.Namespaces, Is.EquivalentTo(namespaces));
    Assert.That(_server.Tables, Is.EquivalentTo(tables));
  }

  [Test]
  public async Task AProvisioningFailure_FailsPreFlight_WithFT3024()
  {
    _server.FailProvisioning = true;

    var result = await RunAsync();

    Assert.That(result.IsSuccess, Is.False);
    var failure = result.StepResults.OfType<StepResult.Failed>().First();
    Assert.That(failure.StepLabel, Is.EqualTo("preflight:provisioning:Out"));
    var error = ((Flowthru.Validation.Runtime.RuntimeError.PreFlightFailed)failure.Error).Cause;
    Assert.That(
      PreFlightErrorClassifier.Classify(error).DiagnosticCode,
      Is.EqualTo(FlowthruDiagnosticCodes.PreFlightProvisioningFailed)
    );
    Assert.That(error.Message, Does.Contain("permission denied to create schema"));
  }

  // ── flowthru clean ─────────────────────────────────────────────────────

  [Test]
  public async Task ThePlan_ListsEachTableAndSchemaItWouldDrop_AndDropsNothing()
  {
    await RunAsync();

    var plan = await WithCleaner(c => c.PlanAsync());

    Assert.That(
      plan.Tables.ToDictionary(t => t.Table.Key, t => t.Action),
      Is.EquivalentTo(
        new Dictionary<string, CleanAction>
        {
          [Key("analytics", "out")] = CleanAction.Drop,
          [Key("public", "published")] = CleanAction.Drop,
          [Key("staging", "published")] = CleanAction.Drop,
        }
      )
    );
    var byName = plan.Namespaces.ToDictionary(n => n.Namespace.Key, n => n.Action);
    Assert.That(byName["fake|analytics"], Is.EqualTo(CleanAction.Drop));
    Assert.That(byName["fake|staging"], Is.EqualTo(CleanAction.Drop));
    Assert.That(byName["fake|public"], Is.EqualTo(CleanAction.Keep));
    Assert.That(_server.Dropped, Is.Empty, "the plan drops nothing");
    Assert.That(plan.HasProblems, Is.False);
    Assert.That(plan.ChangesAnything, Is.True);
  }

  [Test]
  public async Task Apply_DropsTheOwnedTables_ThenTheSchemasLeftEmpty_AndRemovesTheirRecords()
  {
    await RunAsync();

    var applied = await WithCleaner(c => c.ApplyAsync());

    Assert.That(
      _server.Dropped.Take(3),
      Is.EquivalentTo(new[] { "analytics.out", "public.published", "staging.published" }),
      "Tables go before the schemas that held them."
    );
    Assert.That(_server.Dropped.Skip(3), Is.EquivalentTo(new[] { "analytics", "staging" }));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(_server.Tables, Is.Empty);
    Assert.That(OwnedNamespaces(), Is.Empty);
    Assert.That(OwnedTables(), Is.Empty);
    Assert.That(applied.Tables.All(t => t.Done && t.Failure is null), Is.True);
    Assert.That(
      applied.Namespaces.Where(n => n.Action == CleanAction.Drop).All(n => n.Done),
      Is.True
    );
  }

  [Test]
  public async Task Apply_IsSafeToRepeat_AndTheNextRunProvisionsAgain()
  {
    await RunAsync();
    await WithCleaner(c => c.ApplyAsync());

    var second = await WithCleaner(c => c.ApplyAsync());
    var result = await RunAsync();

    Assert.That(second.Tables, Is.Empty);
    Assert.That(second.Namespaces.Select(n => n.Action), Is.All.EqualTo(CleanAction.Keep));
    Assert.That(result.IsSuccess, Is.True);
    Assert.That(OwnedNamespaces().Select(o => o.Key), Has.Member("fake|analytics"));
    Assert.That(OwnedTables().Select(o => o.Key), Has.Member(Key("analytics", "out")));
  }

  [Test]
  public async Task ATableNoRunCreated_IsNeverDropped_EvenInPublic()
  {
    var existing = _server.CreateTable("public", "published");
    await RunAsync();

    var plan = await WithCleaner(c => c.PlanAsync());
    await WithCleaner(c => c.ApplyAsync());

    Assert.That(plan.Tables.Select(t => t.Table.Key), Has.No.Member(Key("public", "published")));
    Assert.That(_server.Tables["public.published"], Is.EqualTo(existing));
  }

  [Test]
  public async Task AForeignTableInAnAdoptedSchema_Survives_AndKeepsTheSchema()
  {
    _server.Create("analytics");
    var audit = _server.CreateTable("analytics", "audit");
    await RunAsync();
    await WithCleaner(c => c.AdoptAsync(["Out"]));

    var plan = await WithCleaner(c => c.PlanAsync());
    var applied = await WithCleaner(c => c.ApplyAsync());

    Assert.That(
      plan.Tables.Single(t => t.Table.Key == Key("analytics", "out")).Action,
      Is.EqualTo(CleanAction.Drop),
      "The run created analytics.out in the schema it later adopted."
    );
    var analytics = plan.Namespaces.Single(n => n.Namespace.Key == "fake|analytics");
    Assert.That(analytics.Action, Is.EqualTo(CleanAction.Keep));
    Assert.That(analytics.Reason, Does.Contain("table \"analytics\".\"audit\""));
    Assert.That(_server.Tables["analytics.audit"], Is.EqualTo(audit), "the foreign table survives");
    Assert.That(_server.Tables.ContainsKey("analytics.out"), Is.False);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.True);
    Assert.That(
      OwnedNamespaces().ContainsKey("fake|analytics"),
      Is.True,
      "the schema stays Flowthru's, so a later clean drops it once it is empty"
    );
    Assert.That(applied.HasProblems, Is.False);
  }

  [Test]
  public async Task AnAdoptedSchema_IsDroppedOnceEmpty()
  {
    _server.Create("analytics");
    var audit = _server.CreateTable("analytics", "audit");
    await RunAsync();
    await WithCleaner(c => c.AdoptAsync(["Out"]));
    await WithCleaner(c => c.ApplyAsync());
    _server.DropTable("analytics", "audit");

    var applied = await WithCleaner(c => c.ApplyAsync());

    Assert.That(applied.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Done, Is.True);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.False);
    Assert.That(audit, Is.Positive);
  }

  [Test]
  public async Task AForeignTableInASchemaFlowthruCreated_Survives_AndKeepsTheSchema()
  {
    await RunAsync();
    var audit = _server.CreateTable("analytics", "audit");

    var applied = await WithCleaner(c => c.ApplyAsync());

    Assert.That(_server.Tables["analytics.audit"], Is.EqualTo(audit));
    Assert.That(_server.Tables.ContainsKey("analytics.out"), Is.False);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.True);
    Assert.That(
      applied.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Action,
      Is.EqualTo(CleanAction.Keep)
    );
    Assert.That(OwnedNamespaces().ContainsKey("fake|analytics"), Is.True);
    Assert.That(applied.HasProblems, Is.False);
  }

  [Test]
  public async Task ATableCreatedAgainOutsideFlowthru_IsKept_AndItsRecordRemoved()
  {
    await RunAsync();
    _server.DropTable("analytics", "out");
    var recreated = _server.CreateTable("analytics", "out");

    var plan = await WithCleaner(c => c.PlanAsync());
    await WithCleaner(c => c.ApplyAsync());

    var entry = plan.Tables.Single(t => t.Table.Key == Key("analytics", "out"));
    Assert.That(entry.Action, Is.EqualTo(CleanAction.Forget));
    Assert.That(entry.Reason, Does.Contain("outside Flowthru"));
    Assert.That(_server.Tables["analytics.out"], Is.EqualTo(recreated));
    Assert.That(OwnedTables().ContainsKey(Key("analytics", "out")), Is.False);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.True, "it still holds the table");
  }

  [Test]
  public async Task ANamespaceCreatedAgainOutsideFlowthru_IsRefused_AndNotDropped()
  {
    await RunAsync();
    _server.DropSchemaCascade("staging");
    _server.Create("staging");

    var applied = await WithCleaner(c => c.ApplyAsync());

    var staging = applied.Namespaces.Single(n => n.Namespace.Key == "fake|staging");
    Assert.That(staging.Action, Is.EqualTo(CleanAction.Refuse));
    Assert.That(staging.Reason, Does.Contain("flowthru clean adopt Published.Staging"));
    Assert.That(_server.Namespaces.ContainsKey("staging"), Is.True);
    Assert.That(applied.HasProblems, Is.True);
  }

  [Test]
  public async Task ARecordWhoseNamespaceIsGone_IsForgotten_WithItsTables()
  {
    await RunAsync();
    _server.DropSchemaCascade("analytics");

    var plan = await WithCleaner(c => c.PlanAsync());
    await WithCleaner(c => c.ApplyAsync());

    Assert.That(
      plan.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Action,
      Is.EqualTo(CleanAction.Forget)
    );
    Assert.That(
      plan.Tables.Single(t => t.Table.Key == Key("analytics", "out")).Action,
      Is.EqualTo(CleanAction.Forget)
    );
    Assert.That(OwnedNamespaces().ContainsKey("fake|analytics"), Is.False);
    Assert.That(OwnedTables().ContainsKey(Key("analytics", "out")), Is.False);
    Assert.That(_server.Dropped, Does.Not.Contain("analytics"));
  }

  [Test]
  public async Task ATableRecordedForAnItemNoLongerDeclared_IsKept_WithItsRecord()
  {
    await RunAsync();
    var document = JsonNode.Parse(File.ReadAllText(MetadataPath))!.AsObject();
    document["OwnedTables"]![Key("analytics", "out")]!["Item"] = "Renamed";
    File.WriteAllText(MetadataPath, document.ToJsonString());

    var applied = await WithCleaner(c => c.ApplyAsync());

    var entry = applied.Tables.Single(t => t.Table.Key == Key("analytics", "out"));
    Assert.That(entry.Action, Is.EqualTo(CleanAction.Keep));
    Assert.That(entry.Reason, Does.Contain("Renamed"));
    Assert.That(_server.Tables.ContainsKey("analytics.out"), Is.True);
    Assert.That(OwnedTables().ContainsKey(Key("analytics", "out")), Is.True);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.True);
  }

  [Test]
  public async Task Adopt_RecordsAnExistingNamespace_SoCleanMayDropItOnceEmpty()
  {
    _server.Create("analytics");
    await RunAsync();
    var before = await WithCleaner(c => c.PlanAsync());

    var adoptions = await WithCleaner(c => c.AdoptAsync(["Out"]));
    var after = await WithCleaner(c => c.PlanAsync());

    Assert.That(
      before.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Action,
      Is.EqualTo(CleanAction.Keep)
    );
    Assert.That(adoptions.Single().Outcome, Is.EqualTo(AdoptionOutcome.Adopted));
    Assert.That((string?)OwnedNamespaces()["fake|analytics"]!["Origin"], Is.EqualTo("Adopted"));
    Assert.That(
      after.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Action,
      Is.EqualTo(CleanAction.Drop),
      "it holds only the table the run created"
    );
    Assert.That(_server.Dropped, Is.Empty, "adopting drops nothing");
  }

  [Test]
  public async Task Adopt_ReportsItemsItCantAdopt()
  {
    var adoptions = await WithCleaner(c => c.AdoptAsync(["Nope", "In", "Out"]));

    Assert.That(
      adoptions.Select(a => a.Outcome),
      Is.EqualTo(
        new[] { AdoptionOutcome.UnknownItem, AdoptionOutcome.NoNamespace, AdoptionOutcome.Missing }
      )
    );
  }

  [Test]
  public void Clean_RefusesAnUnknownCatalog()
  {
    Assert.ThrowsAsync<ArgumentException>(() => WithCleaner(c => c.PlanAsync(["Nope"])));
  }

  [Test]
  public async Task Clean_RefusesToRun_WhenTheRecordedMetadataNeedsMigrating()
  {
    File.WriteAllText(MetadataPath, """{ "SchemaVersion": 1, "InvalidItems": {} }""");

    var ex = Assert.ThrowsAsync<InvalidOperationException>(() => WithCleaner(c => c.PlanAsync()));

    Assert.That(ex!.Message, Does.Contain("flowthru migrate"));
    await Task.CompletedTask;
  }

  // ── Migrating ownership records ────────────────────────────────────────

  [Test]
  public async Task Migrate_UpgradesVersion1_ByAddingEmptyOwnershipSections()
  {
    File.WriteAllText(
      MetadataPath,
      """
      { "SchemaVersion": 1, "InvalidItems": { "Out": {
        "CheckId": "x", "CheckLabel": "x should hold", "Detail": "1 row failed",
        "RecordedAt": "2026-12-01T00:00:00+00:00" } } }
      """
    );
    using var sp = Host();
    var migrator = sp.GetRequiredService<StateMigrator>();

    var plan = await migrator.ApplyAsync(MigrationScope.All);

    var document = plan.Documents.Single(d => d.Location == MetadataPath);
    Assert.That(document.FromVersion, Is.EqualTo(1));
    Assert.That(document.ToVersion, Is.EqualTo(RecordedMetadataSchema.CurrentVersion));
    Assert.That(string.Join("\n", document.Steps), Does.Contain("ownership records"));
    var stored = JsonNode.Parse(File.ReadAllText(MetadataPath))!;
    Assert.That((int)stored["SchemaVersion"]!, Is.EqualTo(RecordedMetadataSchema.CurrentVersion));
    Assert.That(stored["OwnedNamespaces"]!.AsObject(), Is.Empty);
    Assert.That(stored["OwnedTables"]!.AsObject(), Is.Empty);
    Assert.That(
      stored["InvalidItems"]!["Out"]!["Failures"]!["x"],
      Is.Not.Null,
      "the marks carry over"
    );
  }

  /// <summary>A version 3 document recording <c>analytics</c> (created) and <c>staging</c> (adopted).</summary>
  private void WriteVersion3Records()
  {
    var analytics = _server.Namespaces["analytics"];
    var staging = _server.Namespaces["staging"];
    File.WriteAllText(
      MetadataPath,
      $$"""
      { "SchemaVersion": 3, "InvalidItems": {}, "OwnedNamespaces": {
        "fake|analytics": { "Namespace": "schema \"analytics\"", "ObjectId": "{{analytics}}",
          "Catalog": "Warehouse", "Item": "Out", "Store": "fake", "Environment": null,
          "Origin": "Created", "RecordedAt": "2026-12-01T00:00:00+00:00" },
        "fake|staging": { "Namespace": "schema \"staging\"", "ObjectId": "{{staging}}",
          "Catalog": "Warehouse", "Item": "Published.Staging", "Store": "fake",
          "Environment": null, "Origin": "Adopted", "RecordedAt": "2026-12-01T00:00:00+00:00" } } }
      """
    );
  }

  private async Task MigrateAsync()
  {
    using var sp = Host();
    await sp.GetRequiredService<StateMigrator>().ApplyAsync(MigrationScope.All);
  }

  [Test]
  public async Task Migrate_UpgradesVersion3_KeepingEveryNamespaceRecord()
  {
    _server.CreateTable("analytics", "out");
    _server.CreateTable("staging", "published");
    WriteVersion3Records();

    await MigrateAsync();

    var owned = OwnedNamespaces();
    Assert.That(
      owned.Select(o => o.Key),
      Is.EquivalentTo(new[] { "fake|analytics", "fake|staging" })
    );
    Assert.That(
      (string?)owned["fake|analytics"]!["ObjectId"],
      Is.EqualTo(_server.Namespaces["analytics"].ToString())
    );
    Assert.That((bool?)owned["fake|analytics"]!["TablesUnrecorded"], Is.True);
    Assert.That(
      (bool?)owned["fake|staging"]!["TablesUnrecorded"],
      Is.Not.True,
      "Flowthru never owned the tables of a schema it adopted."
    );
    Assert.That(OwnedTables(), Is.Empty);
  }

  [Test]
  public async Task AMigratedSchemaFlowthruCreated_LosesOnlyItsItemsTables_AndGoesOnceEmpty()
  {
    _server.CreateTable("analytics", "out");
    var audit = _server.CreateTable("analytics", "audit");
    _server.CreateTable("staging", "published");
    WriteVersion3Records();
    await MigrateAsync();

    var plan = await WithCleaner(c => c.PlanAsync());
    await WithCleaner(c => c.ApplyAsync());

    var out_ = plan.Tables.Single(t => t.Table.Key == Key("analytics", "out"));
    Assert.That(out_.Action, Is.EqualTo(CleanAction.Drop));
    Assert.That(out_.Reason, Does.Contain("before it recorded"));
    Assert.That(
      plan.Tables.Select(t => t.Table.Key),
      Has.No.Member(Key("staging", "published")),
      "An adopted schema's tables were never Flowthru's."
    );
    Assert.That(_server.Tables.ContainsKey("analytics.out"), Is.False);
    Assert.That(_server.Tables["analytics.audit"], Is.EqualTo(audit), "the foreign table survives");
    Assert.That(_server.Tables.ContainsKey("staging.published"), Is.True);
    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.True);

    _server.DropTable("analytics", "audit");
    await WithCleaner(c => c.ApplyAsync());

    Assert.That(_server.Namespaces.ContainsKey("analytics"), Is.False);
    Assert.That(OwnedNamespaces().ContainsKey("fake|analytics"), Is.False);
  }
}

/// <summary>
/// Runs <see cref="ISupportsProvisioningLaws"/> against the fake store
/// <see cref="ProvisioningAndCleanTests"/> uses, so the fake keeps the
/// contract Core relies on.
/// </summary>
[TestFixture]
[Category("State")]
public class FakeProvisionedStoreLaws : ISupportsProvisioningLaws
{
  private readonly FakeSchemaServer _server = new();

  protected override Task<ISupportsProvisioning> CreateUnprovisioned() =>
    Task.FromResult<ISupportsProvisioning>(
      new FakeSchemaStore<ProvisioningAndCleanTests.Row>(_server, $"ns_{Guid.NewGuid():N}", "t")
    );

  protected override Task<bool> RecreateNamespace(ISupportsProvisioning subject)
  {
    var name = subject.Namespace!.Key.Split('|')[^1];
    _server.DropSchemaCascade(name);
    _server.Create(name);
    return Task.FromResult(true);
  }

  protected override Task<bool> AddForeignTable(ISupportsProvisioning subject)
  {
    _server.CreateTable(subject.Namespace!.Key.Split('|')[^1], "foreign");
    return Task.FromResult(true);
  }
}
