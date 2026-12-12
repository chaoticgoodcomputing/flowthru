using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.State;
using Flowthru.Step;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Flow;

/// <summary>
/// Write-audit-publish: a step that writes an item declared <c>.Staged()</c>
/// writes its staging item, the staging item's checks audit what landed
/// there, and Core publishes it to the item in a step of its own only when
/// they pass.
/// </summary>
[TestFixture]
[Category("Flow")]
[NonParallelizable]
public class WriteAuditPublishTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  private static readonly Company[] Good = [new("C1", 0.5m), new("C2", 0.25m)];
  private static readonly Company[] Negative = [new("C1", 0.5m), new("C2", -1m)];
  private static readonly Company[] Old = [new("OLD", 0.1m)];

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-wap-{Guid.NewGuid():N}");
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

  private string PathOf(string name) => Path.Combine(_dir, name);

  private string StagingPathOf(string name) => Path.Combine(_dir, ".staging", name);

  private static void WriteJson(string path, IEnumerable<Company> rows)
  {
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(
      path,
      "[" + string.Join(",", rows.Select(r => $"{{\"Id\":\"{r.Id}\",\"Rating\":{r.Rating}}}")) + "]"
    );
  }

  private async Task<FlowResult> RunAsync<TCatalog>(
    Func<TCatalog> catalog,
    Func<TCatalog, BuiltFlow> flow,
    ValidationDepth depth = ValidationDepth.Hermetic
  )
    where TCatalog : CatalogAbstract
  {
    var services = new ServiceCollection();
    services.AddLogging();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => catalog());
      b.RegisterFlow<TCatalog>("main", flow);
      b.UseCacheStorage(c => c.Json().AtPath(PathOf("cache.json")));
      b.UseRecordedMetadataStorage(m => m.Json().AtPath(PathOf("metadata.json")));
    });
    using var sp = services.BuildServiceProvider();
    return await sp.GetRequiredService<IFlowthruService>()
      .RunAsync("main", new ExecutionOptions { ValidationDepth = depth });
  }

  private static IReadOnlyList<PreFlightError> PreFlightErrors(FlowResult result) =>
    result
      .StepResults.OfType<StepResult.Failed>()
      .Select(f => f.Error)
      .OfType<RuntimeError.PreFlightFailed>()
      .Select(e => e.Cause)
      .ToList();

  // ── Derived staging, published in place ─────────────────────────────────

  public sealed class DerivedCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(b => b.Json().AtPath(output))
      );
  }

  private DerivedCatalog Derived() => new(PathOf("companies.json"), PathOf("orders.json"));

  private static BuiltFlow CopyFlow(DerivedCatalog c) =>
    FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Orders)
    );

  [Test]
  public void TheStagingItem_IsLabelledAfterTheItem()
  {
    var catalog = Derived();

    Assert.That(catalog.Orders.Staging().Label, Is.EqualTo("Orders.Staging"));
    Assert.That(catalog.Orders.Staging(), Is.SameAs(catalog.Orders.Staging()));
  }

  [Test]
  public void AStepWritingAStagedItem_IsFollowedByItsPublishStep()
  {
    var catalog = Derived();

    var flow = CopyFlow(catalog);

    var copy = flow.Steps.Single(s => s.Label == "copy");
    var publish = flow.Steps.Single(s => s.Label == "Publish_Orders");
    Assert.That(copy.Outputs.Select(o => o.Label), Is.EqualTo(new[] { "Orders.Staging" }));
    Assert.That(publish.Inputs.Select(i => i.Label), Is.EqualTo(new[] { "Orders.Staging" }));
    Assert.That(publish.Outputs.Select(o => o.Label), Is.EqualTo(new[] { "Orders" }));
  }

  [Test]
  public async Task ADerivedStagingItem_IsPublishedInPlace()
  {
    WriteJson(PathOf("companies.json"), Good);
    WriteJson(PathOf("orders.json"), Old);

    var result = await RunAsync(Derived, CopyFlow);

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("C2"));
    // Published by a rename: the staging file became the item's.
    Assert.That(File.Exists(StagingPathOf("orders.json")), Is.False);
    var publish = (PublishStep)FlowBuilderSteps(Derived(), CopyFlow).Single(s => s is PublishStep);
    var decision = (
      (Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid)publish.Negotiation
    ).Value.Single();
    Assert.That(decision.Rung, Is.EqualTo(PublishRung.InPlace));
  }

  [Test]
  public void TheMetadataContext_RecordsEachPublishRung_WithNoIO()
  {
    // Nothing exists on disk: the rung is negotiated from the bindings alone.
    var context = global::Flowthru.Diagnostics.FlowMetadataContext.Unsliced(CopyFlow(Derived()));

    var decision = context.PublishDecisions.Single();
    Assert.That(decision.StepLabel, Is.EqualTo("Publish_Orders"));
    Assert.That(decision.StagingLabel, Is.EqualTo("Orders.Staging"));
    Assert.That(decision.ItemLabel, Is.EqualTo("Orders"));
    Assert.That(decision.Rung, Is.EqualTo(PublishRung.InPlace));
  }

  [Test]
  public void AFlowThatPublishesNothing_RecordsNoRungs()
  {
    var catalog = Derived();
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("read", (IEnumerable<Company> r) => r.Count(), catalog.Companies, TestCount())
    );

    Assert.That(
      global::Flowthru.Diagnostics.FlowMetadataContext.Unsliced(flow).PublishDecisions,
      Is.Empty
    );
  }

  private static IItem<int> TestCount() =>
    global::Flowthru.Tests.Kits.Catalog.TestItems.Memory<int>("Count");

  private static IReadOnlyList<IStepNode> FlowBuilderSteps<TCatalog>(
    TCatalog catalog,
    Func<TCatalog, BuiltFlow> flow
  ) => flow(catalog).Steps;

  [Test]
  public async Task AFailedAudit_KeepsTheItem_AndTheStagingItemForInspection()
  {
    WriteJson(PathOf("companies.json"), Negative);
    WriteJson(PathOf("orders.json"), Old);

    var result = await RunAsync(Derived, CopyFlow);

    Assert.That(result.IsSuccess, Is.False);
    var failed = result.FirstFailure!;
    Assert.That(failed.StepLabel, Is.EqualTo("copy"));
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Orders.Staging"));
    Assert.That(cause.Timing, Is.EqualTo(CheckAt.AfterWrite));
    // The publish step depends on the writer, so it fails without running.
    var publish = result.StepResults.Single(s => s.StepLabel == "Publish_Orders");
    Assert.That(
      (publish as StepResult.Failed)?.Error,
      Is.InstanceOf<RuntimeError.UpstreamFailed>(),
      () => $"{publish}"
    );
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("OLD"));
    Assert.That(File.ReadAllText(StagingPathOf("orders.json")), Does.Contain("C2"));
  }

  [Test]
  public async Task AStagingItemThatFailedItsAudit_IsRefusedByALaterRun()
  {
    WriteJson(PathOf("companies.json"), Negative);
    await RunAsync(Derived, CopyFlow);

    var result = await RunAsync(
      Derived,
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p =>
            p.AddStep(
              "inspect",
              (IEnumerable<Company> r) => r,
              c.Orders.Staging(),
              c.Companies,
              codeVersion: null
            )
        )
    );

    var failed = result.StepResults.OfType<StepResult.Failed>().Single();
    var cause = (RuntimeError.CheckFailed)((RuntimeError.StepFailed)failed.Error).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Orders.Staging"));
    Assert.That(cause.Detail, Does.Contain("invalid"));
  }

  [Test]
  public async Task AStepThatSavesThroughItsRun_WritesItsStagingItem()
  {
    WriteJson(PathOf("orders.json"), Old);
    var catalog = Derived();
    var step = new SavesTo("save", catalog.Orders, Good);

    var flow = FlowBuilder.CreateFlow("main", p => p.Add(step));
    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(step.Outputs.Select(o => o.Label), Is.EqualTo(new[] { "Orders" }));
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("C2"));
  }

  [Test]
  public async Task OutsideAFlow_SavingTheItem_WritesTheItem()
  {
    var catalog = Derived();

    await catalog.Orders.Save(Good).Run();

    Assert.That(File.Exists(PathOf("orders.json")), Is.True);
    Assert.That(File.Exists(StagingPathOf("orders.json")), Is.False);
  }

  [Test]
  public void ALocalFilesStagingItem_IsInAHiddenDirectoryBesideIt()
  {
    var medium = new LocalMedium("data/orders.csv");

    Assert.That(
      medium.StagingMedium().Path,
      Is.EqualTo(Path.Combine("data", ".staging", "orders.csv"))
    );
    Assert.That(
      new LocalMedium("orders.csv").StagingMedium().Path,
      Is.EqualTo(Path.Combine(".staging", "orders.csv"))
    );
  }

  [Test]
  public async Task AFileMedium_PublishesAnotherFileInPlace_AndDeletes()
  {
    var target = new FileStorageMedium(PathOf("orders.json"));
    var staging = new FileStorageMedium(StagingPathOf("orders.json"));
    WriteJson(StagingPathOf("orders.json"), Good);

    Assert.That(target.CanPublishInPlaceFrom(staging), Is.True);
    Assert.That(target.CanPublishInPlaceFrom(target), Is.False);
    await target.PublishInPlaceFrom(staging).Run();
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("C2"));
    Assert.That(File.Exists(StagingPathOf("orders.json")), Is.False);

    await target.Delete().Run();
    Assert.That(File.Exists(PathOf("orders.json")), Is.False);
  }

  // ── Explicit staging, published by a copy ───────────────────────────────

  public sealed class ExplicitCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .Staged(b => b.Memory())
          .Bind(b => b.Json().AtPath(output))
      );
  }

  [Test]
  public async Task AnExplicitStagingItem_IsPublishedByACopy()
  {
    WriteJson(PathOf("companies.json"), Good);
    var catalog = new ExplicitCatalog(PathOf("companies.json"), PathOf("orders.json"));

    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<Company> r) => r, catalog.Companies, catalog.Orders)
    );
    var publish = (PublishStep)flow.Steps.Single(s => s is PublishStep);
    var result = await flow.RunAsync();

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(
      ((Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid)publish.Negotiation)
        .Value.Single()
        .Rung,
      Is.EqualTo(PublishRung.Copy)
    );
    Assert.That(File.ReadAllText(PathOf("orders.json")), Does.Contain("C2"));
  }

  // ── Declaration errors ──────────────────────────────────────────────────

  [Test]
  public void Staging_OnAnItemWithoutAStagingItem_Throws()
  {
    var catalog = Derived();

    // FT1414 catches this at design time; here, the run-time guard behind it.
#pragma warning disable FT1414
    var ex = Assert.Throws<InvalidOperationException>(() => catalog.Companies.Staging());
#pragma warning restore FT1414

    Assert.That(ex!.Message, Does.Contain(".Staged()"));
  }

  [Test]
  public void StagedDeclaredTwice_Throws()
  {
    Assert.Throws<InvalidOperationException>(
      () => Item.Of<IEnumerable<Company>>("Orders").Staged(b => b.Memory()).Staged(b => b.Memory())
    );
  }

  [Test]
  public void ExplicitStagingAfterBind_Throws()
  {
    // FT1417 reports this at build time; the throw is the backstop for an
    // anchor the analyzer can't follow.
#pragma warning disable FT1417
    Assert.Throws<InvalidOperationException>(
      () =>
        Item.Of<IEnumerable<Company>>("Orders")
          .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("orders.json"))
          .Staged(b => b.Memory())
    );
#pragma warning restore FT1417
  }

  // ── A staged item written through a view ────────────────────────────────

  public sealed class ViewCatalog(string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .ByteAddressable()
          .Staged()
          .Bind(b => b.Json().AtPath(output))
      );
  }

  [Test]
  public void WritingAStagedItemThroughAView_FailsTheBuild()
  {
    var catalog = new ViewCatalog(PathOf("orders.json"));
    var step = new WritesItems("engine", catalog.Orders.InPlace());

    var ex = Assert.Throws<FlowBuildException>(
      () => FlowBuilder.CreateFlow("main", p => p.Add(step))
    );

    Assert.That(ex!.Message, Does.Contain(".Staging().InPlace()"));
  }

  [Test]
  public void WritingAStagingItemsView_GetsAPublishStep()
  {
    var catalog = new ViewCatalog(PathOf("orders.json"));
    var step = new WritesItems("engine", catalog.Orders.Staging().InPlace());

    var flow = FlowBuilder.CreateFlow("main", p => p.Add(step));

    Assert.That(flow.Steps.Select(s => s.Label), Does.Contain("Publish_Orders"));
  }

  [Test]
  public async Task AStagingItem_HasItsItemsInPlaceView_AtTheStagingPlace()
  {
    var catalog = new ViewCatalog(PathOf("orders.json"));

    var located = await catalog.Orders.Staging().InPlace().LocateBytes().Run();

    var location = ((EffResult<ByteLocation>.Success)located).Value;
    Assert.That(((ByteLocation.LocalFile)location).Path, Is.EqualTo(StagingPathOf("orders.json")));
  }

  // ── Multi-output: one publish step, discard on failure ──────────────────

  public sealed class PairCatalog(string input, string a, string b) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(x => x.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Passes =>
      Declare(Item.Of<IEnumerable<Company>>("Passes").Staged().Bind(x => x.Json().AtPath(a)));

    public IItem<IEnumerable<Company>> Fails =>
      Declare(
        Item.Of<IEnumerable<Company>>("Fails")
          .CheckEach(
            condition: c => c.Rating >= 0m,
            label: "rating should not be negative",
            at: CheckAt.AfterWrite
          )
          .Staged()
          .Bind(x => x.Json().AtPath(b))
      );
  }

  private static BuiltFlow SplitFlow(PairCatalog c) =>
    FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep<IEnumerable<Company>, IEnumerable<Company>, IEnumerable<Company>>(
          "split",
          rows => (rows, rows),
          c.Companies,
          (c.Passes, c.Fails)
        )
    );

  private PairCatalog Pair() =>
    new(PathOf("companies.json"), PathOf("passes.json"), PathOf("fails.json"));

  [Test]
  public void AStepWritingTwoStagedItems_GetsOnePublishStepForBoth()
  {
    var flow = SplitFlow(Pair());

    var publish = flow.Steps.OfType<PublishStep>().Single();
    Assert.That(publish.Label, Is.EqualTo("Publish_Passes_Fails"));
    Assert.That(publish.Outputs.Select(o => o.Label), Is.EqualTo(new[] { "Passes", "Fails" }));
  }

  [Test]
  public async Task AFailedAuditOfOneOutput_DiscardsTheOther()
  {
    WriteJson(PathOf("companies.json"), Negative);

    await RunAsync(Pair, SplitFlow);
    var result = await RunAsync(
      Pair,
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p =>
            p.AddStep(
              "inspect",
              (IEnumerable<Company> r) => r,
              c.Passes.Staging(),
              c.Companies,
              codeVersion: null
            )
        )
    );

    Assert.That(File.Exists(PathOf("passes.json")), Is.False);
    var cause = (RuntimeError.CheckFailed)
      (
        (RuntimeError.StepFailed)result.StepResults.OfType<StepResult.Failed>().Single().Error
      ).Cause;
    Assert.That(cause.ItemLabel, Is.EqualTo("Passes.Staging"));
    Assert.That(cause.Detail, Does.Contain("discarded"));
  }

  // ── Pre-flight: no publish rung ─────────────────────────────────────────

  public sealed class AppendingStagingCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Orders =>
      Declare(
        Item.Of<IEnumerable<Company>>("Orders")
          .Staged(_ => new AppendingBinding<IEnumerable<Company>>())
          .Bind(b => b.Json().AtPath(output))
      );
  }

  [TestCase(ValidationDepth.Hermetic)]
  [TestCase(ValidationDepth.Shallow)]
  public async Task AStagingItemThatAppends_FailsPreFlight(ValidationDepth depth)
  {
    WriteJson(PathOf("companies.json"), Good);

    var result = await RunAsync(
      () => new AppendingStagingCatalog(PathOf("companies.json"), PathOf("orders.json")),
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Orders)
        ),
      depth
    );

    var error = PreFlightErrors(result).OfType<PreFlightError.PublishRungUnavailable>().Single();
    Assert.That(error.ItemLabel, Is.EqualTo("Orders"));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(error).DiagnosticCode,
      Is.EqualTo("FT3022")
    );
  }

  // ── Transient items ─────────────────────────────────────────────────────

  public sealed class TransientCatalog(string input, string middle, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Middle =>
      Declare(
        Item.Of<IEnumerable<Company>>("Middle").Transient().Bind(b => b.Json().AtPath(middle))
      );

    public IItem<IEnumerable<Company>> Final =>
      Declare(
        Item.Of<IEnumerable<Company>>("Final")
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
          .Bind(b => b.Json().AtPath(output))
      );
  }

  private TransientCatalog Transient() =>
    new(PathOf("companies.json"), PathOf("middle.json"), PathOf("final.json"));

  private static BuiltFlow TwoSteps(TransientCatalog c) =>
    FlowBuilder.CreateFlow(
      "main",
      p =>
        p.AddStep("first", (IEnumerable<Company> r) => r, c.Companies, c.Middle)
          .AddStep("second", (IEnumerable<Company> r) => r, c.Middle, c.Final)
    );

  [Test]
  public async Task ATransientItem_IsClearedAfterARunThatSucceeds()
  {
    WriteJson(PathOf("companies.json"), Good);

    var result = await RunAsync(Transient, TwoSteps);

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(File.Exists(PathOf("final.json")), Is.True);
    Assert.That(File.Exists(PathOf("middle.json")), Is.False);
  }

  [Test]
  public async Task ATransientItem_IsKeptAfterARunThatFails()
  {
    WriteJson(PathOf("companies.json"), Negative);

    var result = await RunAsync(Transient, TwoSteps);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(File.Exists(PathOf("middle.json")), Is.True);
  }

  public sealed class UndeletableTransientCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .Bind(_ => new AppendingBinding<IEnumerable<Company>>(Good))
      );

    public IItem<IEnumerable<Company>> Middle =>
      Declare(
        Item.Of<IEnumerable<Company>>("Middle").Transient().Bind(_ => new DecliningDeleteStore())
      );
  }

  /// <summary>
  /// A store whose medium half builds a delete, as <c>.Transient()</c>
  /// requires, but whose delete declines here: pre-flight's backstop.
  /// </summary>
  private sealed record DecliningDeleteStore
    : StoreBinding<IEnumerable<Company>, DecliningDeleteStore>,
      IWritableFormat,
      IWritableMedium,
      IDeletableBinding
  {
    protected override DecliningDeleteStore Self => this;

    public override string Format => "declining";

    public override IReadOnlyDictionary<string, string> Values { get; } =
      new Dictionary<string, string>();

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override DecliningDeleteStore WithValues(IReadOnlyDictionary<string, string> values) =>
      this;

    public override IStorageAdapter<IEnumerable<Company>> CreateAdapter(BindingContext context) =>
      new MemoryStorageAdapter<IEnumerable<Company>>();

    public ISupportsDelete CreateDelete(BindingContext context) => new Declining();

    private sealed class Declining : ISupportsDelete
    {
      public bool CanDelete => false;

      public FlowIO<FlowUnit> Delete() => FlowIO.Pure(FlowUnit.Default);
    }
  }

  [Test]
  public async Task ATransientItemThatCantBeDeleted_FailsPreFlight()
  {
    var result = await RunAsync(
      () => new UndeletableTransientCatalog(),
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p => p.AddStep("first", (IEnumerable<Company> r) => r, c.Companies, c.Middle)
        )
    );

    var error = PreFlightErrors(result).OfType<PreFlightError.TransientItemUndeletable>().Single();
    Assert.That(error.ItemLabel, Is.EqualTo("Middle"));
    Assert.That(
      Flowthru.Diagnostics.PreFlightErrorClassifier.Classify(error).DiagnosticCode,
      Is.EqualTo("FT3023")
    );
  }

  // ── Leftover staging at depth None ──────────────────────────────────────

  [Test]
  public async Task ARunWithValidationOff_StillClearsLeftoverStaging()
  {
    WriteJson(PathOf("companies.json"), Good);
    var catalog = () => new PlainCatalog(PathOf("companies.json"), PathOf("copy.json"));
    var pattern = StagedNames.FilePattern(PathOf("copy.json"));
    var leftover = Path.Combine(_dir, pattern.Replace("*", "0123"));
    File.WriteAllText(leftover, "[]");
    File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow - TimeSpan.FromHours(1));

    var result = await RunAsync(
      catalog,
      c =>
        FlowBuilder.CreateFlow(
          "main",
          p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
        ),
      ValidationDepth.None
    );

    Assert.That(result.IsSuccess, Is.True, string.Join("; ", result.StepResults));
    Assert.That(File.Exists(leftover), Is.False);
  }

  public sealed class PlainCatalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(Item.Of<IEnumerable<Company>>("Companies").Bind(b => b.Json().AtPath(input)));

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  // ── Helpers ─────────────────────────────────────────────────────────────

  /// <summary>A step that only declares what it writes.</summary>
  private sealed class WritesItems(string label, params IItem[] outputs) : IStepNode
  {
    public string FlowLabel => string.Empty;

    public void OnAddedToFlow(string flowLabel) { }

    public string? CodeVersion => null;

    public Flowthru.Caching.StepUncacheableReason? DeclaredUncacheableReason => null;

    public string? DeclaredCacheIdentity => null;

    public string? SourceLanguage => null;

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public string Label { get; } = label;

    public NodeTraits Traits { get; } = new();

    public IReadOnlyList<IItem> Inputs { get; } = [];

    public IReadOnlyList<IItem> Outputs { get; } = outputs;

    public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<FlowUnit> Execute(StepRun run) => FlowIO.Pure(FlowUnit.Default);
  }

  /// <summary>A hand-written step that saves through its run, as a Python step does.</summary>
  private sealed class SavesTo(string label, IItem<IEnumerable<Company>> item, Company[] rows)
    : IStepNode
  {
    public string FlowLabel => string.Empty;

    public void OnAddedToFlow(string flowLabel) { }

    public string? CodeVersion => null;

    public Flowthru.Caching.StepUncacheableReason? DeclaredUncacheableReason => null;

    public string? DeclaredCacheIdentity => null;

    public string? SourceLanguage => null;

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public string Label { get; } = label;

    public NodeTraits Traits { get; } = new();

    public IReadOnlyList<IItem> Inputs { get; } = [];

    public IReadOnlyList<IItem> Outputs { get; } = [item];

    public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

    public FlowIO<FlowUnit> Execute(StepRun run) =>
      Flowthru.Step.StepOutputs.Save(run, Flowthru.Step.StepOutputs.Of(item, rows));
  }

  /// <summary>An in-memory binding that appends, and can't delete what it holds.</summary>
  private sealed record AppendingBinding<T>(T? Seed = default) : IBinding<T>
    where T : notnull
  {
    public IReadOnlyList<Flowthru.Data.Quality.ResourceCheck> ResourceChecks => [];

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public Flowthru.Data.Quality.StructuralChecks<T> StructuralChecks =>
      Flowthru.Data.Quality.StructuralChecks<T>.Standard;

    public string Format => "appending";

    public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>();

    public BindingTraits Traits => BindingTraits.Default with { WriteMode = WriteMode.Append };

    public IReadOnlyList<string> AcceptedKeys => [];

    public IBinding<T> WithValues(IReadOnlyDictionary<string, string> values) => this;

    public IStorageAdapter<T> CreateAdapter(BindingContext context) => new Store(Seed);

    private sealed class Store(T? seed) : IStorageAdapter<T>
    {
      private T? _value = seed;

      public StorageTraits Traits { get; } = new();

      public FlowIO<T> Load() => FlowIO.Lift(() => _value!);

      public FlowIO<FlowUnit> Save(T data) =>
        FlowIO.Lift(() =>
        {
          _value = data;
          return FlowUnit.Default;
        });

      public FlowIO<bool> Exists() => FlowIO.Pure(_value is not null);

      public FlowIO<ValidationResult> ProbeSample(int sampleSize) =>
        FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeAllRows() => FlowIO.Pure(ValidationResult.Success());

      public FlowIO<ValidationResult> ProbeWriteTarget() => FlowIO.Pure(ValidationResult.Success());
    }
  }
}
