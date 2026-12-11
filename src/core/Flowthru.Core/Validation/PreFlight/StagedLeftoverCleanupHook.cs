using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Pre-flight housekeeping: removes the hidden staging an earlier run left
/// beside the flow's output items (a crash between staging a write and
/// publishing it), so globbing, partition discovery or a person browsing the
/// data directory never meets it. Never fails pre-flight; a staging file it
/// can't remove is traced and left.
/// </summary>
/// <remarks>
/// A separate hook rather than a pre-flight layer: the host adds it only to
/// runs that will write (not dry runs), and it runs alongside the other flow
/// hooks.
/// </remarks>
internal sealed class StagedLeftoverCleanupHook : IFlowValidationHook
{
  /// <inheritdoc/>
  public string HookId => "core.staged-leftover-cleanup";

  /// <inheritdoc/>
  /// <remarks>
  /// Hermetic: it touches only the local staging of items this run is about
  /// to write, and probes nothing.
  /// </remarks>
  public ValidationDepth MinimumDepth => ValidationDepth.Hermetic;

  /// <inheritdoc/>
  public FlowIO<Validated<PreFlightError, FlowUnit>> Validate(BuiltFlow flow) =>
    FlowIO.LiftAsync(
      async ct =>
      {
        var outputs = flow
          .Steps.SelectMany(step => step.Outputs)
          .Distinct(ReferenceEqualityComparer.Instance)
          .Cast<IItem>();
        foreach (var item in outputs)
        {
          if (item.TryGetStagedLeftoverCleanup() is not { } cleanup)
            continue;
          if (
            await cleanup.RemoveStagedLeftovers().Run(ct).ConfigureAwait(false)
            is EffResult<FlowUnit>.Failure failed
          )
          {
            System.Diagnostics.Trace.TraceWarning(
              $"Could not remove leftover staged writes of item '{item.Label}': "
                + failed.Error.Message
            );
          }
        }
        return Validated<PreFlightError, FlowUnit>.Pure(FlowUnit.Default);
      },
      source: "StagedLeftoverCleanupHook"
    );
}
