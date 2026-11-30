using System.Runtime.CompilerServices;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Quality;

/// <summary>
/// A stream whose rows are judged as they're pulled (ADR 0013's streaming
/// mode of <c>BeforeRead</c>): row checks judge each row before it reaches the
/// consumer, dataset metrics settle at the end of the stream. A failed
/// <see cref="CheckSeverity.Error"/> check fails the stream with
/// <see cref="RuntimeError.CheckFailed"/>, so a consumer such as a
/// transactional sink never completes.
/// </summary>
internal static class CheckingSource
{
  /// <summary>
  /// <paramref name="source"/>, judged by a fresh <see cref="CheckStream"/>
  /// from <paramref name="begin"/> on every run. <paramref name="settled"/>
  /// receives the report when the stream is read to its end.
  /// </summary>
  internal static FlowSource<TRow> Judge<TRow>(
    FlowSource<TRow> source,
    Func<CheckStream> begin,
    CheckAt timing,
    Action<ItemReport> settled
  ) =>
    new(
      source.Resource,
      (scope, ct) => JudgeRows(source.Pull(scope, ct), begin(), timing, settled, ct),
      source.MapErr
    );

  private static async IAsyncEnumerable<TRow> JudgeRows<TRow>(
    IAsyncEnumerable<TRow> rows,
    CheckStream checks,
    CheckAt timing,
    Action<ItemReport> settled,
    [EnumeratorCancellation] CancellationToken ct
  )
  {
    await foreach (var row in rows.WithCancellation(ct).ConfigureAwait(false))
    {
      checks.Add(row);
      if (checks.FailingError is { } failed)
        throw new FlowSourceFailure(Failure(checks.ItemLabel, failed, timing));
      yield return row;
    }
    var report = checks.Settle();
    settled(report);
    if (report.Errors.FirstOrDefault() is { } error)
      throw new FlowSourceFailure(Failure(report.ItemLabel, error, timing));
  }

  private static RuntimeError.CheckFailed Failure(
    string itemLabel,
    CheckResult error,
    CheckAt timing
  ) => new(itemLabel, error.Id, error.Label, error.Detail ?? "", timing);
}
