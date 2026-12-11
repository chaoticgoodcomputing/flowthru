using Flowthru.Core.Tests.Catalog;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Schema;
using Flowthru.Diagnostics;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Core.Tests.Hosting;

/// <summary>
/// A run that fails pre-flight still reports itself: post-run metadata (the
/// JSON run file among it) receives the pre-flight errors and the check
/// results pre-flight recorded, so a failed run leaves the same trail as one
/// that failed in a step.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PreFlightFailureMetadataTests
{
  public sealed record Company(string Id, decimal Rating) : IStructuredSerializable;

  public sealed class Catalog(string input, string output) : CatalogAbstract
  {
    public IItem<IEnumerable<Company>> Companies =>
      Declare(
        Item.Of<IEnumerable<Company>>("Companies")
          .CheckEach(condition: c => c.Rating >= 0m, label: "rating should not be negative")
          .Bind(b => b.Json().AtPath(input))
      );

    public IItem<IEnumerable<Company>> Copy =>
      Declare(Item.Of<IEnumerable<Company>>("Copy").Bind(b => b.Json().AtPath(output)));
  }

  private sealed class CapturingPostRunProvider : IPostRunMetadataProvider
  {
    public List<FlowRunMetadataContext> Received { get; } = [];

    public string ProviderId => "test.capture";

    public FlowIO<FlowUnit> Emit(FlowRunMetadataContext ctx) =>
      FlowIO.Lift(() =>
      {
        Received.Add(ctx);
        return FlowUnit.Default;
      });
  }

  private sealed class CapturingPreRunProvider : IMetadataProvider
  {
    public List<FlowMetadataContext> Received { get; } = [];

    public string ProviderId => "test.capture.pre";

    public FlowIO<FlowUnit> Emit(FlowMetadataContext ctx) =>
      FlowIO.Lift(() =>
      {
        Received.Add(ctx);
        return FlowUnit.Default;
      });
  }

  private string _dir = null!;

  [SetUp]
  public void SetUp()
  {
    _dir = Path.Combine(Path.GetTempPath(), $"flowthru-preflight-meta-{Guid.NewGuid():N}");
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

  [Test]
  public async Task AFailedPreFlight_StillEmitsPostRunMetadata_WithItsErrorsAndCheckResults()
  {
    var input = Path.Combine(_dir, "companies.json");
    File.WriteAllText(input, """[{"Id":"C1","Rating":-1}]""");
    var capture = new CapturingPostRunProvider();
    var preRun = new CapturingPreRunProvider();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog(_ => new Catalog(input, Path.Combine(_dir, "copy.json")));
      b.RegisterFlow<Catalog>(
        "main",
        c =>
          FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep("copy", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
          )
      );
      b.ConfigureMetadata(m => m.AddProvider(capture).AddProvider(preRun));
    });
    using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.HasFailures, Is.True);
    Assert.That(
      preRun.Received.Select(c => c.EffectiveFlow.Steps.Select(s => s.Label).Single()),
      Is.EqualTo(new[] { "copy" }),
      "pre-run metadata shows the flow that would have run"
    );
    Assert.That(
      result.StepResults.OfType<StepResult.Failed>().Select(f => f.Error),
      Has.Some.InstanceOf<RuntimeError.PreFlightFailed>()
    );
    Assert.That(capture.Received, Has.Count.EqualTo(1), "post-run metadata is emitted once");
    var emitted = capture.Received[0];
    Assert.That(emitted.Result.StepResults, Is.EqualTo(result.StepResults));
    var companies = emitted.Static.CheckReports.Single(r => r.ItemLabel == "Companies");
    Assert.That(
      companies.Results.Single(r => r.Label == "rating should not be negative").Outcome,
      Is.EqualTo(CheckOutcome.Failed)
    );
    Assert.That(emitted.Result.CheckReports, Is.EqualTo(emitted.Static.CheckReports));
    Assert.That(File.Exists(Path.Combine(_dir, "copy.json")), Is.False, "no step ran");
    Assert.That(emitted.Result.PreFlightFailed, Is.True);
  }

  [Test]
  public async Task AnUnknownEnvironment_StillEmitsPostRunMetadata_WithoutBuildingAFlow()
  {
    var flowBuilt = false;
    var capture = new CapturingPostRunProvider();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      b.RegisterCatalog<BindPerEnvironmentTests.StageCatalog>().SelectEnvironment("Prod");
      b.RegisterFlow<BindPerEnvironmentTests.StageCatalog>(
        "main",
        c =>
        {
          flowBuilt = true;
          return FlowBuilder.CreateFlow(
            "main",
            p => p.AddStep<int, int>("double", x => x * 2, c.Seed, c.Result)
          );
        }
      );
      b.ConfigureMetadata(m => m.AddProvider(capture));
    });
    await using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>().RunAsync();

    Assert.That(result.HasFailures, Is.True);
    Assert.That(capture.Received, Has.Count.EqualTo(1), "post-run metadata is emitted once");
    var emitted = capture.Received[0];
    Assert.That(emitted.Result.StepResults, Is.EqualTo(result.StepResults));
    Assert.That(emitted.Result.PreFlightFailed, Is.True);
    Assert.That(emitted.Static.MergedFlow.Steps, Is.Empty);
    Assert.That(flowBuilt, Is.False, "the environment is still validated before flows are built");
  }

  [Test]
  public async Task AnInvalidMergedFlow_StillEmitsPostRunMetadata()
  {
    var capture = new CapturingPostRunProvider();
    var services = new ServiceCollection();
    services.AddFlowthru(b =>
    {
      var input = Path.Combine(_dir, "companies.json");
      b.RegisterCatalog(_ => new Catalog(input, Path.Combine(_dir, "copy.json")));
      // Two flows produce Copy: a duplicate producer, un-runnable at any depth.
      foreach (var label in new[] { "first", "second" })
        b.RegisterFlow<Catalog>(
          label,
          c =>
            FlowBuilder.CreateFlow(
              label,
              p => p.AddStep($"copy-{label}", (IEnumerable<Company> r) => r, c.Companies, c.Copy)
            )
        );
      b.ConfigureMetadata(m => m.AddProvider(capture));
    });
    using var sp = services.BuildServiceProvider();

    var result = await sp.GetRequiredService<IFlowthruService>()
      .RunAsync(options: new ExecutionOptions { ValidationDepth = ValidationDepth.None });

    Assert.That(
      result.StepResults.OfType<StepResult.Failed>().Select(f => f.StepLabel),
      Has.Some.StartWith("preflight:dag:")
    );
    Assert.That(capture.Received, Has.Count.EqualTo(1), "post-run metadata is emitted once");
    Assert.That(capture.Received[0].Result.PreFlightFailed, Is.True);
  }
}
