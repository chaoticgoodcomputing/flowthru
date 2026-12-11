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
    IBulkTransferEndpoint,
    IHasBuiltinChecks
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

  // The engine writes the origin's stored data in place.
  Data.Quality.ItemChecking IItem.Checking =>
    new(_origin.Checking.Declared, new Data.Quality.AccessPath.InPlace());
  public NodeTraits Traits => _origin.Traits;
  public Type DataType => typeof(FlowSource<T>);
  public bool HasEfficientCount => _origin.HasEfficientCount;
  public string? StorageKind => _origin.StorageKind;
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _origin.ServiceDependencies;

  /// <inheritdoc/>
  public Validated<PreFlightError, BulkTransferDecision> Negotiation => _negotiation.Value;

  /// <inheritdoc/>
  public IItem Target => _origin;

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
  public FlowIO<FlowUnit> Save(FlowSource<T> data) =>
    Transfer(data).Bind(_ => ObserveTransferred());

  /// <summary>
  /// The target's observations can't read a stream, so they run on
  /// a separate read of what the transfer stored. They never fail the transfer.
  /// </summary>
  private FlowIO<FlowUnit> ObserveTransferred()
  {
    if (_origin is not Item<IEnumerable<T>> { HasObservations: true } item)
      return FlowIO.Pure(FlowUnit.Default);
    var role = item.RoleWhen(writing: true);
    return FlowIO.LiftAsync(
      async ct =>
      {
        await item.ObserveStoredAsync(CheckAt.BeforeWrite | CheckAt.AfterWrite, role, ct)
          .ConfigureAwait(false);
        return FlowUnit.Default;
      },
      source: $"BulkTransferTargetItem[{Label}].Observe"
    );
  }

  private FlowIO<FlowUnit> Transfer(FlowSource<T> data) =>
    _negotiation.Value.Match(
      onValid: decision =>
        decision.Rung switch
        {
          BulkTransferRung.Streaming => BulkTransferNegotiation.ResolveStreamingSink(_origin)
            is { } sinkable
            ? Stream(data, CheckedSink(sinkable.OpenStreamingSink()))
            : FlowIO.Fail<FlowUnit>(
              new RuntimeError.InvariantViolated(
                $"BulkTransferTargetItem[{Label}].Save",
                "negotiation selected the streaming rung but the target no longer resolves a "
                  + "streaming sink — negotiation and execution must probe identically."
              )
            ),
          BulkTransferRung.Native => BulkTransferNegotiation.ResolveBulkExport(_sourceOrigin)
            is { } export
          && _origin.TryGetBulkImport() is { } import
            ? BulkTransferBytePump.Transfer(
              export,
              import,
              source: $"BulkTransferTargetItem[{Label}].Save"
            )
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

  private FlowIO<FlowUnit> Stream(FlowSource<T> data, IFlowSink<T> sink) =>
    data.Compile()
      .Into(sink)
      .MapError(CheckingSink<T>.Unwrap)
      .Bind(done =>
        _origin is Item<IEnumerable<T>> { HasChecks: true } item
          ? FlowIO
            .LiftAsync(
              ct => AfterStreamAsync(item, (sink as CheckingSink<T>)?.Settled, ct),
              source: $"BulkTransferTargetItem[{Label}].Checks"
            )
            .Bind(failed => failed is null ? FlowIO.Pure(done) : FlowIO.Fail<FlowUnit>(failed))
          : FlowIO.Pure(done)
      );

  /// <summary>
  /// Once the stream committed: the target's <c>AfterWrite</c> checks judge
  /// what it stores, as after an eager write. A streamed write
  /// can't be withheld, so a failure leaves the data in place, marked invalid.
  /// On a pass the outcomes are recorded against the stored fingerprint and
  /// any invalid mark is lifted; the outcomes the checking sink
  /// settled count only when the store holds exactly the streamed rows, an
  /// overwrite through a lossless binding.
  /// </summary>
  /// <returns>The first failed Error check or failed read; <c>null</c> on a pass.</returns>
  private async Task<RuntimeError?> AfterStreamAsync(
    Item<IEnumerable<T>> item,
    ItemReport? settled,
    CancellationToken ct
  )
  {
    var role = item.RoleWhen(writing: true);
    var cache = Caching.CheckCache.Current;
    ItemReport? afterWrite = null;
    if (item.ChecksAt(CheckAt.AfterWrite, role))
    {
      var stored = await item.Storage.Load().Run(ct).ConfigureAwait(false);
      if (stored is not EffResult<IEnumerable<T>>.Success read)
        return ((EffResult<IEnumerable<T>>.Failure)stored).Error;
      afterWrite = item.EvaluateAt(CheckAt.AfterWrite, role, read.Value, out _);
      if (afterWrite.Errors.FirstOrDefault() is { } error)
      {
        var failure = new RuntimeError.CheckFailed(
          Label,
          error.Id,
          error.Label,
          error.Detail ?? "",
          CheckAt.AfterWrite
        );
        cache?.MarkInvalid(Label, failure.CheckId, failure.CheckLabel, failure.Detail);
        if (
          CheckRunScope.Current?.Recorder is { } recorder
          && await recorder.MarkInvalid(Label, afterWrite).Run(ct).ConfigureAwait(false)
            is EffResult<FlowUnit>.Failure recording
        )
          return recording.Error;
        return failure;
      }
    }
    if (cache is null)
      return null;
    if (cache.InvalidMark(Label) is not null)
      cache.ClearInvalid(Label);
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

  public FlowIO<object> LoadUntyped() => Load().Map(value => (object)value!);

  public FlowIO<FlowUnit> SaveUntyped(object data) => Save((FlowSource<T>)data);

  public FlowIO<string>? TryGetFingerprint() => _origin.TryGetFingerprint();

  public ISupportsBulkExport? TryGetBulkExport() => _origin.TryGetBulkExport();

  public ISupportsBulkImport? TryGetBulkImport() => _origin.TryGetBulkImport();

  /// <inheritdoc/>
  public ISupportsStagedLeftoverCleanup? TryGetStagedLeftoverCleanup() =>
    _origin.TryGetStagedLeftoverCleanup();
}
