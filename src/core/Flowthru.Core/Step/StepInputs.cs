using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Flow;
using Flowthru.Validation.Runtime;

namespace Flowthru.Step;

/// <summary>
/// The engine's hook between an input being loaded and a step reading it
/// (<c>BeforeRead</c>): the checks that run before read judge
/// what the store holds, and a failed <see cref="CheckSeverity.Error"/> check
/// stops the step before its transform runs. An item the run marks invalid is
/// refused outright.
/// </summary>
/// <remarks>
/// <c>FlowBuilder.AddStep</c> wires every step's loads through
/// <see cref="Load"/>; step code never calls it.
/// </remarks>
public static class StepInputs
{
  /// <summary>
  /// Load <paramref name="item"/> for a step, running its <c>BeforeRead</c>
  /// checks. The step reads the value the checks judged. A check whose pass
  /// the run's check cache recorded against the stored fingerprint isn't
  /// re-run, and an item the run marks invalid (its stored data failed a
  /// check) is refused until a step rewrites it and its checks pass.
  /// </summary>
  /// <param name="run">The step's run, as its scheduler passed it.</param>
  /// <param name="item">The input to load.</param>
  public static FlowIO<T> Load<T>(StepRun run, IItem<T> item)
  {
    ArgumentNullException.ThrowIfNull(run);
    ArgumentNullException.ThrowIfNull(item);
    if (RefuseIfInvalid<T>(run.Run, item.Label) is { } refused)
      return refused;
    if (item is IRunItem<T> view)
      return view.Load(run);
    if (item is not Item<T> { HasChecksOrObservations: true } declared)
      return item.Load();
    var role = declared.RoleWhen(run.Run.Writes(item.Label));
    if (
      !declared.ChecksAt(CheckAt.BeforeRead, role) && !declared.ObservesAt(CheckAt.BeforeRead, role)
    )
      return item.Load();
    return FlowIO
      .LiftAsync(
        ct =>
          declared.LoadCheckedAsync(CheckAt.BeforeRead, role, null, needValue: true, run.Run, ct),
        source: $"Item[{item.Label}].Checks"
      )
      .Bind(read =>
        read switch
        {
          EffResult<(T Value, ItemReport Report)>.Failure f => FlowIO.Fail<T>(f.Error),
          EffResult<(T Value, ItemReport Report)>.Success { Value.Report.Errors: var errors }
            when errors.FirstOrDefault() is { } error => FlowIO.Fail<T>(
            new RuntimeError.CheckFailed(
              item.Label,
              error.Id,
              error.Label,
              error.Detail ?? "",
              CheckAt.BeforeRead
            )
          ),
          EffResult<(T Value, ItemReport Report)>.Success ok => FlowIO.Pure(ok.Value.Value),
        }
      );
  }

  /// <summary>
  /// A failed read when <paramref name="run"/> marks <paramref name="itemLabel"/>
  /// invalid; <c>null</c> otherwise. Streamed reads call it too, since a
  /// streaming view can carry its own label.
  /// </summary>
  internal static FlowIO<T>? RefuseIfInvalid<T>(RunState run, string itemLabel) =>
    run.InvalidMark(itemLabel) is { } invalid
      ? FlowIO.Fail<T>(Refused(itemLabel, invalid))
      : null;

  private static RuntimeError.CheckFailed Refused(string itemLabel, InvalidItemMark invalid)
  {
    var (checkId, earliest) = invalid.Earliest();
    return new(
      itemLabel,
      checkId,
      earliest.CheckLabel,
      $"the item is marked invalid: its stored data failed {invalid.Describe()}; a step must "
        + "rewrite it so its checks pass before it can be read",
      earliest.Timing
    );
  }
}
