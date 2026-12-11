using Flowthru.Data.Quality;
using Flowthru.Data.Storage;

namespace Flowthru.Data.Catalog;

/// <summary>
/// The read side of an on-DAG bulk transfer step — a streaming view over
/// the transfer's source item, created by
/// <c>FlowBuilder.AddBulkTransfer(...)</c>. <see cref="Load"/> opens the
/// stream the selected rung reads from; every node-level concern (label,
/// existence, inspection, fingerprint, service dependencies) delegates to
/// the origin item, so the transfer step inherits the source endpoint's
/// conflict keys and cache identity for free.
/// </summary>
/// <typeparam name="T">The row type moving through the transfer.</typeparam>
internal sealed class BulkTransferSourceItem<T> : IReadOnlyItem<FlowSource<T>>, IHasBuiltinChecks
  where T : notnull
{
  private readonly IItem<IEnumerable<T>> _origin;
  private readonly Lazy<Validated<PreFlightError, BulkTransferDecision>> _negotiation;

  internal BulkTransferSourceItem(
    IItem<IEnumerable<T>> origin,
    Lazy<Validated<PreFlightError, BulkTransferDecision>> negotiation
  )
  {
    _origin = origin ?? throw new ArgumentNullException(nameof(origin));
    _negotiation = negotiation ?? throw new ArgumentNullException(nameof(negotiation));
  }

  public string Label => _origin.Label;

  // The native rung reads the origin's stored data in place; the streaming
  // rung pulls its rows.
  ItemChecking IItem.Checking => new(_origin.Checking.Declared, PathOf(_negotiation.Value));

  /// <summary>How a transfer negotiated to <paramref name="negotiation"/> touches its endpoints.</summary>
  internal static AccessPath PathOf(Validated<PreFlightError, BulkTransferDecision> negotiation) =>
    negotiation
      is Validated<PreFlightError, BulkTransferDecision>.Valid
      {
        Value.Rung: BulkTransferRung.Streaming,
      }
      ? new AccessPath.Streamed()
      : new AccessPath.InPlace();

  public NodeTraits Traits => _origin.Traits;
  public Type DataType => typeof(FlowSource<T>);
  public bool HasEfficientCount => _origin.HasEfficientCount;
  public string? StorageKind => _origin.StorageKind;
  public IReadOnlyList<ServiceDependency> ServiceDependencies => _origin.ServiceDependencies;

  /// <summary>
  /// Open the stream for the negotiated rung. A failed negotiation
  /// surfaces here as the pre-flight error it would have been — the
  /// backstop for hosts that run with validation off.
  /// </summary>
  /// <remarks>
  /// <para>
  /// On the streaming rung the origin's <c>BeforeRead</c> checks judge the
  /// rows as they're pulled, as through <c>.AsStream()</c>.
  /// </para>
  /// <para>
  /// On the native rung, no rows flow through the DAG at all — the
  /// target endpoint's <c>Save</c> pumps provider-native bytes directly —
  /// so the origin's <c>BeforeRead</c> checks run first, on a separate
  /// read, and this returns a sentinel <see cref="FlowSource{T}"/> that fails
  /// loudly if anything ever compiles it. A pulled sentinel means
  /// negotiation and execution drifted apart, which must surface as an
  /// invariant violation rather than silently transferring nothing.
  /// </para>
  /// </remarks>
  public FlowIO<FlowSource<T>> Load() =>
    _negotiation.Value.Match(
      onValid: decision =>
        decision.Rung switch
        {
          BulkTransferRung.Streaming => BulkTransferNegotiation.ResolveStreamingView(_origin)
            is { } view
            ? Step.StepInputs.RefuseIfInvalid<FlowSource<T>>(_origin.Label)
              ?? (
                _origin is Item<IEnumerable<T>> { HasChecks: true } declared
                  ? declared.JudgeStreamAt(CheckAt.BeforeRead, view.OpenStreamingSource())
                  : FlowIO.Pure(view.OpenStreamingSource())
              )
            : FlowIO.Fail<FlowSource<T>>(
              new RuntimeError.InvariantViolated(
                $"BulkTransferSourceItem[{Label}].Load",
                "negotiation selected the streaming rung but the source no longer resolves a "
                  + "streaming view — negotiation and execution must probe identically."
              )
            ),
          BulkTransferRung.Native => InPlaceChecks
            .BeforeRead(_origin)
            .Map(_ =>
              FlowSource.Lift<T>(_ =>
                throw new InvalidOperationException(
                  $"Bulk transfer '{Label}' negotiated the native rung: bytes move provider-side "
                    + "and the row channel is a sentinel that must never be compiled. Pulling it "
                    + "means rung selection and execution drifted apart."
                )
              )
            ),
          _ => FlowIO.Fail<FlowSource<T>>(
            new RuntimeError.InvariantViolated(
              $"BulkTransferSourceItem[{Label}].Load",
              $"negotiation selected rung '{decision.Rung}', which this version cannot execute."
            )
          ),
        },
      onInvalid: errors => FlowIO.Fail<FlowSource<T>>(new RuntimeError.PreFlightFailed(errors[0]))
    );

  public FlowIO<FlowUnit> Save(FlowSource<T> data) =>
    FlowIO.Fail<FlowUnit>(
      new RuntimeError.External(
        $"BulkTransferSourceItem[{Label}].Save",
        new InvalidOperationException(
          $"Bulk transfer source '{Label}' is a read-only view. "
            + "Write through the origin item instead."
        )
      )
    );

  public FlowIO<bool> Exists() => _origin.Exists();

  public BuiltinCheckSet Builtins => BuiltinCheckRuns.DeclaredBy(_origin);

  public FlowIO<BuiltinCheckRun> RunBuiltinChecks(BuiltinProbe probe, int sampleSize = 100) =>
    BuiltinCheckRuns.Of(_origin, probe, sampleSize);

  public FlowIO<ValidationResult> Validate() => _origin.Validate();

  public FlowIO<object> LoadUntyped() => Load().Map(value => (object)value!);

  public FlowIO<FlowUnit> SaveUntyped(object data) => Save((FlowSource<T>)data);

  public FlowIO<string>? TryGetFingerprint() => _origin.TryGetFingerprint();

  public ISupportsBulkExport? TryGetBulkExport() => _origin.TryGetBulkExport();

  public ISupportsBulkImport? TryGetBulkImport() => _origin.TryGetBulkImport();

  /// <inheritdoc/>
  public ISupportsStagedLeftoverCleanup? TryGetStagedLeftoverCleanup() =>
    _origin.TryGetStagedLeftoverCleanup();
}
