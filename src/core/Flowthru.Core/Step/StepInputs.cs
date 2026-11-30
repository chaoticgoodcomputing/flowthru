using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Validation.Runtime;

namespace Flowthru.Step;

/// <summary>
/// The engine's hook between an input being loaded and a step reading it
/// (ADR 0013's <c>BeforeRead</c>): the checks that run before read judge
/// what the store holds, and a failed <see cref="CheckSeverity.Error"/> check
/// stops the step before its transform runs. An item marked invalid in the
/// check cache is refused outright.
/// </summary>
/// <remarks>
/// <c>FlowBuilder.AddStep</c> wires every step's loads through
/// <see cref="Load"/>; step code never calls it.
/// </remarks>
public static class StepInputs
{
  /// <summary>
  /// Load <paramref name="item"/> for a step, running its <c>BeforeRead</c>
  /// checks. The step reads the value the checks judged. With a
  /// <see cref="CheckCache.Current"/>, a check whose pass was recorded against
  /// the stored fingerprint isn't re-run (ADR 0014), and an item marked
  /// invalid (its stored data failed an unstaged <c>AfterWrite</c> check) is
  /// refused until a step rewrites it and its checks pass.
  /// </summary>
  public static FlowIO<T> Load<T>(IItem<T> item)
  {
    ArgumentNullException.ThrowIfNull(item);
    if (RefuseIfInvalid<T>(item.Label) is { } refused)
      return refused;
    if (item is not Item<T> { HasChecksOrObservations: true } declared)
      return item.Load();
    var role = declared.RoleWhen(writing: false);
    if (
      !declared.ChecksAt(CheckAt.BeforeRead, role) && !declared.ObservesAt(CheckAt.BeforeRead, role)
    )
      return item.Load();
    return FlowIO
      .LiftAsync(
        ct => declared.LoadCheckedAsync(CheckAt.BeforeRead, role, null, needValue: true, ct),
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
  /// A failed read when <see cref="CheckCache.Current"/> marks
  /// <paramref name="itemLabel"/> invalid; <c>null</c> otherwise. Streamed
  /// reads call it too, since a streaming view can carry its own label.
  /// </summary>
  internal static FlowIO<T>? RefuseIfInvalid<T>(string itemLabel) =>
    CheckCache.Current?.InvalidMark(itemLabel) is { } invalid
      ? FlowIO.Fail<T>(Refused(itemLabel, invalid))
      : null;

  private static RuntimeError.CheckFailed Refused(string itemLabel, InvalidItemMark invalid) =>
    new(
      itemLabel,
      invalid.CheckId,
      invalid.CheckLabel,
      $"the item is marked invalid: its stored data failed this check after it was written "
        + $"({invalid.Detail}); a step must rewrite it so its checks pass, or `flowthru check` "
        + "must find them passing, before it can be read",
      CheckAt.AfterWrite
    );
}
