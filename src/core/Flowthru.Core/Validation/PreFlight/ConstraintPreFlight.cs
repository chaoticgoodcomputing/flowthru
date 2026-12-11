using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check of item restrictions: a step that writes an
/// item declared <c>.ReadOnly()</c>, or reads one declared <c>.WriteOnly()</c>.
/// It reads only the declaration, never the binding or its adapter, so it runs
/// at every scope and judges every environment alike.
/// </summary>
/// <remarks>
/// The analyzers report the same mistakes at build time when they can read
/// the item's declaration (FT1102, FT1415). This check catches the rest: an
/// anchor built by a helper, an item held in a variable, a bulk-transfer or
/// publish target.
/// </remarks>
internal static class ConstraintPreFlight
{
  /// <summary>One failure per step that uses an item as its restriction forbids.</summary>
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    foreach (var step in flow.Steps)
    {
      foreach (var output in step.Outputs)
      {
        // A binding made read-only already fails the write with its own error
        // (ReadOnlyBindingPreFlight), which says why; one mistake, one error.
        if (
          output is IConstrainedItem { Constraints.ReadOnly: true } constrained
          && output is not IHasBindingTraits { BindingTraits.ReadOnlyReason: not null }
        )
          yield return Fail(
            constrained.Label,
            nameof(ItemConstraints.ReadOnly),
            $"step '{step.Label}' writes it"
          );
      }
      foreach (var input in step.Inputs)
      {
        if (input is IConstrainedItem { Constraints.WriteOnly: true } constrained)
          yield return Fail(
            constrained.Label,
            nameof(ItemConstraints.WriteOnly),
            $"step '{step.Label}' reads it"
          );
      }
    }
  }

  private static Validated<PreFlightError, FlowUnit> Fail(
    string item,
    string constraint,
    string detail
  ) =>
    Validated<PreFlightError, FlowUnit>.Fail(
      new PreFlightError.ConstraintUnsatisfied(item, constraint, detail)
    );
}
