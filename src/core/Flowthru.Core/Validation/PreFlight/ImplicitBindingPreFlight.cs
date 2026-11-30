using Flowthru.Data.Catalog;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that an item with no <c>.Bind</c> is only an
/// intermediate (ADR 0011). Its catalog bound it in memory, which lasts for
/// the run, so a run that reads it must also write it.
/// </summary>
internal static class ImplicitBindingPreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.BindingFailed"/> per implicitly bound item
  /// a step in <paramref name="flow"/> reads and no step in it writes.
  /// </summary>
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );
    var reported = new HashSet<string>(StringComparer.Ordinal);
    foreach (var step in flow.Steps)
    {
      foreach (var input in step.Inputs)
      {
        if (input is not IImplicitlyBoundItem { BoundImplicitly: true } item)
          continue;
        if (written.Contains(item.Label) || !reported.Add(item.Label))
          continue;
        yield return Validated<PreFlightError, FlowUnit>.Fail(
          new PreFlightError.BindingFailed(
            item.Label,
            $"it has no .Bind, so it lives in memory for this run only, and step "
              + $"'{step.Label}' reads it but no step in this run writes it. Add "
              + ".Bind(b => …) to say where it's read from, or include the step that produces it."
          )
        );
      }
    }
  }
}
