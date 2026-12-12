using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Step;
using Flowthru.Validation.Runtime;

namespace Flowthru.Flow;

/// <summary>
/// The step <c>AddBulkTransfer(source.InPlace(), target.InPlace())</c> adds: a
/// native byte transfer whose input and output are the endpoints' in-place
/// views. No row enters .NET, so there is no row channel at all.
/// </summary>
/// <remarks>
/// Execution honors the endpoints' checks in place: the source's
/// <c>BeforeRead</c> checks by a separate read before the export opens; the
/// target's write checks on the staged import when its binding stages one,
/// otherwise its <c>AfterWrite</c> checks by a separate read once the import
/// committed.
/// </remarks>
/// <typeparam name="T">The row type the endpoints hold.</typeparam>
internal sealed class InPlaceTransferStep<T> : IStepNode, IBulkTransferEndpoint
  where T : notnull
{
  private static readonly string MachineryCodeVersion =
    "flowthru-inplace-transfer:"
    + (typeof(InPlaceTransferStep<>).Assembly.GetName().Version?.ToString() ?? "0.0.0.0");

  private readonly InPlaceView<IEnumerable<T>> _source;
  private readonly InPlaceView<IEnumerable<T>> _target;
  private readonly ISupportsBulkExport _export;
  private readonly ISupportsBulkImport _import;
  private readonly Lazy<Validated<PreFlightError, BulkTransferDecision>> _negotiation;

  /// <exception cref="InvalidOperationException">
  /// The source can't export or the target can't import natively.
  /// </exception>
  internal InPlaceTransferStep(
    string label,
    InPlaceView<IEnumerable<T>> source,
    InPlaceView<IEnumerable<T>> target
  )
  {
    Label = label;
    _source = source;
    _target = target;
    // Demanded now, so a missing opt-in fails where the flow is wired.
    _export = source.BulkExport;
    _import = target.BulkImport;
    _negotiation = new(
      () => BulkTransferNegotiation.NegotiateInPlace(label, source, _export, target, _import)
    );
    Inputs = [source];
    Outputs = [target];
  }

  /// <inheritdoc/>
  public string Label { get; }

  /// <inheritdoc/>
  public string FlowLabel { get; private set; } = string.Empty;

  /// <inheritdoc/>
  public void OnAddedToFlow(string flowLabel)
  {
    if (string.IsNullOrEmpty(FlowLabel))
      FlowLabel = flowLabel;
  }

  /// <inheritdoc/>
  public NodeTraits Traits { get; } = new();

  /// <inheritdoc/>
  public IReadOnlyList<IItem> Inputs { get; }

  /// <inheritdoc/>
  public IReadOnlyList<IItem> Outputs { get; }

  /// <inheritdoc/>
  /// <remarks>
  /// The transfer machinery's identity: the same source bytes always land as
  /// the same target rows, so an unchanged source with the target present
  /// skips like any other cached step.
  /// </remarks>
  public string? CodeVersion => MachineryCodeVersion;

  /// <inheritdoc/>
  public Caching.StepUncacheableReason? DeclaredUncacheableReason => null;

  /// <inheritdoc/>
  public string? DeclaredCacheIdentity => null;

  /// <inheritdoc/>
  public string? SourceLanguage => null;

  /// <inheritdoc/>
  /// <remarks>None of its own: the endpoints' items carry the services they touch.</remarks>
  public IReadOnlyList<ServiceDependency> ServiceDependencies => [];

  /// <inheritdoc/>
  public Validated<PreFlightError, BulkTransferDecision> Negotiation => _negotiation.Value;

  /// <inheritdoc/>
  public IItem Target => _target.Item;

  /// <inheritdoc/>
  public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());

  /// <inheritdoc/>
  /// <remarks>
  /// A failed negotiation surfaces as the pre-flight error it would have
  /// been, the backstop for hosts that run without validation.
  /// </remarks>
  public FlowIO<FlowUnit> Execute(StepRun run) =>
    Negotiation.Match(
      onValid: _ => _source.CheckBeforeRead(run).Bind(_ => Transfer(run.Run)),
      onInvalid: errors => FlowIO.Fail<FlowUnit>(new RuntimeError.PreFlightFailed(errors[0]))
    );

  private FlowIO<FlowUnit> Transfer(RunState run)
  {
    var source = $"InPlaceTransferStep[{Label}]";
    if (_target.Item is Item<IEnumerable<T>> { PermitsWrite: false })
      return FlowIO.Fail<FlowUnit>(
        new RuntimeError.ConstraintViolated(
          _target.Label,
          "BulkImport",
          nameof(ItemConstraints.ReadOnly)
        )
      );
    return InPlaceChecks.Write(
      run,
      _target.Item,
      BulkTransferBytePump.Transfer(_export, _import, source),
      _target.StagedBulkImport is { } staged
        ? () => BulkTransferBytePump.TransferStaged(_export, staged, source)
        : null,
      source
    );
  }
}
