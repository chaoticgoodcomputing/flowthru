namespace Flowthru.Flow;

/// <summary>
/// Aggregate outcome of running a <see cref="BuiltFlow"/>: per-step
/// results, an overall pass/fail, and the wall-clock duration of the
/// whole run. Per §2.4, the engine emits one of these per <c>Run</c>
/// regardless of <see cref="ExecutionOptions.StopOnFirstError"/>.
/// </summary>
public sealed record FlowResult
{
  public FlowResult(IReadOnlyList<StepResult> stepResults, TimeSpan duration = default)
  {
    StepResults = stepResults ?? throw new ArgumentNullException(nameof(stepResults));
    Duration = duration;
  }

  /// <summary>
  /// The check report of every input item pre-flight checked (ADR 0012):
  /// built-in checks, then declared checks, with the checks after a failed
  /// prerequisite marked <see cref="Data.Quality.CheckOutcome.Skipped"/>.
  /// Empty when pre-flight was skipped or checked no items.
  /// </summary>
  public IReadOnlyList<Data.Quality.ItemReport> CheckReports { get; init; } = [];

  /// <summary>
  /// The outcome of every resource check pre-flight ran, one report per
  /// shared resource with the items that depend on it. Empty when
  /// pre-flight was skipped or no binding contributed resource checks.
  /// </summary>
  public IReadOnlyList<Data.Quality.ResourceReport> ResourceReports { get; init; } = [];

  /// <summary>
  /// Every value the run observed (ADR 0017), latest per item and
  /// observation, in the order first observed: at pre-flight, before a step
  /// read an input, or before or after a step wrote an output. Values reused
  /// from the check cache are marked <see cref="Data.Quality.ObservationResult.Reused"/>.
  /// </summary>
  public IReadOnlyList<Data.Quality.ObservationResult> Observations { get; init; } = [];

  /// <summary>
  /// True when the run stopped at pre-flight (an unknown environment, an
  /// invalid merged DAG, a failed registration check or failed pre-flight
  /// checks), so no step ran and <see cref="StepResults"/> holds only the
  /// pre-flight errors. Post-run providers that probe outputs skip such a run.
  /// </summary>
  public bool PreFlightFailed { get; init; }

  /// <summary>Outcome for each step in declared order.</summary>
  public IReadOnlyList<StepResult> StepResults { get; }

  /// <summary>
  /// Wall-clock duration of the entire run as measured by the
  /// scheduler. Defaults to <see cref="TimeSpan.Zero"/> for callers
  /// that construct synthetic <see cref="FlowResult"/> instances
  /// (e.g., short-circuited registration-validation failures); the
  /// scheduler always populates it on real runs.
  /// </summary>
  public TimeSpan Duration { get; }

  /// <summary>
  /// True if no <see cref="StepResults"/> entry is
  /// <see cref="StepResult.Failed"/>. A dry run (every step
  /// <see cref="StepResult.Skipped"/>) and a successful run (every
  /// step <see cref="StepResult.Succeeded"/>) both report
  /// <c>IsSuccess = true</c> — only failures break the success
  /// invariant.
  /// </summary>
  public bool IsSuccess => StepResults.All(r => r is not StepResult.Failed);

  /// <summary>True if any <see cref="StepResults"/> entry is <see cref="StepResult.Failed"/>.</summary>
  public bool HasFailures => StepResults.Any(r => r is StepResult.Failed);

  /// <summary>The first failure encountered, or <c>null</c> if every step succeeded or was skipped.</summary>
  public StepResult.Failed? FirstFailure =>
    StepResults.OfType<StepResult.Failed>().FirstOrDefault();
}
