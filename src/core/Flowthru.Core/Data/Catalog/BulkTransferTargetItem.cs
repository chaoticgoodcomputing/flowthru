using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The write side of an on-DAG bulk transfer step, created by
/// <c>FlowBuilder.AddBulkTransfer(...)</c> as the step's output.
/// <see cref="Save"/> executes the negotiated rung — the native rung
/// pumps provider-native bytes from the source endpoint's bulk-export
/// channel into the target's bulk-import channel; the streaming rung
/// compiles the streamed <see cref="FlowSource{T}"/> into the target's
/// batch sink. Every node-level concern delegates to the target item, so
/// the transfer step inherits the target endpoint's conflict keys, cache
/// identity, and single-producer protection for free. Implements
/// <see cref="IBulkTransferEndpoint"/> so pre-flight folds the negotiation
/// verdict into its aggregate and the host reports the selected rung.
/// </summary>
/// <typeparam name="T">The row type moving through the transfer.</typeparam>
internal sealed class BulkTransferTargetItem<T>
  : IItem<FlowSource<T>>,
    IRunItem<FlowSource<T>>,
    IBulkTransferEndpoint,
    IHasBuiltinChecks,
    Data.Quality.IStagesWrites,
    ISingleWriterOutput
  where T : notnull
{
  private readonly IItem<IEnumerable<T>> _origin;
  private readonly IItem<IEnumerable<T>> _sourceOrigin;
  private readonly Lazy<Validated<PreFlightError, BulkTransferDecision>> _negotiation;

  internal BulkTransferTargetItem(
    IItem<IEnumerable<T>> origin,
    IItem<IEnumerable<T>> sourceOrigin,
    Lazy<Validated<PreFlightError, BulkTransferDecision>> negotiation
  )
  {
    _origin = origin ?? throw new ArgumentNullException(nameof(origin));
    _sourceOrigin = sourceOrigin ?? throw new ArgumentNullException(nameof(sourceOrigin));
    _negotiation = negotiation ?? throw new ArgumentNullException(nameof(negotiation));
  }

  public string Label => _origin.Label;

  // The native rung writes the origin's stored data in place; the streaming
  // rung pushes its rows.
  Data.Quality.ItemChecking IItem.Checking =>
    new(_origin.Checking.Declared, BulkTransferSourceItem<T>.PathOf(_negotiation.Value));

  // Only the native rung's import can be staged, and only when the target's
  // binding stages it.
  bool Data.Quality.IStagesWrites.StagesWrites =>
    _negotiation.Value
      is Validated<PreFlightError, BulkTransferDecision>.Valid
      {
        Value.Rung: BulkTransferRung.Native,
      }
    && _origin is Item<IEnumerable<T>> { Staging.BulkImport: not null };

  // The transfer writes the target's store: staged only by a native import
  // the target's binding stages, when a check judges it at write; a streamed
  // write goes straight into the store.
  string? ISingleWriterOutput.SingleWriterStore =>
    (_origin as ISingleWriterOutput)?.SingleWriterStore;

  bool ISingleWriterOutput.StagesStepWrite =>
    _origin is Item<IEnumerable<T>> item
    && item.StagesViewWrite(((Data.Quality.IStagesWrites)this).StagesWrites);
  public NodeTraits Traits => _origin.Traits;
  public Type DataType => typeof(FlowSource<T>);
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _origin.ServiceDependencies;
  StorageFacets IItem.StorageFacets => _origin.StorageFacets;

  /// <inheritdoc/>
  public Validated<PreFlightError, BulkTransferDecision> Negotiation => _negotiation.Value;

  /// <inheritdoc/>
  public IItem Target => _origin;

  public FlowIO<FlowSource<T>> Load(Flow.StepRun run) => Load();

  public FlowIO<FlowSource<T>> Load() =>
    FlowIO.Fail<FlowSource<T>>(
      new RuntimeError.External(
        $"BulkTransferTargetItem[{Label}].Load",
        new InvalidOperationException(
          $"Bulk transfer target '{Label}' is write-through only. "
            + "Read through the target item instead."
        )
      )
    );

  /// <summary>
  /// Execute the negotiated rung. A failed negotiation surfaces here as
  /// the pre-flight error it would have been — the backstop for hosts
  /// that run with validation off. Execution re-probes the endpoints
  /// through the same capability resolvers negotiation used, so what
  /// pre-flight reported is — by construction — what runs; a probe that
  /// no longer resolves is an invariant violation, never a silent
  /// downgrade.
  /// </summary>
  /// <remarks>
  /// On the native rung the <paramref name="data"/> row channel is the
  /// source endpoint's sentinel and is deliberately ignored: the transfer
  /// is a provider-native byte pump
  /// (<see cref="BulkTransferBytePump"/>) from the source's
  /// <see cref="ISupportsBulkExport"/> channel into this target's
  /// <see cref="ISupportsBulkImport"/> channel, and no row ever
  /// materialises in the CLR.
  /// </remarks>
  /// <remarks>
  /// On the native rung the target's checks are honored in place: on the
  /// staged import when the target's binding stages one, otherwise the
  /// <c>AfterWrite</c> checks by a separate read once the import committed.
  /// </remarks>
  public FlowIO<FlowUnit> Save(FlowSource<T> data) => Save(Flow.StepRun.None, data);

  /// <summary>
  /// <see cref="Save(FlowSource{T})"/> for a step of <paramref name="step"/>:
  /// the target's checks record their outcomes and marks in its run.
  /// </summary>
  public FlowIO<FlowUnit> Save(Flow.StepRun step, FlowSource<T> data) =>
    _negotiation.Value.Match(
      onValid: decision =>
        decision.Rung switch
        {
          BulkTransferRung.Streaming => BulkTransferNegotiation.ResolveStreamingSink(_origin)
            is { } sinkable
            ? Stream(step.Run, data, CheckedSink(sinkable.OpenStreamingSink()))
              .Bind(_ => ObserveTransferred(step.Run))
            : FlowIO.Fail<FlowUnit>(
              new RuntimeError.InvariantViolated(
                $"BulkTransferTargetItem[{Label}].Save",
                "negotiation selected the streaming rung but the target no longer resolves a "
                  + "streaming sink — negotiation and execution must probe identically."
              )
            ),
          BulkTransferRung.Native => BulkTransferNegotiation.ResolveBulkExport(_sourceOrigin)
            is { } export
          && BulkTransferNegotiation.ResolveBulkImport(_origin) is { } import
            ? Native(step.Run, export, import)
            : FlowIO.Fail<FlowUnit>(
              new RuntimeError.InvariantViolated(
                $"BulkTransferTargetItem[{Label}].Save",
                "negotiation selected the native rung but the endpoints no longer resolve a "
                  + "bulk capability pair — negotiation and execution must probe identically."
              )
            ),
          _ => FlowIO.Fail<FlowUnit>(
            new RuntimeError.InvariantViolated(
              $"BulkTransferTargetItem[{Label}].Save",
              $"negotiation selected rung '{decision.Rung}', which this version cannot execute."
            )
          ),
        },
      onInvalid: errors => FlowIO.Fail<FlowUnit>(new RuntimeError.PreFlightFailed(errors[0]))
    );

  private FlowIO<FlowUnit> Native(
    Flow.RunState run,
    ISupportsBulkExport export,
    ISupportsBulkImport import
  )
  {
    var source = $"BulkTransferTargetItem[{Label}].Save";
    return InPlaceChecks.Write(
      run,
      _origin,
      BulkTransferBytePump.Transfer(export, import, source),
      _origin is Item<IEnumerable<T>> { Staging.BulkImport: { } staged }
        ? () => BulkTransferBytePump.TransferStaged(export, staged, source)
        : null,
      source
    );
  }

  /// <summary>
  /// The target's observations can't read a stream, so they run on
  /// a separate read of what the transfer stored. They never fail the transfer.
  /// </summary>
  private FlowIO<FlowUnit> ObserveTransferred(Flow.RunState run) =>
    _origin is Item<IEnumerable<T>> item
      ? InPlaceChecks.ObserveStored(
        run,
        item,
        item.RoleWhen(writing: true),
        $"BulkTransferTargetItem[{Label}]"
      )
      : FlowIO.Pure(FlowUnit.Default);

  /// <summary>
  /// The stream, then the target's <c>AfterWrite</c> checks on a separate
  /// read once it committed: a streamed write can't be withheld, so a failure
  /// leaves the data in place, marked invalid.
  /// </summary>
  private FlowIO<FlowUnit> Stream(Flow.RunState run, FlowSource<T> data, IFlowSink<T> sink) =>
    data.Compile()
      .Into(sink)
      .Bind(done =>
        _origin is Item<IEnumerable<T>> { HasChecks: true } item
          ? FlowIO
            .LiftAsync(
              ct =>
                InPlaceChecks.AfterWriteAsync(run, item, (sink as CheckingSink<T>)?.Settled, ct),
              source: $"BulkTransferTargetItem[{Label}].Checks"
            )
            .Bind(failed => failed is null ? FlowIO.Pure(done) : FlowIO.Fail<FlowUnit>(failed))
          : FlowIO.Pure(done)
      );

  /// <summary>
  /// The target's sink, judging rows on their way in when the target declares
  /// checks that run before write (streaming mode).
  /// </summary>
  private IFlowSink<T> CheckedSink(IFlowSink<T> sink)
  {
    if (_origin is not Item<IEnumerable<T>> { HasChecks: true } item)
      return sink;
    var checks = item.BeginStreamAt(CheckAt.BeforeWrite, item.RoleWhen(writing: true));
    return checks.HasChecks ? new CheckingSink<T>(sink, checks, item.LogWarnings) : sink;
  }

  public FlowIO<bool> Exists() => _origin.Exists();

  public BuiltinCheckSet Builtins => BuiltinCheckRuns.DeclaredBy(_origin);

  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    BuiltinCheckRuns.Of(_origin, probe, sampleSize);

  public FlowIO<ValidationResult> Validate() =>
    BuiltinCheckRuns.Of(_origin, BuiltinProbe.WriteTarget).Map(run => run.Probe);
}
