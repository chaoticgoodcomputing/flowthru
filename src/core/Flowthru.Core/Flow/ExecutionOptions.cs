using Flowthru.Caching;

namespace Flowthru.Flow;

/// <summary>
/// Knobs that change how a <see cref="BuiltFlow"/> runs without
/// changing the graph itself. Held in a record so the call site reads
/// declaratively (<c>new ExecutionOptions { DryRun = DryRunOption.On }</c>).
/// </summary>
public sealed record ExecutionOptions
{
  /// <summary>Whether to skip transform execution. Default: <see cref="DryRunOption.Off"/>.</summary>
  public DryRunOption DryRun { get; init; } = DryRunOption.Off;

  /// <summary>How thorough pre-flight inspection should be. Default: <see cref="ValidationDepth.Shallow"/>.</summary>
  public ValidationDepth ValidationDepth { get; init; } = ValidationDepth.Shallow;

  /// <summary>
  /// If true, the engine starts no step after the first failure: steps
  /// already running finish, the failure's dependents fail and every other
  /// step that didn't start is skipped. If false (default), a failure stops
  /// only the steps that depend on it, which fail naming it, and the rest of
  /// the flow runs to completion.
  /// </summary>
  public bool StopOnFirstError { get; init; }

  /// <summary>
  /// Maximum number of steps that may run concurrently within a
  /// topological layer. Default <c>1</c> (sequential, deterministic
  /// order); raise to N to allow up to N steps in flight at once.
  /// Steps with cross-dependencies still respect topological
  /// ordering — the knob only governs intra-layer concurrency.
  /// Honoured by <c>ParallelFlowScheduler</c>; alternative
  /// schedulers may use it differently or ignore it.
  /// </summary>
  public int Parallelism { get; init; } = 1;

  /// <summary>
  /// Pre-flight-computed cache plan, threaded into the scheduler so it
  /// can short-circuit steps the plan marks fresh. Null when caching
  /// is disabled, when no <c>UseCacheStorage</c> registration exists, or
  /// when pre-flight was skipped. The scheduler treats a null plan
  /// identically to <see cref="CachePlan.Empty"/> — run every step.
  /// Framework-set; user code typically does not assign this directly.
  /// </summary>
  public CachePlan? CachePlan { get; init; }

  /// <summary>
  /// When true, suppress cache <i>reads</i> for this run — the framework
  /// skips building the cache plan, every cacheable step runs, and the
  /// scheduler short-circuits nothing. Cache <i>writes</i> still happen:
  /// successful steps update the manifest with their new composites so
  /// the next run benefits. Default: <c>false</c>.
  /// </summary>
  /// <remarks>
  /// The CLI flag is <c>--no-cache</c>. Useful for "rebuild fresh this
  /// once but populate the cache for next time" — e.g., when you suspect
  /// a cached output is stale and want to force a recompute without
  /// erasing the manifest.
  /// </remarks>
  public bool BypassCacheReads { get; init; } = false;

  /// <summary>
  /// How long a run that writes waits for the state lock of its recorded
  /// metadata while <c>flowthru check</c>, <c>migrate --apply</c> or
  /// <c>clean --apply</c> holds it. Default: <see cref="TimeSpan.Zero"/>, so a
  /// run that finds the lock held fails pre-flight at once (FT3030). Runs
  /// share the lock with each other and never wait on one another.
  /// </summary>
  /// <remarks>The CLI flag is <c>--wait &lt;timeout&gt;</c>.</remarks>
  public TimeSpan StateLockWait { get; init; } = TimeSpan.Zero;

  /// <summary>
  /// When true (default), the run lets go of the value of each in-memory item
  /// it writes as soon as every step of the run that reads the item has
  /// succeeded (a step served from the cache counts), so the garbage
  /// collector can reclaim it while the rest of the run goes on. Without it,
  /// every in-memory intermediate stays reachable until the run ends.
  /// </summary>
  /// <remarks>
  /// <para>
  /// What the run keeps: an item no step of the run reads (its outputs, which
  /// the host may read afterwards), an item the run reads but didn't write
  /// (the host seeded it, or an earlier run wrote it), and an item a step
  /// failed or never got to read (a retry reads it again). Only items bound in
  /// memory are released; any other binding reads its store afresh for each
  /// step, so there is nothing to let go of.
  /// </para>
  /// <para>
  /// Reading a released item fails, naming the step after which it was
  /// released; it never reads as empty. Writing it holds a value again. Set
  /// this to false to keep every in-memory value after the run, for instance
  /// to inspect intermediates. Honoured by <c>ParallelFlowScheduler</c>.
  /// </para>
  /// </remarks>
  public bool ReleaseIntermediates { get; init; } = true;

  /// <summary>The default: a failure stops only its dependents; shallow validation, no dry run, sequential.</summary>
  public static ExecutionOptions Default { get; } = new();
}
