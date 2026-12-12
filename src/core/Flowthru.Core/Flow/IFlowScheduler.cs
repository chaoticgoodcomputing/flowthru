namespace Flowthru.Flow;

/// <summary>
/// The interpretation surface for "how to execute a built flow."
/// Core ships exactly one implementation —
/// <see cref="ParallelFlowScheduler"/> — the same way it ships one
/// format serializer (<c>JsonFormatSerializer</c>) and one step
/// archetype (the <c>[FlowthruStep]</c> C# Func factory). Extensions
/// can register alternative <see cref="IFlowScheduler"/> implementations
/// (e.g., a Dataflow-based scheduler, a remote scheduler that
/// delegates to a worker pool) by replacing the registration during
/// host wiring.
/// </summary>
/// <remarks>
/// <para>
/// Per §2.4 / Phase 7.5, scheduling is the algebra interpretation
/// extension point. The <see cref="BuiltFlow"/> description plus
/// <see cref="ExecutionOptions"/> configuration, and the
/// <see cref="RunState"/> the host opened for the run, are everything a
/// scheduler needs; the result is a <see cref="FlowResult"/>
/// aggregating per-step outcomes.
/// </para>
/// <para>
/// Implementations should be stateless (or carry only configuration)
/// — the same scheduler instance may run many flows over its
/// lifetime. Per-run state is the <see cref="RunState"/> it is passed,
/// and lives on the stack of <see cref="ExecuteAsync"/>.
/// </para>
/// </remarks>
public interface IFlowScheduler
{
  /// <summary>
  /// Execute <paramref name="flow"/> under <paramref name="options"/>.
  /// Returns a <see cref="FlowResult"/> regardless of outcome —
  /// step failures become <see cref="StepResult.Failed"/> entries,
  /// not exceptions.
  /// </summary>
  /// <param name="flow">The flow to run.</param>
  /// <param name="run">
  /// The run's state: run each step with <c>step.Execute(run.For(step))</c>,
  /// so its loads honor the run's marks and its saves record into the run.
  /// <see cref="RunState.Detached"/> runs outside a host.
  /// </param>
  /// <param name="options">How to run it.</param>
  /// <param name="cancellationToken">Cancels the run.</param>
  Task<FlowResult> ExecuteAsync(
    BuiltFlow flow,
    RunState run,
    ExecutionOptions options,
    CancellationToken cancellationToken = default
  );
}

/// <summary>Conveniences over <see cref="IFlowScheduler"/>.</summary>
public static class FlowSchedulerExtensions
{
  /// <summary>
  /// Execute <paramref name="flow"/> with no recorded state
  /// (<see cref="RunState.Detached"/>): no check outcome is cached or reused,
  /// no invalid mark is read or recorded, and no state lock is held. What a
  /// test or a script runs; a host passes the run state it opened.
  /// </summary>
  public static Task<FlowResult> ExecuteAsync(
    this IFlowScheduler scheduler,
    BuiltFlow flow,
    ExecutionOptions options,
    CancellationToken cancellationToken = default
  )
  {
    ArgumentNullException.ThrowIfNull(scheduler);
    ArgumentNullException.ThrowIfNull(flow);
    return scheduler.ExecuteAsync(flow, RunState.Detached(flow), options, cancellationToken);
  }
}
