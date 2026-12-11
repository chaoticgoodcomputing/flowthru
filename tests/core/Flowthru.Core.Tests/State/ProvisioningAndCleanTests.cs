using System.Text.Json.Nodes;
using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Tests.Kits.Storage;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.State;

/// <summary>
/// Provisioning and <c>flowthru clean</c>: a run that writes creates the
/// namespaces its items need, before its first write and never on a dry
/// run, and records the ones it created as Flowthru's. Only a recorded
/// namespace whose object ID still matches is ever dropped, and only by
/// <c>flowthru clean --apply</c>.
/// </summary>
[TestFixture]
[Category("State")]
[NonParallelizable]
public class ProvisioningAndCleanTests
{
  public sealed record Row(string Id) : IStructuredSerializable;

  /// <summary>
  /// A database server's namespaces as the fake stores see them: each has an
  /// object ID, which is new every time one is created.
  /// </summary>
  public sealed class FakeServer
  {
    private long _nextId = 16384;

    public Dictionary<string, long> Namespaces { get; } = new(StringComparer.Ordinal);

    public List<string> Dropped { get; } = [];

    public int ProvisionCalls { get; set; }

    public bool FailProvisioning { get; set; }

    public long Create(string name) => Namespaces[name] = ++_nextId;
  }

  /// <summary>An in-memory store that lives in a namespace of <see cref="FakeServer"/>.</summary>
  internal sealed class ProvisionedStore<T>(FakeServer server, string name)
    : IStorageAdapter<T>,
      ISupportsProvisioning
  {
    private readonly MemoryStorageAdapter<T> _data = new();

    public StorageTraits Traits => _data.Traits;

    public StorageNamespace Namespace => new($"fake|{name}", $"schema \"{name}\"");

    StorageNamespace? ISupportsProvisioning.Namespace => Namespace;

    public FlowIO<T> Load() => _data.Load();

    public FlowIO<FlowUnit> Save(T data) =>
      server.Namespaces.ContainsKey(name)
        ? _data.Save(data)
        : FlowIO.Fail<FlowUnit>(
          new Flowthru.Validation.Runtime.RuntimeError.External(
            "fake.save",
            new InvalidOperationException($"schema \"{name}\" does not exist")
          )
        );

    public FlowIO<bool> Exists() => _data.Exists();

    public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
      FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<ProvisionResult> Provision() =>
      FlowIO.Lift(() =>
      {
        server.ProvisionCalls++;
        if (server.FailProvisioning)
          throw new InvalidOperationException("permission denied to create schema");
        return server.Namespaces.ContainsKey(name)
          ? ProvisionResult.NothingCreated
          : ProvisionResult.CreatedNamespace(server.Create(name).ToString());
      });

    public FlowIO<string?> IdentifyNamespace() =>
      FlowIO.Lift(() => server.Namespaces.TryGetValue(name, out var id) ? id.ToString() : null);

    public FlowIO<FlowUnit> DropNamespace(string expectedObjectId) =>
      FlowIO.Lift(() =>
      {
        if (!server.Namespaces.TryGetValue(name, out var id) || id.ToString() != expectedObjectId)
          throw new InvalidOperationException($"schema \"{name}\" isn't {expectedObjectId}");
        server.Namespaces.Remove(name);
        server.Dropped.Add(name);
        return FlowUnit.Default;
      });
  }

  private sealed record ProvisionedBinding<T>(FakeServer Server, string Name) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<T>.Standard;

    public BindingTraits Traits => BindingTraits.Default;

    public string Format => "fake";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) =>
      new ProvisionedStore<T>(Server, Name);
  }

  /// <summary>
  /// <c>Out</c> lives in <c>analytics</c>; <c>Published</c> lives in
  /// <c>public</c> and stages in <c>staging</c>.
  /// </summary>
  public sealed class WarehouseCatalog(string dir, FakeServer server) : CatalogAbstract("Warehouse")
  {
    public IItem<IEnumerable<Row>> In =>
      Declare(
        Item.Of<IEnumerable<Row>>("In").Bind(b => b.Json().AtPath(Path.Combine(dir, "in.json")))
      );

    public IItem<IEnumerable<Row>> Out =>
      Declare(
        Item.Of<IEnumerable<Row>>("Out")
          .Bind(_ => new ProvisionedBinding<IEnumerable<Row>>(server, "analytics"))
      );

    public IItem<IEnumerable<Row>> Published =>
      Declare(
        Item.Of<IEnumerable<Row>>("Published")
          .Staged(_ => new ProvisionedBinding<IEnumerable<Row>>(server, "staging"))
          .Bind(_ => new ProvisionedBinding<IEnumerable<Row>>(server, "public"))
      );
  }

  private string _dir = null!;
  private FakeServer _server = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-provisioning-{Guid.NewGuid():N}");
    Directory.CreateDirectory(_dir);
    File.WriteAllText(Path.Combine(_dir, "in.json"), """[{"Id":"A"},{"Id":"B"}]""");
    _server = new FakeServer();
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
        b.UseCacheStorage(_ =>
          ItemFactory.Singleton.Json<CacheManifest>(
            "flowthru.cache",
            Path.Combine(_dir, "cache.json")
          )
        );
        b.UseRecordedMetadataStorage(_ =>
          ItemFactory.Singleton.Json<RecordedMetadata>("flowthru.metadata", MetadataPath)
        );
      })
      .BuildServiceProvider();

  private async Task<FlowResult> RunAsync(ExecutionOptions? options = null)
  {
    using var sp = Host();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync((string?)null, options ?? ExecutionOptions.Default);
  }

  private JsonObject OwnedNamespaces() =>
    JsonNode.Parse(File.ReadAllText(MetadataPath))!["OwnedNamespaces"]!.AsObject();

  private async Task<T> WithCleaner<T>(Func<NamespaceCleaner, Task<T>> use)
  {
    using var sp = Host();
    return await use(sp.GetRequiredService<NamespaceCleaner>());
  }

  // ── Provisioning ───────────────────────────────────────────────────────

  [Test]
  public async Task ARun_CreatesTheMissingNamespaces_BeforeItsFirstWrite()
  {
    var result = await RunAsync();

    Assert.That(result.IsSuccess, Is.True, result.FirstFailure?.ToString());
    Assert.That(
      _server.Namespaces.Keys,
      Is.EquivalentTo(new[] { "public", "analytics", "staging" })
    );
  }

  [Test]
  public async Task ARun_RecordsTheNamespacesItCreated_WithTheirObjectIds()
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
    Assert.That((string?)owned["fake|staging"]!["Item"], Is.EqualTo("Published.Staging"));
  }

  [Test]
  public async Task ANamespaceThatAlreadyExisted_IsNotRecorded()
  {
    await RunAsync();

    Assert.That(OwnedNamespaces().ContainsKey("fake|public"), Is.False);
  }

  [TestCase(ValidationDepth.Hermetic)]
  [TestCase(ValidationDepth.Shallow)]
  [TestCase(ValidationDepth.Deep)]
  public async Task ADryRun_ProvisionsNothing(ValidationDepth depth)
  {
    await RunAsync(new ExecutionOptions { DryRun = DryRunOption.On, ValidationDepth = depth });

    Assert.That(_server.ProvisionCalls, Is.Zero);
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
  }

  [Test]
  public async Task NormalRuns_NeverDropAnything()
  {
    await RunAsync();
    var ids = new Dictionary<string, long>(_server.Namespaces);

    await RunAsync();
    await RunAsync(new ExecutionOptions { DryRun = DryRunOption.On });

    Assert.That(_server.Dropped, Is.Empty);
    Assert.That(_server.Namespaces, Is.EquivalentTo(ids));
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
  public async Task ThePlan_DropsWhatFlowthruCreated_KeepsTheRest_AndDropsNothing()
  {
    await RunAsync();

    var plan = await WithCleaner(c => c.PlanAsync());

    var byName = plan.Namespaces.ToDictionary(n => n.Namespace.Key, n => n.Action);
    Assert.That(byName["fake|analytics"], Is.EqualTo(CleanAction.Drop));
    Assert.That(byName["fake|staging"], Is.EqualTo(CleanAction.Drop));
    Assert.That(byName["fake|public"], Is.EqualTo(CleanAction.Keep));
    Assert.That(_server.Dropped, Is.Empty, "the plan drops nothing");
    Assert.That(plan.HasProblems, Is.False);
  }

  [Test]
  public async Task Apply_DropsOnlyTheOwnedNamespaces_AndRemovesTheirRecords()
  {
    await RunAsync();

    var applied = await WithCleaner(c => c.ApplyAsync());

    Assert.That(_server.Dropped, Is.EquivalentTo(new[] { "analytics", "staging" }));
    Assert.That(_server.Namespaces.Keys, Is.EquivalentTo(new[] { "public" }));
    Assert.That(OwnedNamespaces(), Is.Empty);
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

    Assert.That(second.Namespaces.Select(n => n.Action), Is.All.EqualTo(CleanAction.Keep));
    Assert.That(result.IsSuccess, Is.True);
    Assert.That(OwnedNamespaces().Select(o => o.Key), Has.Member("fake|analytics"));
  }

  [Test]
  public async Task ANamespaceCreatedAgainOutsideFlowthru_IsRefused_AndNotDropped()
  {
    await RunAsync();
    _server.Namespaces.Remove("staging");
    _server.Create("staging");

    var applied = await WithCleaner(c => c.ApplyAsync());

    var staging = applied.Namespaces.Single(n => n.Namespace.Key == "fake|staging");
    Assert.That(staging.Action, Is.EqualTo(CleanAction.Refuse));
    Assert.That(staging.Reason, Does.Contain("flowthru clean adopt Published.Staging"));
    Assert.That(_server.Namespaces.ContainsKey("staging"), Is.True);
    Assert.That(applied.HasProblems, Is.True);
  }

  [Test]
  public async Task ARecordWhoseNamespaceIsGone_IsForgotten()
  {
    await RunAsync();
    _server.Namespaces.Remove("analytics");

    var plan = await WithCleaner(c => c.PlanAsync());
    await WithCleaner(c => c.ApplyAsync());

    Assert.That(
      plan.Namespaces.Single(n => n.Namespace.Key == "fake|analytics").Action,
      Is.EqualTo(CleanAction.Forget)
    );
    Assert.That(OwnedNamespaces().ContainsKey("fake|analytics"), Is.False);
    Assert.That(_server.Dropped, Does.Not.Contain("analytics"));
  }

  [Test]
  public async Task Adopt_RecordsAnExistingNamespace_SoCleanMayDropIt()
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
      Is.EqualTo(CleanAction.Drop)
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

  // ── The recorded metadata's version 2 ──────────────────────────────────

  [Test]
  public async Task Migrate_UpgradesVersion1_ByAddingAnEmptyOwnershipSection()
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
    Assert.That(
      stored["InvalidItems"]!["Out"]!["Failures"]!["x"],
      Is.Not.Null,
      "the marks carry over"
    );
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
  private readonly ProvisioningAndCleanTests.FakeServer _server = new();

  protected override Task<ISupportsProvisioning> CreateUnprovisioned() =>
    Task.FromResult<ISupportsProvisioning>(
      new ProvisioningAndCleanTests.ProvisionedStore<ProvisioningAndCleanTests.Row>(
        _server,
        $"ns_{Guid.NewGuid():N}"
      )
    );

  protected override Task<bool> RecreateNamespace(ISupportsProvisioning subject)
  {
    var name = subject.Namespace!.Key.Split('|')[^1];
    _server.Namespaces.Remove(name);
    _server.Create(name);
    return Task.FromResult(true);
  }
}
