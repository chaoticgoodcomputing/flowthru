using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check of item constraints (ADR 0011). Each item
/// declared with <c>.Constrain(…)</c> is checked against the traits of the
/// binding its catalog selected, and against what the flow does with it. It
/// reads only declared traits, so it runs at every scope.
/// </summary>
internal static class ConstraintPreFlight
{
  /// <summary>
  /// One failure per unmet requirement: a trait the binding can't provide, or
  /// a step that writes (reads) an item constrained to <c>CanWrite</c>
  /// (<c>CanRead</c>) <c>false</c>.
  /// </summary>
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    var seen = new HashSet<string>(StringComparer.Ordinal);
    var uses = flow
      .Steps.SelectMany(step =>
        step.Outputs.Select(item => (Item: item, Step: step.Label, Writes: true))
          .Concat(step.Inputs.Select(item => (Item: item, Step: step.Label, Writes: false)))
      )
      .ToList();

    foreach (var (item, _, _) in uses)
    {
      if (item is not IConstrainedItem { Constraints.IsEmpty: false } constrained)
        continue;
      if (!seen.Add(constrained.Label))
        continue;
      foreach (var trait in constrained.Constraints.Unsatisfied(constrained.AdapterTraits))
      {
        yield return Fail(
          constrained.Label,
          trait,
          "the selected environment's binding doesn't provide it"
        );
      }

      var traits = constrained.Constraints.Apply(constrained.AdapterTraits);
      // A binding made read-only already fails the write with its own error
      // (ReadOnlyBindingPreFlight), which says why; one mistake, one error.
      var readOnlyBinding =
        constrained is IHasBindingTraits { BindingTraits.ReadOnlyReason: not null };
      foreach (var use in uses.Where(u => u.Item.Label == constrained.Label))
      {
        if (use.Writes && !traits.CanWrite && !readOnlyBinding)
          yield return Fail(
            constrained.Label,
            nameof(StorageTraits.CanWrite),
            $"step '{use.Step}' writes it"
          );
        if (!use.Writes && !traits.CanRead)
          yield return Fail(
            constrained.Label,
            nameof(StorageTraits.CanRead),
            $"step '{use.Step}' reads it"
          );
      }
    }
  }

  private static Validated<PreFlightError, FlowUnit> Fail(
    string item,
    string trait,
    string detail
  ) =>
    Validated<PreFlightError, FlowUnit>.Fail(
      new PreFlightError.ConstraintUnsatisfied(item, trait, detail)
    );
}
