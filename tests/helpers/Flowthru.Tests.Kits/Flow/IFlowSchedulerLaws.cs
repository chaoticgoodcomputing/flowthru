using System.Collections.Concurrent;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;

namespace Flowthru.Tests.Kits.Flow;

/// <summary>
/// Laws every <see cref="IFlowScheduler"/> must satisfy: it runs every step
/// of the flow once, after the steps that produce its inputs; it reports
/// every step's outcome in the <see cref="FlowResult"/> and never throws for
/// a step's failure; a step whose input wasn't produced doesn't run; it
/// honors <see cref="ExecutionOptions.StopOnFirstError"/>,
/// <see cref="ExecutionOptions.DryRun"/> and cancellation; and one instance
/// runs many flows.
/// </summary>
/// <remarks>
/// The laws build their flows over in-memory items and run them at
/// <see cref="Parallelisms"/>; a scheduler that ignores
/// <see cref="ExecutionOptions.Parallelism"/> still has to keep them.
/// </remarks>
[LawsFor(typeof(IFlowScheduler))]
public abstract class IFlowSchedulerLaws
{
  /// <summary>A fresh scheduler.</summary>
  protected abstract IFlowScheduler CreateScheduler();

  /// <summary>The parallelisms the ordering laws run at.</summary>
  protected static IEnumerable<int> Parallelisms => [1, 4];

  private readonly ConcurrentQueue<string> _ran = new();

  private string[] Ran => [.. _ran];

  [SetUp]
  public void ForgetRuns() => _ran.Clear();

  // ── Ordering ──────────────────────────────────────────────────────────

  /// <summary>
  /// On a diamond, every step runs exactly once, after the steps that
  /// produce its inputs, and the result is the one the graph computes.
  /// </summary>
  [TestCaseSource(nameof(Parallelisms))]
  public async Task EveryStepRunsOnceAfterItsInputsLaw(int parallelism)
  {
    var (flow, joined) = Diamond();

    var result = await CreateScheduler()
      .ExecuteAsync(flow, ExecutionOptions.Default with { Parallelism = parallelism });

    Assert.That(result.IsSuccess, Is.True, () => $"{result.FirstFailure}");
    Assert.That(Ran, Is.EquivalentTo(new[] { "source", "left", "right", "join" }));
    Assert.That(Array.IndexOf(Ran, "source"), Is.LessThan(Array.IndexOf(Ran, "left")));
    Assert.That(Array.IndexOf(Ran, "source"), Is.LessThan(Array.IndexOf(Ran, "right")));
    Assert.That(Array.IndexOf(Ran, "join"), Is.EqualTo(3));
    Assert.That(await Value(joined), Is.EqualTo((1 + 1) + (1 * 10)));
  }

  /// <summary>The result has one entry per step, labelled by the step.</summary>
  [Test]
  public async Task TheResultReportsEveryStepLaw()
  {
    var (flow, _) = Diamond();

    var result = await CreateScheduler().ExecuteAsync(flow, ExecutionOptions.Default);

    Assert.That(
      result.StepResults.Select(r => r.StepLabel),
      Is.EquivalentTo(new[] { "source", "left", "right", "join" })
    );
    Assert.That(result.StepResults, Is.All.InstanceOf<StepResult.Succeeded>());
  }

  /// <summary>A flow with no steps succeeds with no step results.</summary>
  [Test]
  public async Task AnEmptyFlowSucceedsLaw()
  {
    var result = await CreateScheduler()
      .ExecuteAsync(FlowBuilder.CreateFlow("empty", _ => { }), ExecutionOptions.Default);

    Assert.That(result.IsSuccess, Is.True);
    Assert.That(result.StepResults, Is.Empty);
  }

  /// <summary>One scheduler instance runs many flows, each from a clean slate.</summary>
  [Test]
  public async Task OneSchedulerRunsManyFlowsLaw()
  {
    var scheduler = CreateScheduler();

    var first = await scheduler.ExecuteAsync(Diamond().Flow, ExecutionOptions.Default);
    var second = await scheduler.ExecuteAsync(Diamond().Flow, ExecutionOptions.Default);

    Assert.That(first.IsSuccess && second.IsSuccess, Is.True);
    Assert.That(Ran, Has.Length.EqualTo(8));
  }

  // ── Failures ──────────────────────────────────────────────────────────

  /// <summary>
  /// A step that fails is reported as <see cref="StepResult.Failed"/> under
  /// its label; the scheduler doesn't throw.
  /// </summary>
  [Test]
  public async Task AFailingStepIsAResultLaw()
  {
    var flow = FailingChain(staleDownstreamInput: false);

    var result = await CreateScheduler().ExecuteAsync(flow, ExecutionOptions.Default);

    Assert.That(result.IsSuccess, Is.False);
    Assert.That(result.FirstFailure?.StepLabel, Is.EqualTo("fails"));
  }

  /// <summary>
  /// Under <see cref="ExecutionOptions.StopOnFirstError"/>, nothing starts
  /// after a failure: the steps not run are reported, none as succeeded.
  /// </summary>
  [Test]
  public async Task StopOnFirstErrorStartsNothingAfterAFailureLaw()
  {
    var flow = FailingChain(staleDownstreamInput: true);

    var result = await CreateScheduler()
      .ExecuteAsync(flow, ExecutionOptions.Default with { StopOnFirstError = true });

    Assert.That(Ran, Does.Not.Contain("downstream"));
    Assert.That(
      result.StepResults.Single(r => r.StepLabel == "downstream"),
      Is.Not.InstanceOf<StepResult.Succeeded>()
    );
  }

  /// <summary>
  /// Without <see cref="ExecutionOptions.StopOnFirstError"/>, steps that
  /// don't depend on the failure still run, and a step downstream of it
  /// doesn't: not even over a value an earlier run left in its input.
  /// </summary>
  [Test]
  public async Task WithoutStopOnFirstErrorOnlyIndependentStepsRunLaw()
  {
    var flow = FailingChain(staleDownstreamInput: true);

    var result = await CreateScheduler()
      .ExecuteAsync(flow, ExecutionOptions.Default with { StopOnFirstError = false });

    Assert.That(Ran, Does.Contain("independent"));
    Assert.That(Ran, Does.Not.Contain("downstream"));
    Assert.That(
      result.StepResults.Single(r => r.StepLabel == "independent"),
      Is.InstanceOf<StepResult.Succeeded>()
    );
    Assert.That(
      result.StepResults.Single(r => r.StepLabel == "downstream"),
      Is.Not.InstanceOf<StepResult.Succeeded>()
    );
  }

  // ── Options and cancellation ──────────────────────────────────────────

  /// <summary>A dry run runs no step and reports each as skipped.</summary>
  [Test]
  public async Task ADryRunRunsNoStepLaw()
  {
    var (flow, _) = Diamond();

    var result = await CreateScheduler()
      .ExecuteAsync(flow, ExecutionOptions.Default with { DryRun = DryRunOption.On });

    Assert.That(Ran, Is.Empty);
    Assert.That(result.StepResults, Has.Count.EqualTo(4));
    Assert.That(result.StepResults, Is.All.InstanceOf<StepResult.Skipped>());
  }

  /// <summary>
  /// A run whose token is already cancelled runs no step and reports no
  /// step as succeeded; it may report the cancellation or throw
  /// <see cref="OperationCanceledException"/>.
  /// </summary>
  [Test]
  public async Task ACancelledRunRunsNoStepLaw()
  {
    var (flow, _) = Diamond();
    using var cancelled = new CancellationTokenSource();
    await cancelled.CancelAsync();

    try
    {
      var result = await CreateScheduler()
        .ExecuteAsync(flow, ExecutionOptions.Default, cancelled.Token);
      Assert.That(result.IsSuccess, Is.False);
      Assert.That(result.StepResults, Has.None.InstanceOf<StepResult.Succeeded>());
    }
    catch (OperationCanceledException)
    {
      // Observing the token by throwing is allowed too.
    }

    Assert.That(Ran, Is.Empty);
  }

  // ── Flows ─────────────────────────────────────────────────────────────

  private (BuiltFlow Flow, IItem<int> Joined) Diamond()
  {
    var seed = Stored("seed", 1);
    var (source, left, right, joined) = (
      Item("source"),
      Item("left"),
      Item("right"),
      Item("joined")
    );
    var flow = FlowBuilder.CreateFlow(
      "diamond",
      p =>
        p.AddStep<int, int>("source", x => Mark("source", x), seed, source)
          .AddStep<int, int>("left", x => Mark("left", x + 1), source, left)
          .AddStep<int, int>("right", x => Mark("right", x * 10), source, right)
          .AddStep<int, int>(
            "join",
            (IEnumerable<int> xs) => Mark("join", xs.Sum()),
            [left, right],
            joined
          )
    );
    return (flow, joined);
  }

  /// <summary>
  /// <c>fails</c> → <c>downstream</c>, beside an <c>independent</c> step.
  /// With <paramref name="staleDownstreamInput"/>, <c>downstream</c>'s input
  /// already holds a value, as if an earlier run had written it.
  /// </summary>
  private BuiltFlow FailingChain(bool staleDownstreamInput)
  {
    var failed = staleDownstreamInput ? Stored("failed", 7) : Item("failed");
    return FlowBuilder.CreateFlow(
      "failing",
      p =>
        p.AddStep<int, int>("fails", x => Mark("fails", x) / 0, Stored("fails-in", 1), failed)
          .AddStep<int, int>("downstream", x => Mark("downstream", x), failed, Item("after"))
          .AddStep<int, int>(
            "independent",
            x => Mark("independent", x),
            Stored("independent-in", 1),
            Item("independent-out")
          )
    );
  }

  private int Mark(string label, int value)
  {
    _ran.Enqueue(label);
    return value;
  }

  private static IItem<int> Item(string label) => TestItems.Memory<int>(label);

  private static IItem<int> Stored(string label, int value)
  {
    var item = Item(label);
    var saved = item.Save(value).Run().GetAwaiter().GetResult();
    Assert.That(saved, Is.InstanceOf<EffResult<FlowUnit>.Success>());
    return item;
  }

  private static async Task<int> Value(IItem<int> item) =>
    await item.Load().Run() switch
    {
      EffResult<int>.Success ok => ok.Value,
      EffResult<int>.Failure failure => throw new AssertionException(
        $"Could not load {item.Label}: {failure.Error}"
      ),
      _ => throw new InvalidOperationException("Unreachable: EffResult is a closed sum"),
    };
}
