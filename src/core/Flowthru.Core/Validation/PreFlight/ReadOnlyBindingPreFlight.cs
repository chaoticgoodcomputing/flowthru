using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that no step writes an item whose binding its
/// Catalog Developer made read-only (<see cref="BindingTraits.ReadOnlyReason"/>).
/// It reads only declared traits, so it runs at every scope.
/// </summary>
internal static class ReadOnlyBindingPreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.ReadOnlyItemWritten"/> per step of
  /// <paramref name="flow"/> that writes a read-only item, bulk-transfer
  /// targets included.
  /// </summary>
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    foreach (var step in flow.Steps)
    {
      foreach (var output in step.Outputs)
      {
        var written = output is IBulkTransferEndpoint endpoint ? endpoint.Target : output;
        if (written is not IHasBindingTraits { BindingTraits.ReadOnlyReason: { } reason })
          continue;
        yield return Validated<PreFlightError, FlowUnit>.Fail(
          new PreFlightError.ReadOnlyItemWritten(written.Label, step.Label, reason)
        );
      }
    }
  }
}
