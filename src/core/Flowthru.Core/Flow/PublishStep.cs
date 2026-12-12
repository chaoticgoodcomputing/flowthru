using Flowthru.Caching;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using Flowthru.Step;
using Flowthru.Validation.Runtime;
using Microsoft.Extensions.Logging;

namespace Flowthru.Flow;

/// <summary>How Core publishes a staging item to its item.</summary>
public enum PublishRung
{
  /// <summary>
  /// The item's store takes the staging item's data in place, with no copy
  /// (a rename on one filesystem). The staging item no longer holds it.
  /// </summary>
  InPlace,

  /// <summary>
  /// A provider-native copy: the item's store copies the staging item's data
  /// itself (a same-database <c>INSERT … SELECT</c>), or the staging item's
  /// bulk export feeds the item's bulk import (a database's <c>COPY</c>).
  /// </summary>
  Native,

  /// <summary>
  /// A copy through .NET: the staging item's value read and written to the
  /// item, staged when the item's binding stages its writes.
  /// </summary>
  Copy,
}

/// <summary>
/// The rung pre-flight chose to publish one staging item, and why.
/// </summary>
/// <param name="StepLabel">The publish step.</param>
/// <param name="StagingLabel">The staging item published.</param>
/// <param name="ItemLabel">The item it publishes to.</param>
/// <param name="Rung">The rung chosen.</param>
/// <param name="Reason">Why that rung, and why not the ones before it.</param>
public sealed record PublishDecision(
  string StepLabel,
  string StagingLabel,
  string ItemLabel,
  PublishRung Rung,
  string Reason
);

/// <summary>
/// The step Core adds after a step that writes staging items: it publishes
/// each staging item to its item once the writing step's audit passed. Its
/// inputs are the staging items and its outputs the items, so the DAG runs
/// it between the writer and the items' readers.
/// </summary>
/// <remarks>
/// <para>
/// The rung for each pair is negotiated with no I/O and reported by
/// pre-flight (<see cref="Negotiation"/>). Publishing follows the multi-output
/// step policy: every pair is prepared out of sight first (a staged copy),
/// then published in order. Publishes into one store share one staged-write
/// session; across stores they happen one at a time, so a failure leaves the
/// items before it published, and discards the rest.
/// </para>
/// <para>
/// The items' checks aren't run again: the staging items' checks, the same
/// checks, audited the data before this step ran. An item marked invalid is
/// cleared once its staging item publishes.
/// </para>
/// </remarks>
internal sealed class PublishStep : IStepNode
{
  private static readonly string MachineryCodeVersion =
    "flowthru-publish:" + (typeof(PublishStep).Assembly.GetName().Version?.ToString() ?? "0.0.0.0");

  private readonly IReadOnlyList<PublishPair> _pairs;
  private readonly Lazy<Validated<PreFlightError, IReadOnlyList<PublishDecision>>> _negotiation;

  internal PublishStep(string label, IReadOnlyList<PublishPair> pairs)
  {
    Label = label;
    _pairs = pairs;
    Inputs = [.. pairs.Select(p => p.Staging)];
    Outputs = [.. pairs.Select(p => p.Target)];
    _negotiation = new(() => Validated.ZipAll([.. pairs.Select(p => p.Negotiate(label))]));
  }

  /// <summary>
  /// The rung chosen for every pair each publish step in <paramref name="flow"/>
  /// publishes, in step order. Negotiation does no I/O; a publish step whose
  /// negotiation failed (FT3022) contributes nothing.
  /// </summary>
  internal static IReadOnlyList<PublishDecision> DecisionsIn(BuiltFlow flow) =>
    [
      .. flow
        .Steps.OfType<PublishStep>()
        .SelectMany(p =>
          p.Negotiation is Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid valid
            ? valid.Value
            : []
        ),
    ];

  /// <summary>The label Core gives the step publishing <paramref name="pairs"/>.</summary>
  internal static string LabelFor(IReadOnlyList<PublishPair> pairs) =>
    "Publish_" + string.Join("_", pairs.Select(p => p.Target.Label));

  public string Label { get; }

  public string FlowLabel { get; private set; } = string.Empty;

  public void OnAddedToFlow(string flowLabel)
  {
    if (string.IsNullOrEmpty(FlowLabel))
      FlowLabel = flowLabel;
  }

  public NodeTraits Traits { get; } = new();

  public IReadOnlyList<IItem> Inputs { get; }

  public IReadOnlyList<IItem> Outputs { get; }

  /// <summary>Core's machinery, not user code: it changes with Flowthru's version.</summary>
  public string? CodeVersion => MachineryCodeVersion;

  /// <summary>The rung each pair publishes on, or why one can't publish.</summary>
  public Validated<PreFlightError, IReadOnlyList<PublishDecision>> Negotiation =>
    _negotiation.Value;

  /// <inheritdoc/>
  public Caching.StepUncacheableReason? DeclaredUncacheableReason => null;

  /// <inheritdoc/>
  public string? DeclaredCacheIdentity => null;

  /// <inheritdoc/>
  public string? SourceLanguage => null;

  /// <inheritdoc/>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

  /// <summary>
  /// What publishing writes into each item: the item, the single-writer store
  /// it lands in (or <c>null</c>), and whether the write stages. Empty when
  /// negotiation failed.
  /// </summary>
  internal IEnumerable<(string Item, string? Store, bool Staged)> Writes() =>
    Negotiation is Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid valid
      ? _pairs.Zip(valid.Value, (pair, decision) => pair.Write(decision.Rung))
      : [];

  public FlowIO<FlowUnit> Execute(StepRun run) =>
    Negotiation.Match(
      onValid: decisions =>
        FlowIO
          .LiftAsync<RuntimeError?>(
            ct => PublishAsync(run.Run, decisions, ct),
            source: $"PublishStep[{Label}]"
          )
          .Bind(error =>
            error is null ? FlowIO.Pure(FlowUnit.Default) : FlowIO.Fail<FlowUnit>(error)
          ),
      onInvalid: errors => FlowIO.Fail<FlowUnit>(new RuntimeError.PreFlightFailed(errors[0]))
    );

  private async Task<RuntimeError?> PublishAsync(
    RunState run,
    IReadOnlyList<PublishDecision> decisions,
    CancellationToken ct
  )
  {
    // A staging item whose audit failed is refused, like any invalid item.
    foreach (var pair in _pairs)
    {
      if (pair.Refusal(run) is { } refused)
        return refused;
    }

    var session = StagedWriteSession.Begin(run.Logger);
    try
    {
      // Prepare every pair out of sight before publishing any.
      var prepared = new List<PreparedPublish>(_pairs.Count);
      for (var i = 0; i < _pairs.Count; i++)
      {
        var outcome = await _pairs[i].Prepare(decisions[i].Rung).Run(ct).ConfigureAwait(false);
        if (outcome is EffResult<PreparedPublish>.Failure f)
        {
          await DiscardAll(run, prepared, 0).ConfigureAwait(false);
          return f.Error;
        }
        prepared.Add(((EffResult<PreparedPublish>.Success)outcome).Value);
      }

      // Publishing can't be all or nothing across stores: a failed publish
      // leaves the pairs before it published, and discards it and the rest.
      for (var i = 0; i < prepared.Count; i++)
      {
        if (
          await prepared[i].Publish().Run(ct).ConfigureAwait(false) is EffResult<FlowUnit>.Failure f
        )
        {
          await DiscardAll(run, prepared, i).ConfigureAwait(false);
          if (i > 0)
            PartialPublish.Warn(
              _pairs[i].Logger,
              _pairs[i].Target.Label,
              i,
              _pairs.Count,
              _pairs.Take(i).Select(p => p.Target.Label)
            );
          return f.Error;
        }
      }
    }
    finally
    {
      await session.DisposeAsync().ConfigureAwait(false);
    }

    foreach (var pair in _pairs)
      await pair.SettleAsync(run, ct).ConfigureAwait(false);
    return null;
  }

  // Discard prepared[from..]; prepared[i] belongs to _pairs[i]. Not under the
  // step's token: a publish cancelled by Ctrl-C must still leave nothing prepared.
  private async Task DiscardAll(RunState run, List<PreparedPublish> prepared, int from)
  {
    using var deadline = run.CleanupDeadline();
    for (var i = from; i < prepared.Count; i++)
    {
      if (
        await prepared[i].Discard().Run(deadline.Token).ConfigureAwait(false)
        is EffResult<FlowUnit>.Failure failed
      )
        PartialPublish.WarnDiscardFailed(_pairs[i].Logger, _pairs[i].Target.Label, failed.Error);
    }
  }
}

/// <summary>A pair's publish, prepared out of sight and not yet visible.</summary>
/// <param name="Publish">Make it visible in the item.</param>
/// <param name="Discard">Drop what was prepared, leaving the item as it was.</param>
internal sealed record PreparedPublish(
  Func<FlowIO<FlowUnit>> Publish,
  Func<FlowIO<FlowUnit>> Discard
);

/// <summary>A staging item and the item it publishes to, without their type.</summary>
internal abstract class PublishPair
{
  private protected PublishPair() { }

  /// <summary>The staging item.</summary>
  public abstract IItem Staging { get; }

  /// <summary>The item it publishes to.</summary>
  public abstract IItem Target { get; }

  /// <summary>The run's logger, as the item resolved it.</summary>
  public abstract ILogger Logger { get; }

  /// <summary>The rung this pair publishes on, from what both bindings offer, with no I/O.</summary>
  public abstract Validated<PreFlightError, PublishDecision> Negotiate(string stepLabel);

  /// <summary>The refusal to publish a staging item marked invalid, or <c>null</c>.</summary>
  public abstract RuntimeError? Refusal(RunState run);

  /// <summary>Prepare the publish on <paramref name="rung"/>, out of sight where it can be.</summary>
  public abstract FlowIO<PreparedPublish> Prepare(PublishRung rung);

  /// <summary>
  /// What publishing on <paramref name="rung"/> writes into the item: its
  /// label, the single-writer store it lands in (or <c>null</c>), and
  /// whether the write stages.
  /// </summary>
  public abstract (string Item, string? Store, bool Staged) Write(PublishRung rung);

  /// <summary>After publishing: clear the item's invalid mark and observe what it holds.</summary>
  public abstract Task SettleAsync(RunState run, CancellationToken ct);
}

/// <summary>A staging item and the item it publishes to.</summary>
/// <typeparam name="T">The items' container type.</typeparam>
internal sealed class PublishPair<T>(Item<T> staging, Item<T> target) : PublishPair
{
  private static readonly FlowIO<FlowUnit> Done = FlowIO.Pure(FlowUnit.Default);

  public override IItem Staging => staging;

  public override IItem Target => target;

  public override ILogger Logger => target.Logger;

  public override Validated<PreFlightError, PublishDecision> Negotiate(string stepLabel)
  {
    PublishDecision Decide(PublishRung rung, string reason) =>
      new(stepLabel, staging.Label, target.Label, rung, reason);

    if (staging.BindingTraits.WriteMode != WriteMode.Overwrite)
      return Validated<PreFlightError, PublishDecision>.Fail(
        new PreFlightError.PublishRungUnavailable(
          stepLabel,
          target.Label,
          $"its staging item '{staging.Label}' is bound to a binding that writes in "
            + $"{staging.BindingTraits.WriteMode} mode, so a run would add to what an earlier run "
            + "left there and publish both. Bind the staging item to a binding that overwrites "
            + "(the default for files and tables)."
        )
      );

    var inPlace = InPlaceStatus();
    if (inPlace is null)
      return Validated<PreFlightError, PublishDecision>.Pure(
        Decide(PublishRung.InPlace, "in-place commit: the item's store takes the staging data")
      );

    var native = NativeStatus();
    if (native is null)
      return Validated<PreFlightError, PublishDecision>.Pure(
        Decide(
          PublishRung.Native,
          $"native copy ({inPlace}): the item's store copies the staging data itself"
        )
      );

    if (
      BulkTransferNegotiation.Native(
        stepLabel,
        staging,
        staging.Staging.PublishExport,
        target,
        PublishImport,
        out var pairStatus
      )
      is not null
    )
      return Validated<PreFlightError, PublishDecision>.Pure(
        Decide(PublishRung.Native, $"native copy ({inPlace}; {native}); {pairStatus}")
      );

    return Validated<PreFlightError, PublishDecision>.Pure(
      Decide(
        PublishRung.Copy,
        $"copy through .NET ({inPlace}; {native}; {pairStatus})"
          + (target.Staging.Write is { CanStage: true } ? ", staged in the item's store" : "")
      )
    );
  }

  /// <summary>
  /// The item's native bulk import, read from its binding's medium half
  /// (Core picks the publish rung, so no opt-in is involved); withheld when
  /// the item is declared <c>.ReadOnly()</c>.
  /// </summary>
  private ISupportsBulkImport? PublishImport =>
    target.PermitsWrite ? target.Staging.PublishImport : null;

  /// <summary>
  /// <c>null</c> when the item's store copies the staging data itself;
  /// otherwise why not.
  /// </summary>
  private string? NativeStatus()
  {
    if (target.BindingTraits.WriteMode != WriteMode.Overwrite)
      return $"no store copy: '{target.Label}' writes in {target.BindingTraits.WriteMode} mode";
    if (staging.Staging.NativePublish is not { } from)
      return $"no store copy: '{staging.Label}''s binding can't hand its data to a store copy";
    if (target.Staging.NativePublish is not { } into)
      return $"no store copy: '{target.Label}''s binding can't copy data in itself";
    return into.CanPublishNativelyFrom(from)
      ? null
      : $"no store copy: '{target.Label}' can't copy '{staging.Label}''s data itself "
        + "(a different store or database)";
  }

  /// <summary><c>null</c> when the pair publishes in place; otherwise why not.</summary>
  private string? InPlaceStatus()
  {
    if (target.BindingTraits.WriteMode != WriteMode.Overwrite)
      return $"no in-place commit: '{target.Label}' writes in {target.BindingTraits.WriteMode} mode";
    if (staging.Staging.InPlacePublish is not { } from)
      return $"no in-place commit: '{staging.Label}''s binding can't hand its data over in place";
    if (target.Staging.InPlacePublish is not { } into)
      return $"no in-place commit: '{target.Label}''s binding can't take data in place";
    return into.CanPublishInPlaceFrom(from)
      ? null
      : $"no in-place commit: '{target.Label}' can't take '{staging.Label}''s data in place "
        + "(a different store or volume)";
  }

  public override RuntimeError? Refusal(RunState run) =>
    run.InvalidMark(staging.Label) is { } invalid
      ? new RuntimeError.CheckFailed(
        staging.Label,
        invalid.Earliest().Key,
        invalid.Earliest().Value.CheckLabel,
        $"the staging item is marked invalid ({invalid.Describe()}), so it isn't published to "
          + $"'{target.Label}'; a run must rewrite it so its checks pass",
        CheckAt.BeforeRead
      )
      : null;

  public override FlowIO<PreparedPublish> Prepare(PublishRung rung)
  {
    if (!target.PermitsWrite)
      return FlowIO.Fail<PreparedPublish>(
        new RuntimeError.ConstraintViolated(
          target.Label,
          "Publish",
          nameof(ItemConstraints.ReadOnly)
        )
      );
    var source = $"PublishStep[{target.Label}]";
    switch (rung)
    {
      case PublishRung.InPlace:
        return FlowIO.Pure(
          new PreparedPublish(
            () =>
              target.Staging.InPlacePublish!.PublishInPlaceFrom(staging.Staging.InPlacePublish!),
            () => Done
          )
        );
      case PublishRung.Native when NativeStatus() is null:
        return target
          .Staging.NativePublish!.StagePublishFrom(staging.Staging.NativePublish!)
          .Map(staged => new PreparedPublish(staged.Publish, staged.Discard));
      case PublishRung.Native:
        if (staging.Staging.PublishExport is not { SupportsBulkExport: true } export)
          return Drifted(source, $"'{staging.Label}' no longer exports");
        if (target.Staging.BulkImport is { } stagedImport)
          return BulkTransferBytePump
            .TransferStaged(export, stagedImport, source)
            .Map(staged => new PreparedPublish(staged.Publish, staged.Discard));
        if (PublishImport is not { } import)
          return Drifted(source, $"'{target.Label}' no longer imports");
        return FlowIO.Pure(
          new PreparedPublish(
            () => BulkTransferBytePump.Transfer(export, import, source),
            () => Done
          )
        );
      default:
        return staging
          .Storage.Load()
          .Bind(value =>
            target.Staging.Write is { CanStage: true } stager
              ? stager
                .Stage(value)
                .Map(staged => new PreparedPublish(staged.Publish, staged.Discard))
              : FlowIO.Pure(new PreparedPublish(() => target.Storage.Save(value), () => Done))
          );
    }
  }

  public override (string Item, string? Store, bool Staged) Write(PublishRung rung) =>
    (
      target.Label,
      ((ISingleWriterOutput)target).SingleWriterStore,
      rung switch
      {
        PublishRung.InPlace => false,
        PublishRung.Native when NativeStatus() is null => true,
        PublishRung.Native => target.Staging.BulkImport is not null,
        _ => target.Staging.Write is { CanStage: true },
      }
    );

  private static FlowIO<PreparedPublish> Drifted(string source, string what) =>
    FlowIO.Fail<PreparedPublish>(
      new RuntimeError.InvariantViolated(
        source,
        $"negotiation chose the native rung but {what}; negotiation and execution must probe "
          + "identically."
      )
    );

  public override async Task SettleAsync(RunState run, CancellationToken ct)
  {
    run.Marks?.ClearInvalid(target.Label);
    if (!target.HasObservations)
      return;
    try
    {
      await target
        .ObserveStoredAsync(CheckAt.AfterWrite, target.RoleWhen(writing: true), run, ct)
        .ConfigureAwait(false);
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
      // An observation gates nothing, not even through a bug of its own.
      target.Logger.LogWarning(
        "Observations of item '{Item}' failed after publishing: {Message}",
        target.Label,
        ex.Message
      );
    }
  }
}

/// <summary>The warning for a multi-store publish that failed part-way.</summary>
internal static class PartialPublish
{
  /// <summary>
  /// Log, through the run's logger, that publishing output
  /// <paramref name="failedIndex"/> + 1 of <paramref name="count"/> failed
  /// after <paramref name="published"/> published.
  /// </summary>
  public static void Warn(
    ILogger logger,
    string failed,
    int failedIndex,
    int count,
    IEnumerable<string> published
  ) =>
    logger.LogWarning(
      "Publishing output {Index} of {Count} ('{Failed}') failed after {Published} published; "
        + "those keep the new data and the rest keep their old data.",
      failedIndex + 1,
      count,
      failed,
      string.Join(", ", published.Select(p => $"'{p}'"))
    );

  /// <summary>
  /// Log that discarding <paramref name="item"/>'s staged write failed, so
  /// what was staged may be left behind.
  /// </summary>
  public static void WarnDiscardFailed(ILogger logger, string item, RuntimeError error) =>
    logger.LogWarning(
      "Discarding the staged write of '{Item}' failed; what it staged may be left behind: {Error}",
      item,
      error.Message
    );
}
