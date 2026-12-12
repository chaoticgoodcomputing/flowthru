using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Flow;

namespace Flowthru.Validation.PreFlight;

/// <summary>
/// The hermetic pre-flight check that every timing a Catalog Developer asked
/// for explicitly (<c>at:</c>) can be honored on the access path each step
/// uses (<see cref="CheckHonoring"/>). A timing left to <c>Auto</c> narrows
/// instead, and <c>catalog checks</c> shows the narrowing. It reads only the
/// flow's shape and declared traits, so it runs at every scope.
/// </summary>
internal static class CheckHonoringPreFlight
{
  /// <summary>
  /// One <see cref="PreFlightError.CheckUnhonorable"/> per step input or
  /// output, check and explicitly requested timing that the step's access
  /// path can't honor: a dataset check at <c>BeforeRead</c> on a streamed
  /// read whose step doesn't stage every output, and a check at
  /// <c>BeforeWrite</c> on an engine's in-place write that its binding can't
  /// stage.
  /// </summary>
  public static IEnumerable<Validated<PreFlightError, FlowUnit>> Check(BuiltFlow flow)
  {
    var written = new HashSet<string>(
      flow.Steps.SelectMany(s => s.Outputs.Select(o => o.Label)),
      StringComparer.Ordinal
    );
    foreach (var step in flow.Steps)
    {
      var staged = ReadingStep.AllStaged(step.Outputs);
      foreach (var input in step.Inputs)
      {
        if (input.Checking is not { Declared: { } declared, Path: AccessPath.Streamed path })
          continue;
        foreach (var row in declared.ResolveTimings(written.Contains(input.Label)))
        {
          if (
            row.Entry != CheckMatrixEntry.Check
            || (row.Declared & row.Resolved.At & CheckAt.BeforeRead) == 0
            || CheckHonoring.Resolve(row.Kind, CheckAt.BeforeRead, path, staged)
              is not Honoring.Unsupported unsupported
          )
            continue;
          yield return Validated<PreFlightError, FlowUnit>.Fail(
            new PreFlightError.CheckUnhonorable(
              input.Label,
              row.CheckLabel,
              step.Label,
              CheckAt.BeforeRead,
              unsupported.Reason
            )
          );
        }
      }
      foreach (var output in step.Outputs)
      {
        if (output.Checking is not { Declared: { } declared, Path: AccessPath.InPlace path })
          continue;
        var stages = output is IStagesWrites { StagesWrites: true };
        foreach (var row in declared.ResolveTimings(writtenByRun: true))
        {
          if (
            row.Entry != CheckMatrixEntry.Check
            || (row.Declared & row.Resolved.At & CheckAt.BeforeWrite) == 0
            || CheckHonoring.Resolve(row.Kind, CheckAt.BeforeWrite, path, stages)
              is not Honoring.Unsupported unsupported
          )
            continue;
          yield return Validated<PreFlightError, FlowUnit>.Fail(
            new PreFlightError.CheckUnhonorable(
              output.Label,
              row.CheckLabel,
              step.Label,
              CheckAt.BeforeWrite,
              unsupported.Reason,
              path
            )
          );
        }
      }
    }
  }
}
