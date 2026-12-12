using Flowthru.Caching;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Validation.Runtime;

namespace Flowthru.Data.Catalog;

/// <summary>
/// How an item's checks are honored when an engine reads or writes its stored
/// data in place (<see cref="AccessPath.InPlace"/>), where no value passes
/// through .NET to judge inline:
/// <list type="bullet">
/// <item><c>BeforeRead</c>: a separate read of what is stored, before the engine reads it.</item>
/// <item><c>BeforeWrite</c>: the engine writes into a stage, the checks judge
/// what landed, then it is published or discarded. Without a stage it can't
/// run (pre-flight fails an explicit one; <c>Auto</c> narrows).</item>
/// <item><c>AfterWrite</c>: judged on the stage when there is one, otherwise by
/// a separate read after the engine wrote; a failure leaves the data in place,
/// marked invalid.</item>
/// </list>
/// </summary>
internal static class InPlaceChecks
{
  /// <summary>
  /// The separate read that honors <paramref name="item"/>'s <c>BeforeRead</c>
  /// checks and observations before an engine reads it in place. Refused when
  /// the item is marked invalid; a no-op when nothing runs then.
  /// </summary>
  public static FlowIO<FlowUnit> BeforeRead<T>(Flow.RunState run, IItem<T> item)
  {
    if (Step.StepInputs.RefuseIfInvalid<FlowUnit>(run, item.Label) is { } refused)
      return refused;
    if (item is not Item<T> { HasChecksOrObservations: true } declared)
      return FlowIO.Pure(FlowUnit.Default);
    var role = declared.RoleWhen(run.Writes(item.Label));
    if (
      !declared.ChecksAt(CheckAt.BeforeRead, role) && !declared.ObservesAt(CheckAt.BeforeRead, role)
    )
      return FlowIO.Pure(FlowUnit.Default);
    return FlowIO
      .LiftAsync(
        ct => declared.LoadCheckedAsync(CheckAt.BeforeRead, role, null, needValue: false, run, ct),
        source: $"Item[{item.Label}].InPlaceChecks"
      )
      .Bind(read =>
        read switch
        {
          EffResult<(T Value, ItemReport Report)>.Failure f => FlowIO.Fail<FlowUnit>(f.Error),
          EffResult<(T Value, ItemReport Report)>.Success { Value.Report.Errors: var errors }
            when errors.FirstOrDefault() is { } error => FlowIO.Fail<FlowUnit>(
            new RuntimeError.CheckFailed(
              item.Label,
              error.Id,
              error.Label,
              error.Detail ?? "",
              CheckAt.BeforeRead
            )
          ),
          EffResult<(T Value, ItemReport Report)>.Success => FlowIO.Pure(FlowUnit.Default),
        }
      );
  }

  /// <summary>
  /// An engine's in-place write to <paramref name="target"/>, with the
  /// target's write checks honored: through <paramref name="stage"/> when
  /// the binding can stage the engine's write and some check runs at write,
  /// otherwise <paramref name="direct"/> followed by a separate read for the
  /// <c>AfterWrite</c> checks. The target's observations read what was stored.
  /// </summary>
  /// <param name="run">The run whose cache and marks the checks record into.</param>
  /// <param name="target">The item the engine writes.</param>
  /// <param name="direct">The engine's write straight to the item's storage.</param>
  /// <param name="stage">
  /// The engine's write into a stage, handing back the staged write; <c>null</c>
  /// when the binding can't stage it.
  /// </param>
  /// <param name="source">Diagnostic label.</param>
  public static FlowIO<FlowUnit> Write<T>(
    Flow.RunState run,
    IItem<T> target,
    FlowIO<FlowUnit> direct,
    Func<FlowIO<IStagedWrite<T>>>? stage,
    string source
  )
  {
    if (target is not Item<T> { HasChecksOrObservations: true } item)
      return direct;
    var role = item.RoleWhen(writing: true);
    var judged =
      (item.ChecksAt(CheckAt.BeforeWrite, role) ? CheckAt.BeforeWrite : CheckTimings.None)
      | (item.ChecksAt(CheckAt.AfterWrite, role) ? CheckAt.AfterWrite : CheckTimings.None);
    var write =
      judged != CheckTimings.None && stage is not null
        ? FlowIO
          .LiftAsync(ct => StagedAsync(run, item, role, judged, stage(), ct), source)
          .Bind(failed =>
            failed is null ? FlowIO.Pure(FlowUnit.Default) : FlowIO.Fail<FlowUnit>(failed)
          )
      : (judged & CheckAt.AfterWrite) != 0
        ? direct.Bind(_ =>
          FlowIO
            .LiftAsync(ct => AfterWriteAsync(run, item, null, ct), source)
            .Bind(failed =>
              failed is null ? FlowIO.Pure(FlowUnit.Default) : FlowIO.Fail<FlowUnit>(failed)
            )
        )
      : direct;
    return write.Bind(_ => ObserveStored(run, item, role, source));
  }

  /// <summary>
  /// Stage the engine's write, judge what landed at <paramref name="judged"/>,
  /// then publish it, or discard it on a failed Error check or a failed read.
  /// </summary>
  /// <returns>The failure; <c>null</c> once the write is published.</returns>
  private static async Task<RuntimeError?> StagedAsync<T>(
    Flow.RunState run,
    Item<T> item,
    ItemRole role,
    CheckAt judged,
    FlowIO<IStagedWrite<T>> stage,
    CancellationToken ct
  )
  {
    var staging = await stage.Run(ct).ConfigureAwait(false);
    if (staging is not EffResult<IStagedWrite<T>>.Success { Value: var staged })
      return ((EffResult<IStagedWrite<T>>.Failure)staging).Error;

    var reports = new List<ItemReport>();
    RuntimeError? failure = null;
    var read = await staged.Load().Run(ct).ConfigureAwait(false);
    if (read is EffResult<T>.Failure readFailed)
      failure = readFailed.Error;
    else
    {
      var value = ((EffResult<T>.Success)read).Value;
      foreach (var timing in new[] { CheckAt.BeforeWrite, CheckAt.AfterWrite })
      {
        if ((judged & timing) == 0)
          continue;
        var report = item.EvaluateAt(timing, role, value, out _);
        reports.Add(report);
        if (report.Errors.FirstOrDefault() is { } error)
        {
          failure = new RuntimeError.CheckFailed(
            item.Label,
            error.Id,
            error.Label,
            error.Detail ?? "",
            timing
          );
          break;
        }
      }
    }
    if (failure is not null)
    {
      // Not under the step's token: a discard must leave the stored data as
      // it was, even when the run is being cancelled.
      using var deadline = run.CleanupDeadline();
      await staged.Discard().Run(deadline.Token).ConfigureAwait(false);
      return failure;
    }

    var published = await staged.Publish().Run(ct).ConfigureAwait(false);
    if (published is EffResult<FlowUnit>.Failure publishFailed)
      return publishFailed.Error;

    // A rewrite that passed clears the mark.
    run.Marks?.ClearInvalid(item.Label);
    if (
      run.Checks is { } cache
      && await item.FingerprintAsync(ct).ConfigureAwait(false) is { } fingerprint
    )
      foreach (var report in reports)
        cache.Record(report, item.Checks, fingerprint);
    return null;
  }

  /// <summary>
  /// Once a write that couldn't be withheld committed: the item's
  /// <c>AfterWrite</c> checks judge what it stores, by a separate read. A
  /// failure leaves the data in place, its mark replaced by every check it
  /// failed. On a pass the outcomes are recorded against the stored
  /// fingerprint and any invalid mark is cleared; <paramref name="settled"/> (the outcomes a streaming sink judged
  /// on the rows it wrote) counts only when the store holds exactly those
  /// rows, an overwrite through a lossless binding.
  /// </summary>
  /// <returns>The first failed Error check or failed read; <c>null</c> on a pass.</returns>
  public static async Task<RuntimeError?> AfterWriteAsync<T>(
    Flow.RunState run,
    Item<T> item,
    ItemReport? settled,
    CancellationToken ct
  )
  {
    var role = item.RoleWhen(writing: true);
    var cache = run.Checks;
    ItemReport? afterWrite = null;
    if (item.ChecksAt(CheckAt.AfterWrite, role))
    {
      var stored = await item.Storage.Load().Run(ct).ConfigureAwait(false);
      if (stored is not EffResult<T>.Success read)
        return ((EffResult<T>.Failure)stored).Error;
      afterWrite = item.EvaluateAt(CheckAt.AfterWrite, role, read.Value, out _);
      if (afterWrite.Errors.FirstOrDefault() is { } error)
      {
        var failure = new RuntimeError.CheckFailed(
          item.Label,
          error.Id,
          error.Label,
          error.Detail ?? "",
          CheckAt.AfterWrite
        );
        if (run.Marks is { } marks)
        {
          // Under a deadline, not the step's token: data that failed and
          // stays must be marked even when the run is being cancelled.
          using var deadline = run.CleanupDeadline();
          marks.MarkInvalid(
            item.Label,
            afterWrite,
            CheckAt.AfterWrite,
            await item.FingerprintAsync(deadline.Token).ConfigureAwait(false)
          );
        }
        return failure;
      }
    }
    run.Marks?.ClearInvalid(item.Label);
    if (cache is null)
      return null;
    if (await item.FingerprintAsync(ct).ConfigureAwait(false) is not { } fingerprint)
      return null;
    if (
      settled is not null
      && item.BindingTraits.WriteMode == WriteMode.Overwrite
      && !item.BindingTraits.LossyRoundTrip
    )
      cache.Record(settled, item.Checks, fingerprint);
    if (afterWrite is not null)
      cache.Record(afterWrite, item.Checks, fingerprint);
    return null;
  }

  /// <summary>
  /// The item's write-time observations, on a separate read of what was
  /// stored. They never fail the write.
  /// </summary>
  public static FlowIO<FlowUnit> ObserveStored<T>(
    Flow.RunState run,
    Item<T> item,
    ItemRole role,
    string source
  ) =>
    !item.HasObservations
      ? FlowIO.Pure(FlowUnit.Default)
      : FlowIO.LiftAsync(
        async ct =>
        {
          await item.ObserveStoredAsync(CheckAt.BeforeWrite | CheckAt.AfterWrite, role, run, ct)
            .ConfigureAwait(false);
          return FlowUnit.Default;
        },
        source: $"{source}.Observe"
      );
}
