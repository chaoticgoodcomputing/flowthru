namespace Flowthru.Flow;

/// <summary>
/// Host-level execution defaults — the stable-policy knobs a user or
/// configuration legitimately sets once, as opposed to the per-run
/// <see cref="ExecutionOptions"/> the engine threads through a single
/// flow run. This is a mutable, parameterless POCO precisely so it
/// participates in the standard .NET Options pattern: bind it from
/// <c>appsettings.json</c>
/// (<c>services.Configure&lt;ExecutionDefaults&gt;(config.GetSection("Flowthru:Execution"))</c>)
/// or set it imperatively
/// (<c>flowthru.ConfigureExecution(o =&gt; o.Parallelism = 4)</c>).
/// </summary>
/// <remarks>
/// <para>
/// <strong>Why not bind <see cref="ExecutionOptions"/> directly?</strong>
/// <see cref="ExecutionOptions"/> is an immutable record that also
/// carries framework-computed, per-run state (notably
/// <see cref="ExecutionOptions.CachePlan"/>). The Options binder needs a
/// mutable target, and that per-run state must never be user-settable —
/// so the bindable surface is this narrow, knob-only type. The host maps
/// it onto a base <see cref="ExecutionOptions"/> when no per-call options
/// are supplied.
/// </para>
/// <para>
/// <strong>Fail-fast.</strong> The framework registers a validator
/// (<see cref="Parallelism"/> ≥ 1) so a bad value surfaces during
/// pre-flight — when the options are first resolved, before any flow
/// logic runs — rather than being silently clamped at runtime.
/// </para>
/// </remarks>
public sealed class ExecutionDefaults
{
  /// <summary>
  /// Default maximum number of steps that may run concurrently within a
  /// topological layer, used to seed <see cref="ExecutionOptions.Parallelism"/>
  /// when a run does not specify its own. Default <c>1</c> (sequential).
  /// Must be ≥ 1.
  /// </summary>
  public int Parallelism { get; set; } = 1;

  /// <summary>
  /// How long a state lock holder's entry lasts between renewals: every
  /// operation this host runs that takes the state lock (a run that writes,
  /// <c>flowthru check</c>, <c>migrate --apply</c>, <c>clean --apply</c>,
  /// <c>clean adopt</c>) renews its entries a third of the way through.
  /// Default 30 seconds. Must be at least 3 seconds.
  /// </summary>
  /// <remarks>
  /// <para>
  /// Each holder stamps its entry's expiry with its own clock, and the next
  /// operation to write the lock record drops an entry whose expiry its clock
  /// has passed. A holder renews when a third of the lease has gone, so its
  /// entry always has at least two thirds of the lease left: an operation on
  /// a host whose clock runs ahead of the holder's by less than that never
  /// drops a live holder. Set the lease to at least one and a half times the
  /// largest clock difference between the hosts sharing a store. A longer
  /// lease also keeps a crashed holder's entry that much longer.
  /// </para>
  /// <para>The CLI flag is <c>--lease &lt;timeout&gt;</c>.</para>
  /// </remarks>
  public TimeSpan StateLockLease { get; set; } = TimeSpan.FromSeconds(30);

  /// <summary>The shortest <see cref="StateLockLease"/> a host may set.</summary>
  public static readonly TimeSpan MinimumStateLockLease = TimeSpan.FromSeconds(3);
}
