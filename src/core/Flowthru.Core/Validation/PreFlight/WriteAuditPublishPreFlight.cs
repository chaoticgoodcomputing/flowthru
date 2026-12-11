using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// Pre-flight for write-audit-publish, from the flow's shape and the
/// declared bindings with no I/O: every publish step has a rung for each
/// pair (FT3022), and every transient item the flow writes can be cleared
/// (FT3023).
/// </summary>
internal static class WriteAuditPublishPreFlight
{
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    foreach (var step in flow.Steps)
    {
      // A read-only item already fails the step (FT3013), which says why.
      if (step is PublishStep publish && !publish.Outputs.Any(IsReadOnly))
        yield return publish.Negotiation.Map(_ => FlowUnit.Default);
    }
    foreach (var item in TransientItemsWritten(flow))
    {
      if (item is IWapItem { CanDelete: false } transient)
        yield return Validated<PreFlightError, FlowUnit>.Fail(
          new PreFlightError.TransientItemUndeletable(item.Label, transient.StoreName)
        );
    }
  }

  /// <summary>The transient items the flow's steps write, each once.</summary>
  public static IEnumerable<IItem> TransientItemsWritten(BuiltFlow flow) =>
    flow
      .Steps.SelectMany(s => s.Outputs)
      .Where(o => o is IWapItem { IsTransient: true })
      .DistinctBy(o => o.Label);

  private static bool IsReadOnly(IItem item) =>
    item is IHasBindingTraits { BindingTraits.ReadOnlyReason: not null };
}
