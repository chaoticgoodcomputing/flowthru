using System.Runtime.CompilerServices;
using Flowthru.Data.Quality;
using Flowthru.Flow;
using Flowthru.Hosting;
using Flowthru.Prelude;
using Flowthru.Validation.PreFlight;
using Microsoft.Extensions.DependencyInjection;

namespace Flowthru.Tests.Kits.Hosting;

/// <summary>
/// Laws every <see cref="IFlowthruService"/> must satisfy. Core implements
/// the service; a host that decorates it (to time runs, add telemetry,
/// gate them) must keep these, because hosts and the CLI rely on them: the
/// registered flows are listed in order, a run runs the requested slice and
/// reports pre-flight failures as a result, validation and checks report
/// what they find without running a step.
/// </summary>
/// <remarks>
/// A subclass builds a host from a builder callback
/// (<see cref="FlowthruHostKit.CreateHost"/>), and a decorator's subclass
/// overrides <see cref="FlowthruHostKit.ServiceOf"/> to wrap the host's
/// service.
/// </remarks>
[LawsFor(typeof(IFlowthruService))]
public abstract class IFlowthruServiceLaws : FlowthruHostKit
{
  // ── Registered flows ──────────────────────────────────────────────────

  /// <summary><see cref="IFlowthruService.RegisteredFlowLabels"/> lists every flow, in registration order.</summary>
  [Test]
  public void RegisteredFlowLabelsListsEveryFlowInOrderLaw()
  {
    var service = Service(b =>
    {
      b.RegisterFlow("second", () => AddOne("second", Stored("b-in", 1), Empty("b-out")));
      b.RegisterFlow("first", () => AddOne("first", Stored("a-in", 1), Empty("a-out")));
    });

    Assert.That(service.RegisteredFlowLabels, Is.EqualTo(new[] { "second", "first" }));
  }

  // ── Runs ──────────────────────────────────────────────────────────────

  /// <summary>Running a flow by label runs its steps and succeeds.</summary>
  [Test]
  public async Task RunningAFlowRunsItsStepsLaw()
  {
    var output = Empty("out");
    var service = Service(b =>
      b.RegisterFlow("main", () => AddOne("main", Stored("in", 41), output))
    );

    var result = await service.RunAsync("main");

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That(await ValueOf(output), Is.EqualTo(42));
  }

  /// <summary>Running with no label runs every registered flow's steps.</summary>
  [Test]
  public async Task RunningWithNoLabelRunsEveryFlowLaw()
  {
    var (a, b) = (Empty("a-out"), Empty("b-out"));
    var service = Service(builder =>
    {
      builder.RegisterFlow("a", () => AddOne("a", Stored("a-in", 1), a));
      builder.RegisterFlow("b", () => AddOne("b", Stored("b-in", 10), b));
    });

    var result = await service.RunAsync();

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That(await ValueOf(a), Is.EqualTo(2));
    Assert.That(await ValueOf(b), Is.EqualTo(11));
  }

  /// <summary>Running one flow's label runs only the steps that flow needs.</summary>
  [Test]
  public async Task RunningAFlowRunsOnlyItsSliceLaw()
  {
    var (aRuns, bRuns) = (new StrongBox<int>(), new StrongBox<int>());
    var service = Service(builder =>
    {
      builder.RegisterFlow("a", () => AddOne("a", Stored("a-in", 1), Empty("a-out"), aRuns));
      builder.RegisterFlow("b", () => AddOne("b", Stored("b-in", 1), Empty("b-out"), bRuns));
    });

    await service.RunAsync("a");

    Assert.That((aRuns.Value, bRuns.Value), Is.EqualTo((1, 0)));
  }

  /// <summary>A slice strategy runs the steps it selects and no others.</summary>
  [Test]
  public async Task RunningASliceStrategyRunsOnlyTheSelectedStepsLaw()
  {
    var (aRuns, bRuns) = (new StrongBox<int>(), new StrongBox<int>());
    var service = Service(builder =>
    {
      builder.RegisterFlow("a", () => AddOne("a", Stored("a-in", 1), Empty("a-out"), aRuns));
      builder.RegisterFlow("b", () => AddOne("b", Stored("b-in", 1), Empty("b-out"), bRuns));
    });

    var result = await service.RunAsync(FlowSliceStrategy.OnlySteps("b-add-one"));

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That((aRuns.Value, bRuns.Value), Is.EqualTo((0, 1)));
  }

  /// <summary>
  /// A label no flow is registered under is refused before anything runs:
  /// pre-flight fails (FT3016), naming the registered flows.
  /// </summary>
  [Test]
  public async Task AnUnknownFlowIsRefusedLaw()
  {
    var runs = new StrongBox<int>();
    var service = Service(b =>
      b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out"), runs))
    );

    var refused = await service.RunAsync("nope");

    Assert.That(refused.PreFlightFailed, Is.True);
    var failure = refused.StepResults.OfType<StepResult.Failed>().Single();
    Assert.That(failure.Error.Message, Does.Contain("main"));
    Assert.That(runs.Value, Is.Zero);
  }

  /// <summary>
  /// A failed pre-flight is a result, not an exception: the run reports
  /// <see cref="FlowResult.PreFlightFailed"/>, a failed entry names the hook,
  /// and no step runs.
  /// </summary>
  [Test]
  public async Task APreFlightFailureIsAResultLaw()
  {
    var runs = new StrongBox<int>();
    var service = Service(b =>
    {
      b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out"), runs));
      b.RegisterValidationHook("kit-hook", Fails("kit-hook"));
    });

    var result = await service.RunAsync("main");

    Assert.That(result.PreFlightFailed, Is.True);
    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.FirstFailure?.StepLabel, Does.Contain("kit-hook"));
    Assert.That(runs.Value, Is.Zero);
  }

  /// <summary>A cancelled run runs no step and still returns a result.</summary>
  [Test]
  public async Task ACancelledRunRunsNoStepLaw()
  {
    var runs = new StrongBox<int>();
    var service = Service(b =>
      b.RegisterFlow("main", () => AddOne("main", Stored("in", 1), Empty("out"), runs))
    );
    using var cancelled = new CancellationTokenSource();
    await cancelled.CancelAsync();

    try
    {
      var result = await service.RunAsync("main", cancellationToken: cancelled.Token);
      Assert.That(result.IsSuccess, Is.False);
    }
    catch (OperationCanceledException)
    {
      // Observing the token by throwing is allowed too.
    }

    Assert.That(runs.Value, Is.Zero);
  }

  // ── Registration validation ───────────────────────────────────────────

  /// <summary>With every hook passing, validation is valid.</summary>
  [Test]
  public async Task ValidationPassesWhenEveryHookPassesLaw()
  {
    var service = Service(b => b.RegisterValidationHook("kit-hook", Passes));

    var outcome = await service.ValidateRegistrationAsync();

    Assert.That(outcome, Is.InstanceOf<Validated<PreFlightError, FlowUnit>.Valid>());
  }

  /// <summary>A failing hook makes validation invalid, attributed to that hook.</summary>
  [Test]
  public async Task ValidationReportsAFailingHookLaw()
  {
    var service = Service(b =>
    {
      b.RegisterValidationHook("passing", Passes);
      b.RegisterValidationHook("failing", Fails("failing"));
    });

    var outcome = await service.ValidateRegistrationAsync();

    Assert.That(outcome, Is.InstanceOf<Validated<PreFlightError, FlowUnit>.Invalid>());
    var errors = ((Validated<PreFlightError, FlowUnit>.Invalid)outcome).Errors;
    Assert.That(
      errors.OfType<PreFlightError.RegistrationCheckFailed>().Select(e => e.HookId),
      Is.EqualTo(new[] { "failing" })
    );
  }

  /// <summary>A hook whose minimum depth is above the requested depth doesn't run.</summary>
  [Test]
  public async Task ValidationSkipsHooksAboveTheDepthLaw()
  {
    var service = Service(b =>
      b.RegisterValidationHook("shallow", Fails("shallow"), ValidationDepth.Shallow)
    );

    var outcome = await service.ValidateRegistrationAsync(ValidationDepth.Hermetic);

    Assert.That(outcome, Is.InstanceOf<Validated<PreFlightError, FlowUnit>.Valid>());
  }

  // ── Checks ────────────────────────────────────────────────────────────

  /// <summary>
  /// <see cref="IFlowthruService.ResolveCheckTimings"/> lists every declared
  /// check of the registered flows' items, and runs no step.
  /// </summary>
  [Test]
  public void ResolvingCheckTimingsListsTheDeclaredChecksLaw()
  {
    var runs = new StrongBox<int>();
    var service = Service(CheckedFlow(runs));

    var rows = service.ResolveCheckTimings();

    Assert.That(
      rows.Select(r => (r.ItemLabel, r.CheckLabel)),
      Does.Contain(("Value", KitCatalog.NonNegative))
    );
    Assert.That(runs.Value, Is.Zero);
  }

  /// <summary>
  /// <see cref="IFlowthruService.CheckAsync"/> judges what's stored with the
  /// items' <c>OnDemand</c> checks, reports a failure, and runs no step.
  /// </summary>
  [Test]
  public async Task CheckingJudgesTheStoredDataLaw()
  {
    var runs = new StrongBox<int>();
    var host = Host(CheckedFlow(runs));
    await Ok(host.GetRequiredService<KitCatalog>().Value.Save(new Reading(-1)));

    var report = await ServiceOf(host).CheckAsync();

    Assert.That(report.HasErrors, Is.True);
    Assert.That(
      report.Items.Single(i => i.ItemLabel == "Value").Failed(KitCatalog.NonNegative),
      Is.True
    );
    Assert.That(runs.Value, Is.Zero);
  }

  /// <summary>Stored data that passes its checks gives a report without errors.</summary>
  [Test]
  public async Task CheckingPassesGoodStoredDataLaw()
  {
    var host = Host(CheckedFlow(new StrongBox<int>()));
    await Ok(host.GetRequiredService<KitCatalog>().Value.Save(new Reading(1)));

    var report = await ServiceOf(host).CheckAsync();

    Assert.That(report.HasErrors, Is.False);
  }

  /// <summary>An item asked for by a label no flow uses is listed as unknown.</summary>
  [Test]
  public async Task CheckingAnUnknownItemListsItLaw()
  {
    var host = Host(CheckedFlow(new StrongBox<int>()));
    await Ok(host.GetRequiredService<KitCatalog>().Value.Save(new Reading(1)));

    var report = await ServiceOf(host).CheckAsync(items: ["NoSuchItem"]);

    Assert.That(report.UnknownItems, Is.EqualTo(new[] { "NoSuchItem" }));
  }

  private Action<IFlowthruBuilder> CheckedFlow(StrongBox<int> runs) =>
    b =>
    {
      b.RegisterCatalog(_ => new KitCatalog(Scratch));
      b.RegisterFlow<KitCatalog>(
        "checked",
        c =>
          FlowBuilder.CreateFlow(
            "checked",
            p =>
              p.AddStep<Reading, Reading>(
                "copy",
                r =>
                {
                  Interlocked.Increment(ref runs.Value);
                  return r;
                },
                c.Value,
                c.Next
              )
          )
      );
    };
}
