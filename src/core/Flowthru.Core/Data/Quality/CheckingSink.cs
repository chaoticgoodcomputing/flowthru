using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Quality;

/// <summary>
/// A streaming sink that judges rows on their way in (the streaming
/// mode of <c>BeforeWrite</c>): row checks judge each row before its batch is
/// written, dataset metrics settle before the inner sink completes. A failed
/// <see cref="CheckSeverity.Error"/> check fails the effect with
/// <see cref="RuntimeError.CheckFailed"/> before the batch or the completion
/// reaches the inner sink, so the stream driver stops pulling, and the inner
/// sink is disposed without completing and rolls back.
/// </summary>
internal sealed class CheckingSink<T>(
  IFlowSink<T> inner,
  CheckStream checks,
  Action<ItemReport> warn
) : IFlowSink<T>
{
  public int BatchSize => inner.BatchSize;

  /// <summary>
  /// Every check's outcome once the stream settled; <c>null</c> until then,
  /// or when a row already failed an Error check.
  /// </summary>
  public ItemReport? Settled { get; private set; }

  public FlowIO<FlowUnit> Open() => inner.Open();

  public FlowIO<FlowUnit> WriteBatch(IReadOnlyList<T> batch) =>
    FlowIO
      .Lift(() => Judge(batch), source: $"CheckingSink[{checks.ItemLabel}]")
      .Bind(failed => failed is null ? inner.WriteBatch(batch) : FlowIO.Fail<FlowUnit>(failed));

  public FlowIO<FlowUnit> Complete() =>
    FlowIO
      .Lift(Settle, source: $"CheckingSink[{checks.ItemLabel}]")
      .Bind(failed => failed is null ? inner.Complete() : FlowIO.Fail<FlowUnit>(failed));

  public ValueTask DisposeAsync() => inner.DisposeAsync();

  private RuntimeError? Judge(IReadOnlyList<T> batch)
  {
    foreach (var row in batch)
    {
      checks.Add(row);
      if (checks.FailingError is { } failed)
        return Failure(checks.ItemLabel, failed);
    }
    return null;
  }

  private RuntimeError? Settle()
  {
    var report = checks.Settle();
    Settled = report;
    warn(report);
    return report.Errors.Count > 0 ? Failure(report.ItemLabel, report.Errors[0]) : null;
  }

  private static RuntimeError.CheckFailed Failure(string itemLabel, CheckResult error) =>
    new(itemLabel, error.Id, error.Label, error.Detail ?? "", CheckAt.BeforeWrite);
}
