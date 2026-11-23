using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Validation.Runtime;

namespace Flowthru.Step;

/// <summary>
/// The engine's hook between an input being loaded and a step reading it
/// (ADR 0013's <c>BeforeRead</c>): the checks that run before read judge
/// what the store holds, and a failed <see cref="CheckSeverity.Error"/> check
/// stops the step before its transform runs.
/// </summary>
/// <remarks>
/// <c>FlowBuilder.AddStep</c> wires every step's loads through
/// <see cref="Load"/>; step code never calls it.
/// </remarks>
public static class StepInputs
{
  /// <summary>
  /// Load <paramref name="item"/> for a step, running its <c>BeforeRead</c>
  /// checks. The step reads the value the checks judged.
  /// </summary>
  public static FlowIO<T> Load<T>(IItem<T> item)
  {
    ArgumentNullException.ThrowIfNull(item);
    if (item is not Item<T> { HasChecks: true } declared)
      return item.Load();
    var role = declared.RoleWhen(writing: false);
    if (!declared.ChecksAt(CheckAt.BeforeRead, role))
      return item.Load();
    return item.Load()
      .Bind(value =>
        FlowIO.Lift(
          () =>
          {
            var report = declared.EvaluateAt(CheckAt.BeforeRead, role, value, out var evaluated);
            return (Report: report, Value: evaluated);
          },
          source: $"Item[{item.Label}].Checks"
        )
      )
      .Bind(read =>
        read.Report.Errors.FirstOrDefault() is { } error
          ? FlowIO.Fail<T>(
            new RuntimeError.CheckFailed(
              item.Label,
              error.Id,
              error.Label,
              error.Detail ?? "",
              CheckAt.BeforeRead
            )
          )
          : FlowIO.Pure(read.Value)
      );
  }
}
