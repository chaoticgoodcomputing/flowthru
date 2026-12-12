using Flowthru.Caching;
using Flowthru.Flow;
using Flowthru.State;
using Flowthru.Step;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flowthru.Core.Tests.Flow;

/// <summary>Run states for tests that work against a check cache or marks without a host.</summary>
internal static class TestRuns
{
  /// <summary>
  /// A run holding <paramref name="checks"/> and <paramref name="marks"/>,
  /// writing <paramref name="written"/>, under no state lock.
  /// </summary>
  public static RunState With(
    CheckCache? checks = null,
    MarkLedger? marks = null,
    IEnumerable<string>? written = null
  ) =>
    new(
      written ?? [],
      checks,
      marks,
      StateWriteLock.Unlocked,
      TimeProvider.System,
      NullLogger.Instance
    );

  /// <summary><see cref="With"/>, writing what <paramref name="flow"/>'s steps write.</summary>
  public static RunState For(BuiltFlow flow, CheckCache? checks = null, MarkLedger? marks = null) =>
    With(checks, marks, flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)));

  /// <summary>One step of <see cref="With"/>.</summary>
  public static StepRun Step(
    IStepNode step,
    CheckCache? checks = null,
    MarkLedger? marks = null
  ) => With(checks, marks, step.Outputs.Select(o => o.Label)).For(step);

  /// <summary>
  /// Run <paramref name="flow"/> with the default scheduler against
  /// <paramref name="checks"/> and <paramref name="marks"/>.
  /// </summary>
  public static Task<FlowResult> RunWith(
    this BuiltFlow flow,
    CheckCache? checks = null,
    MarkLedger? marks = null,
    ExecutionOptions? options = null
  ) =>
    new ParallelFlowScheduler().ExecuteAsync(
      flow,
      For(flow, checks, marks),
      options ?? ExecutionOptions.Default
    );
}
