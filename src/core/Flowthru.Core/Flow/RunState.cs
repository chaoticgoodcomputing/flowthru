using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.State;
using Flowthru.Step;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Flowthru.Flow;

/// <summary>
/// What one operation (a run, or <c>flowthru check</c>) works against: which
/// items it writes, the invalid marks readers must refuse, the check cache,
/// the state lock its saves go under, its clock, and how long cleanup may take
/// once it is cancelled. Built once per operation and passed down to every
/// step, load and save, never looked up from the call context.
/// </summary>
/// <remarks>
/// <para>
/// The host builds it, holding the state lock, and hands it to the
/// <see cref="IFlowScheduler"/>; a scheduler runs each step with
/// <see cref="For"/>. A scheduler or step run outside a host (a test, a
/// <see cref="BuiltFlow.RunAsync(CancellationToken)"/>) uses
/// <see cref="Detached"/>: it caches no check outcome, holds no lock, and
/// starts with no marks.
/// </para>
/// <para>
/// Thread safety: steps run in parallel against one run state, and every part
/// of it that changes (the marks, the cache, the observation log) locks.
/// </para>
/// </remarks>
public sealed class RunState
{
  private readonly HashSet<string> _written;

  internal RunState(
    IEnumerable<string> written,
    CheckCache? checks,
    MarkLedger? marks,
    StateWriteLock writeLock,
    TimeProvider clock,
    ILogger logger
  )
  {
    _written = new HashSet<string>(written, StringComparer.Ordinal);
    Checks = checks;
    Marks = marks;
    WriteLock = writeLock;
    Clock = clock;
    Logger = logger;
  }

  /// <summary>
  /// A run of <paramref name="flow"/> with no recorded state: no check
  /// outcome is cached or reused, no invalid mark is read or recorded, and no
  /// state lock is held. What a scheduler or a step runs against outside a
  /// host, as in a test.
  /// </summary>
  /// <param name="flow">The flow about to run; its outputs are the items the run writes.</param>
  /// <param name="logger">Where cleanup failures are logged; none by default.</param>
  public static RunState Detached(BuiltFlow flow, ILogger? logger = null)
  {
    ArgumentNullException.ThrowIfNull(flow);
    return new RunState(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      checks: null,
      marks: null,
      StateWriteLock.Unlocked,
      TimeProvider.System,
      logger ?? NullLogger.Instance
    );
  }

  /// <summary>
  /// No run at all: what an item's own <c>Load</c> and <c>Save</c> work
  /// against when called outside any step.
  /// </summary>
  internal static RunState None { get; } =
    new([], null, null, StateWriteLock.Unlocked, TimeProvider.System, NullLogger.Instance);

  /// <summary>
  /// The state one step of the run executes against. A scheduler passes it to
  /// <see cref="IStepNode.Execute"/>.
  /// </summary>
  public StepRun For(IStepNode step)
  {
    ArgumentNullException.ThrowIfNull(step);
    return new StepRun(this, ReadingStep.AllStaged(step.Outputs), redirectsToStaging: false);
  }

  /// <summary>The run's check cache; <c>null</c> when no outcome is cached or reused.</summary>
  internal CheckCache? Checks { get; }

  /// <summary>The run's invalid marks; <c>null</c> when the run reads and records none.</summary>
  internal MarkLedger? Marks { get; }

  /// <summary>The state lock the run's saves of recorded state go under.</summary>
  internal StateWriteLock WriteLock { get; }

  /// <summary>What check outcomes, marks and observations are stamped with.</summary>
  internal TimeProvider Clock { get; }

  /// <summary>The run's logger, for what goes wrong where nothing can fail.</summary>
  internal ILogger Logger { get; }

  /// <summary>Every observation recorded during the run.</summary>
  internal ObservationLog Observations { get; } = new();

  /// <summary><c>true</c> when a step of the run writes <paramref name="itemLabel"/>.</summary>
  internal bool Writes(string itemLabel) => _written.Contains(itemLabel);

  /// <summary>Why <paramref name="itemLabel"/> is refused; <c>null</c> when it isn't marked.</summary>
  internal InvalidItemMark? InvalidMark(string itemLabel) => Marks?.InvalidMark(itemLabel);

  /// <summary>
  /// A token for cleanup and durable saves: never the operation's own, which
  /// Ctrl-C cancels just when a staged write must still be discarded and a
  /// mark must still be saved, but a bound on the run's clock so a store that
  /// hangs can't hold the process. Dispose it when done.
  /// </summary>
  internal CancellationTokenSource CleanupDeadline() =>
    new(Flow.CleanupDeadline.Timeout, Clock);
}

/// <summary>
/// What one step executes against: its run's <see cref="RunState"/>, plus
/// what the step itself decides about its loads and saves. Built by
/// <see cref="RunState.For"/>.
/// </summary>
public sealed class StepRun
{
  internal StepRun(RunState run, bool outputsStaged, bool redirectsToStaging)
  {
    Run = run;
    OutputsStaged = outputsStaged;
    RedirectsToStaging = redirectsToStaging;
  }

  /// <summary>Outside any step and any run: an item's own <c>Load</c> and <c>Save</c>.</summary>
  internal static StepRun None { get; } = new(RunState.None, false, false);

  /// <summary>
  /// <paramref name="step"/> run alone, with no recorded state: no check
  /// outcome is cached or reused, no invalid mark is read or recorded, and no
  /// state lock is held. What a test executes a step against.
  /// </summary>
  public static StepRun Detached(IStepNode step)
  {
    ArgumentNullException.ThrowIfNull(step);
    var run = new RunState(
      step.Outputs.Select(o => o.Label),
      checks: null,
      marks: null,
      StateWriteLock.Unlocked,
      TimeProvider.System,
      NullLogger.Instance
    );
    return run.For(step);
  }

  /// <summary>The run the step belongs to.</summary>
  internal RunState Run { get; }

  /// <summary>
  /// <c>true</c> when every output of the step stages its write: what a
  /// streamed read needs before it can judge dataset checks at
  /// <see cref="CheckAt.BeforeRead"/>.
  /// </summary>
  internal bool OutputsStaged { get; }

  /// <summary><c>true</c> when the step's writes to staged items go to their staging items.</summary>
  internal bool RedirectsToStaging { get; }

  /// <summary>This step, with its writes to staged items going to their staging items.</summary>
  internal StepRun RedirectingToStaging() => new(Run, OutputsStaged, redirectsToStaging: true);

  /// <summary>
  /// The item the step writes in place of <paramref name="item"/>: its staging
  /// item while the step redirects, otherwise itself.
  /// </summary>
  internal IItem<T> Target<T>(IItem<T> item) =>
    RedirectsToStaging && item is Item<T> { StagingItem: { } staging } ? staging : item;
}
