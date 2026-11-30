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
/// <remarks>
/// <para>
/// <b>Why this throws.</b> A failed check is a <see cref="RuntimeError"/>
/// value everywhere else, but <see cref="IFlowSink{T}"/>'s members return a
/// bare <see cref="ValueTask"/>: the interface has no error channel, and the
/// stream driver (<c>FlowSourceCompiler.Into</c>) stops pulling the source only
/// when a member throws. Recording the failure and returning normally would
/// read and judge the rest of the source (possibly millions of rows) before
/// the transfer could fail, and <see cref="CompleteAsync"/> would still have to
/// skip the inner sink's commit.
/// </para>
/// <para>
/// So the exception is a private carrier that never leaves the transfer: the
/// driver captures it as <see cref="RuntimeError.External"/>, and the one
/// caller (<c>BulkTransferTargetItem</c>) maps it straight back to the
/// <see cref="RuntimeError.CheckFailed"/> value with <see cref="Unwrap"/>.
/// Giving <see cref="IFlowSink{T}"/> an error channel would retire it.
/// </para>
/// </remarks>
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
    Settled = report;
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
