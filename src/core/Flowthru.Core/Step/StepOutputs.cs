using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Logging;

namespace Flowthru.Step;

/// <summary>
/// The engine's hook between a step returning and its outputs being saved.
/// Every output's <c>BeforeWrite</c> checks run before any output
/// is saved, so a failure writes nothing. After the saves, the
/// <c>AfterWrite</c> checks judge what the stores hold: staged writes are
/// published only when every output passes.
/// </summary>
/// <remarks>
/// <c>FlowBuilder.AddStep</c> wires every step's saves through
/// <see cref="Save"/>; step code never calls it.
/// </remarks>
public static class StepOutputs
{
  /// <summary>One output of a step: <paramref name="value"/> bound for <paramref name="item"/>.</summary>
  public static StepOutput Of<T>(IItem<T> item, T value)
  {
    ArgumentNullException.ThrowIfNull(item);
    return new StepOutput<T>(item, value);
  }

  /// <summary>
  /// Check and save a step's outputs. Fails with
  /// <see cref="RuntimeError.CheckFailed"/> on the first failed
  /// <see cref="CheckSeverity.Error"/> check: at <c>BeforeWrite</c> nothing
  /// is saved; at <c>AfterWrite</c> staged writes are discarded, and an
  /// unstaged write stays in its store, marked invalid in the run.
  /// </summary>
  /// <param name="run">
  /// The step's run, as its scheduler passed it: its check cache records the
  /// outcomes and its marks the failures, and a step that redirects writes
  /// staged items to their staging items.
  /// </param>
  /// <param name="outputs">The step's outputs.</param>
  /// <remarks>
  /// Staged writes are published one output at a time, so publishing is not
  /// atomic across outputs: when one fails to publish, the outputs before it
  /// keep their new data, it and every later output are discarded and keep
  /// their old data, and the step fails with the publish's error.
  /// </remarks>
  public static FlowIO<FlowUnit> Save(StepRun run, params StepOutput[] outputs)
  {
    ArgumentNullException.ThrowIfNull(run);
    ArgumentNullException.ThrowIfNull(outputs);
    return FlowIO
      .LiftAsync<RuntimeError?>(
        ct => SaveAsync(run, outputs.Select(o => o.Begin(run)).ToArray(), ct),
        source: "StepOutputs.Save"
      )
      .Bind(error => error is null ? FlowIO.Pure(FlowUnit.Default) : FlowIO.Fail<FlowUnit>(error));
  }

  private static async Task<RuntimeError?> SaveAsync(
    StepRun run,
    IReadOnlyList<OutputWrite> outputs,
    CancellationToken ct
  )
  {
    // Stagers over one store share what they hold open until they publish.
    var session = StagedWriteSession.Begin(run.Run.Logger);
    try
    {
      return await SaveInSessionAsync(run.Run, outputs, ct).ConfigureAwait(false);
    }
    finally
    {
      await session.DisposeAsync().ConfigureAwait(false);
    }
  }

  private static async Task<RuntimeError?> SaveInSessionAsync(
    RunState run,
    IReadOnlyList<OutputWrite> outputs,
    CancellationToken ct
  )
  {
    // BeforeWrite: every output, before any is saved.
    foreach (var output in outputs)
    {
      if (output.CheckBeforeWrite() is { } failed)
        return failed;
    }

    // Save (staging where AfterWrite checks can withhold the write).
    var written = new List<OutputWrite>();
    foreach (var output in outputs)
    {
      if (await output.Write().Run(ct).ConfigureAwait(false) is EffResult<FlowUnit>.Failure f)
      {
        await DiscardAll(run, written).ConfigureAwait(false);
        MarkDiscarded(run, written, output.Label);
        return f.Error;
      }
      written.Add(output);
    }

    // AfterWrite: what the stores hold.
    RuntimeError? afterWrite = null;
    foreach (var output in outputs)
    {
      var checkedOutput = await output.CheckAfterWrite().Run(ct).ConfigureAwait(false);
      switch (checkedOutput)
      {
        case EffResult<RuntimeError?>.Failure f:
          afterWrite ??= f.Error;
          break;
        case EffResult<RuntimeError?>.Success { Value: { } failed }:
          afterWrite ??= failed;
          break;
      }
    }
    if (afterWrite is not null)
    {
      await DiscardAll(run, written).ConfigureAwait(false);
      MarkDiscarded(run, written, (afterWrite as RuntimeError.CheckFailed)?.ItemLabel);
      // A rewrite replaces the mark: an output written in place that passed
      // its own checks holds its new data whatever its siblings did.
      await RecordStandingAsync(run, outputs.Where(o => o.WroteInPlace && o.PassedAfterWrite))
        .ConfigureAwait(false);
      return afterWrite;
    }

    // Publishing can't be all or nothing across stores: a failed publish
    // leaves the outputs before it published, and discards it and the rest.
    for (var i = 0; i < outputs.Count; i++)
    {
      if (await outputs[i].Publish().Run(ct).ConfigureAwait(false) is EffResult<FlowUnit>.Failure f)
      {
        await DiscardAll(run, outputs.Skip(i)).ConfigureAwait(false);
        // Those published before it, and those written in place, hold their
        // new data, and every output passed its checks.
        await RecordStandingAsync(
            run,
            outputs.Take(i).Concat(outputs.Skip(i).Where(o => o.WroteInPlace))
          )
          .ConfigureAwait(false);
        if (i > 0)
          Flow.PartialPublish.Warn(
            outputs[i].Logger,
            outputs[i].Label,
            i,
            outputs.Count,
            outputs.Take(i).Select(o => o.Label)
          );
        return f.Error;
      }
    }

    // Every output is written and passed: record the outcomes against what
    // the stores now hold, and clear any invalid mark: a rewrite that passes
    // replaces the mark with its results, which are none.
    foreach (var output in outputs)
      await output.RecordAsync(ct).ConfigureAwait(false);

    // Observations describe what was written; they never fail the save.
    foreach (var output in outputs)
      await output.ObserveAsync(ct).ConfigureAwait(false);
    return null;
  }

  /// <summary>
  /// Record the outcomes of <paramref name="standing"/>, outputs whose new
  /// data stands in their store after their checks passed though the step
  /// failed, and clear their marks, as a step that succeeded would. A staging
  /// item is left alone: what a failed step wrote to one is discarded, never
  /// published. Under a deadline, not the step's token: a step cancelled
  /// part-way still records the marks its writes replaced.
  /// </summary>
  private static async Task RecordStandingAsync(RunState run, IEnumerable<OutputWrite> standing)
  {
    using var deadline = run.CleanupDeadline();
    foreach (var output in standing.Where(o => !o.IsStagingItem))
      await output.RecordAsync(deadline.Token).ConfigureAwait(false);
  }

  /// <summary>
  /// Discard the staging items among <paramref name="written"/>: what a step
  /// wrote to one stays for inspection, marked invalid so it is never
  /// published, unless its own checks already marked it.
  /// </summary>
  private static void MarkDiscarded(
    RunState run,
    IEnumerable<OutputWrite> written,
    string? failedLabel
  )
  {
    if (run.Marks is not { } marks)
      return;
    foreach (var output in written)
    {
      if (!output.IsStagingItem || marks.InvalidMark(output.Label) is not null)
        continue;
      marks.MarkInvalid(
        output.Label,
        new Dictionary<string, MarkedFailure>
        {
          [DiscardedCheckId] = new MarkedFailure(
            "the step's other outputs should pass their audit",
            DefinitionHash: "",
            ItemFingerprint: null,
            CheckAt.AfterWrite,
            failedLabel is null
              ? "discarded: another output of the step that wrote it failed"
              : $"discarded: '{failedLabel}', another output of the step that wrote it, failed",
            marks.Now
          ),
        }
      );
    }
  }

  /// <summary>The check id of the mark a discarded staging item carries.</summary>
  internal const string DiscardedCheckId = "discarded";

  /// <summary>
  /// Discard <paramref name="outputs"/>' staged writes. Not under the step's
  /// token: a write cancelled by Ctrl-C must still leave nothing staged.
  /// </summary>
  private static async Task DiscardAll(RunState run, IEnumerable<OutputWrite> outputs)
  {
    using var deadline = run.CleanupDeadline();
    foreach (var output in outputs)
    {
      if (
        await output.Discard().Run(deadline.Token).ConfigureAwait(false)
        is EffResult<FlowUnit>.Failure failed
      )
        Flow.PartialPublish.WarnDiscardFailed(output.Logger, output.Label, failed.Error);
    }
  }
}

/// <summary>
/// One output of a step on its way to its item, built by
/// <see cref="StepOutputs.Of{T}"/>.
/// </summary>
public abstract class StepOutput
{
  private protected StepOutput() { }

  /// <summary>Start saving this output for a step of <paramref name="run"/>.</summary>
  internal abstract OutputWrite Begin(StepRun run);
}

internal sealed class StepOutput<T>(IItem<T> item, T value) : StepOutput
{
  internal override OutputWrite Begin(StepRun run) =>
    new OutputWrite<T>(run, run.Target(item), value);
}

/// <summary>
/// One output of one step's save, bound to its run: checked, written, judged,
/// then published or discarded.
/// </summary>
internal abstract class OutputWrite
{
  private protected OutputWrite() { }

  /// <summary>The label of the item this output is bound for.</summary>
  internal abstract string Label { get; }

  /// <summary>The run's logger, as the item resolved it.</summary>
  internal abstract Microsoft.Extensions.Logging.ILogger Logger { get; }

  /// <summary><c>true</c> when the output is a staging item, published after the step.</summary>
  internal abstract bool IsStagingItem { get; }

  /// <summary>Run the BeforeWrite checks; the first failed Error check, if any.</summary>
  internal abstract RuntimeError? CheckBeforeWrite();

  /// <summary>Save the checked value, staged when AfterWrite checks can withhold it.</summary>
  internal abstract FlowIO<FlowUnit> Write();

  /// <summary>Run the AfterWrite checks against what the store holds; the first failure, if any.</summary>
  internal abstract FlowIO<RuntimeError?> CheckAfterWrite();

  /// <summary>
  /// <c>true</c> once the value was written straight to its store, not
  /// staged: discarding the step's other writes leaves it in place.
  /// </summary>
  internal abstract bool WroteInPlace { get; }

  /// <summary>
  /// <c>true</c> when the output has no <c>AfterWrite</c> checks, or they
  /// judged what its store holds and none failed.
  /// </summary>
  internal abstract bool PassedAfterWrite { get; }

  /// <summary>Publish a staged write; a no-op otherwise.</summary>
  internal abstract FlowIO<FlowUnit> Publish();

  /// <summary>Discard a staged write; a no-op otherwise.</summary>
  internal abstract FlowIO<FlowUnit> Discard();

  /// <summary>
  /// Once every output is written and passed: record the checks' outcomes
  /// against the stored fingerprint and clear the item's invalid mark.
  /// </summary>
  internal abstract Task RecordAsync(CancellationToken ct);

  /// <summary>
  /// Once every output is written: report the observations computed before
  /// the write and compute the ones that run after it. Never fails.
  /// </summary>
  internal abstract Task ObserveAsync(CancellationToken ct);
}

internal sealed class OutputWrite<T> : OutputWrite
{
  private static readonly FlowIO<FlowUnit> Done = FlowIO.Pure(FlowUnit.Default);

  private readonly StepRun _step;
  private readonly IItem<T> _item;
  private readonly Item<T>? _checked;
  private readonly ItemRole _role;
  private T _value;
  private IStagedWrite<T>? _staged;
  private ItemReport? _beforeWrite;
  private ItemReport? _afterWrite;
  private IReadOnlyList<ObservationResult> _observedBeforeWrite = [];

  internal OutputWrite(StepRun step, IItem<T> item, T value)
  {
    _step = step;
    _item = item;
    _value = value;
    // Only declared items carry timed checks; any other item saves (and
    // checks, if it does) through its own Save.
    _checked = item is Item<T> { HasChecksOrObservations: true } declared ? declared : null;
    _role = _checked?.RoleWhen(writing: true) ?? new ItemRole.Written();
  }

  internal override string Label => _item.Label;

  internal override bool IsStagingItem => _item is Item<T> { PublishesTo: not null };

  internal override Microsoft.Extensions.Logging.ILogger Logger =>
    (_item as Item<T>)?.Logger ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

  internal override RuntimeError? CheckBeforeWrite()
  {
    if (_checked is null)
      return null;
    if (_checked.ChecksAt(CheckAt.BeforeWrite, _role))
    {
      var report = _checked.EvaluateAt(CheckAt.BeforeWrite, _role, _value, out var evaluated);
      _value = evaluated;
      _beforeWrite = report;
      if (Failure(report, CheckAt.BeforeWrite) is { } failed)
        return failed;
    }
    // Observed on the snapshot about to be written, so the write and the
    // observations see the same rows.
    _observedBeforeWrite = _checked.ObserveAt(CheckAt.BeforeWrite, _role, _value, out var observed);
    _value = observed;
    return null;
  }

  private bool ChecksAfterWrite =>
    _checked is not null && _checked.ChecksAt(CheckAt.AfterWrite, _role);

  internal override FlowIO<FlowUnit> Write()
  {
    if (_checked is null)
      return InPlace(_item is IRunItem<T> view ? view.Save(_step, _value) : _item.Save(_value));
    if (_checked.StagesStepWrite && _checked.Staging.Write is { } stager)
    {
      return stager
        .Stage(_value)
        .Map(staged =>
        {
          _staged = staged;
          return FlowUnit.Default;
        });
    }
    return InPlace(_checked.WriteUnchecked(_value));
  }

  private bool _wroteInPlace;

  private FlowIO<FlowUnit> InPlace(FlowIO<FlowUnit> write) =>
    write.Map(done =>
    {
      _wroteInPlace = true;
      return done;
    });

  internal override bool WroteInPlace => _wroteInPlace;

  internal override bool PassedAfterWrite =>
    !ChecksAfterWrite || _afterWrite is { Errors.Count: 0 };

  internal override FlowIO<RuntimeError?> CheckAfterWrite()
  {
    if (!ChecksAfterWrite)
      return FlowIO.Pure<RuntimeError?>(null);
    var item = _checked!;
    var stored = _staged?.Load() ?? item.Storage.Load();
    var run = _step.Run;
    return stored.Bind<RuntimeError?>(value =>
    {
      var report = item.EvaluateAt(CheckAt.AfterWrite, _role, value, out _);
      _afterWrite = report;
      var failure = Failure(report, CheckAt.AfterWrite);
      if (failure is null || _staged is not null)
        return FlowIO.Pure<RuntimeError?>(failure);
      // The write can't be withheld: the data stays, its mark replaced by
      // every check it failed, and readers refuse it until a step rewrites
      // it and it passes.
      if (run.Marks is not { } marks)
        return FlowIO.Pure<RuntimeError?>(failure);
      return FlowIO.LiftAsync<RuntimeError?>(
        async _ =>
        {
          // Under a deadline, not the step's token: data that failed and
          // stays must be marked even when the run is being cancelled.
          using var deadline = run.CleanupDeadline();
          marks.MarkInvalid(
            item.Label,
            report,
            CheckAt.AfterWrite,
            await item.FingerprintAsync(deadline.Token).ConfigureAwait(false)
          );
          return failure;
        },
        source: $"StepOutputs.MarkInvalid[{item.Label}]"
      );
    });
  }

  internal override FlowIO<FlowUnit> Publish() => _staged?.Publish() ?? Done;

  internal override FlowIO<FlowUnit> Discard() => _staged?.Discard() ?? Done;

  internal override async Task RecordAsync(CancellationToken ct)
  {
    _step.Run.Marks?.ClearInvalid(_item.Label);
    if (_checked is null || _step.Run.Checks is not { } cache)
      return;
    var fingerprint = await _checked.FingerprintAsync(ct).ConfigureAwait(false);
    if (fingerprint is null)
      return;
    // A BeforeWrite pass speaks for the store only when the store holds
    // exactly the value: an overwrite through a lossless format.
    var traits = _checked.BindingTraits;
    if (
      _beforeWrite is { } before
      && traits.WriteMode == WriteMode.Overwrite
      && !traits.LossyRoundTrip
    )
      cache.Record(before, _checked.Checks, fingerprint);
    if (_afterWrite is { } after)
      cache.Record(after, _checked.Checks, fingerprint);
  }

  internal override async Task ObserveAsync(CancellationToken ct)
  {
    if (_checked is null || !_checked.HasObservations)
      return;
    try
    {
      if (_observedBeforeWrite.Count > 0)
      {
        // Like a BeforeWrite pass, a value observed before the write speaks
        // for the store only when it holds exactly what was observed.
        var traits = _checked.BindingTraits;
        var fingerprint =
          _step.Run.Checks is not null
          && traits.WriteMode == WriteMode.Overwrite
          && !traits.LossyRoundTrip
            ? await _checked.FingerprintAsync(ct).ConfigureAwait(false)
            : null;
        _checked.Settle(
          _checked.ObservationsAt(CheckAt.BeforeWrite, _role),
          new Dictionary<ItemObservation<T>, ObservationResult>(),
          _observedBeforeWrite,
          fingerprint,
          _step.Run
        );
      }
      await _checked
        .ObserveStoredAsync(CheckAt.AfterWrite, _role, _step.Run, ct)
        .ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // An observation gates nothing, not even through a bug of its own.
      Logger.LogWarning(
        "Observations of item '{Item}' failed: {Message}",
        _item.Label,
        ex.Message
      );
    }
  }

  private RuntimeError.CheckFailed? Failure(ItemReport report, CheckAt timing) =>
    report.Errors.FirstOrDefault() is { } error
      ? new RuntimeError.CheckFailed(_item.Label, error.Id, error.Label, error.Detail ?? "", timing)
      : null;
}
