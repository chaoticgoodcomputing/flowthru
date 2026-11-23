using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Quality;

/// <summary>
/// A streaming sink that judges rows on their way in (ADR 0013's streaming
/// mode of <c>BeforeWrite</c>): row checks judge each row before its batch is
/// written, dataset metrics settle before the inner sink completes. A failed
/// <see cref="CheckSeverity.Error"/> check throws before the batch or the
/// completion reaches the inner sink, so the inner sink is disposed without
/// completing and rolls back.
/// </summary>
internal sealed class CheckingSink<T>(
  IFlowSink<T> inner,
  CheckStream checks,
  Action<ItemReport> warn
) : IFlowSink<T>
{
  public int BatchSize => inner.BatchSize;

  public ValueTask OpenAsync(CancellationToken cancellationToken) =>
    inner.OpenAsync(cancellationToken);

  public ValueTask WriteBatchAsync(IReadOnlyList<T> batch, CancellationToken cancellationToken)
  {
    foreach (var row in batch)
    {
      checks.Add(row);
      if (checks.FailingError is { } failed)
        throw new CheckFailedException(Failure(checks.ItemLabel, failed));
    }
    return inner.WriteBatchAsync(batch, cancellationToken);
  }

  public ValueTask CompleteAsync(CancellationToken cancellationToken)
  {
    var report = checks.Settle();
    warn(report);
    if (report.Errors.Count > 0)
      throw new CheckFailedException(Failure(report.ItemLabel, report.Errors[0]));
    return inner.CompleteAsync(cancellationToken);
  }

  public ValueTask DisposeAsync() => inner.DisposeAsync();

  private static RuntimeError.CheckFailed Failure(string itemLabel, CheckResult error) =>
    new(itemLabel, error.Id, error.Label, error.Detail ?? "", CheckAt.BeforeWrite);

  /// <summary>
  /// Recover the <see cref="RuntimeError.CheckFailed"/> a checking sink threw
  /// from the error the stream driver wrapped it in.
  /// </summary>
  internal static RuntimeError Unwrap(RuntimeError error) =>
    error is RuntimeError.External { Cause: CheckFailedException failed } ? failed.Error : error;

  private sealed class CheckFailedException(RuntimeError.CheckFailed error)
    : Exception(error.Message)
  {
    public RuntimeError.CheckFailed Error { get; } = error;
  }
}
