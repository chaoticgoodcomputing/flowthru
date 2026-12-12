using Flowthru.Data.Catalog;

namespace Flowthru.Flow;

/// <summary>
/// Intent-level bulk transfer helper on <see cref="FlowBuilder"/> — the
/// homogeneous-movement sibling of
/// <see cref="FlowBuilderStreamingExtensions.AddBulkLoad{T}"/>.
/// </summary>
public static class FlowBuilderBulkTransferExtensions
{
  /// <summary>
  /// Move the contents of one catalog item to another as an <em>on-DAG</em>
  /// identity step, so the transfer participates in scheduling, caching,
  /// pre-flight, and the metadata graph like any other step — and inherits
  /// the conflict keys of <em>both</em> endpoint items. The Flow developer
  /// writes intent — <c>AddBulkTransfer(orders, warehouseOrders)</c> — and
  /// pre-flight selects the execution rung: a probe of both endpoints'
  /// bulk capabilities picks the fastest compatible path, reporting the
  /// selection (and any downgrade to the streaming fallback) in the run's
  /// validation output. A pairing with no executable rung fails
  /// pre-flight instead of silently taking a slow path.
  /// </summary>
  /// <remarks>
  /// To require the native path, pass the endpoints' in-place views instead:
  /// <c>AddBulkTransfer(orders.InPlace(), warehouseOrders.InPlace())</c>.
  /// </remarks>
  /// <typeparam name="T">The row type moving from source to target.</typeparam>
  /// <param name="builder">The flow builder.</param>
  /// <param name="source">The source item to move data from.</param>
  /// <param name="target">The target item to land data in.</param>
  /// <param name="label">
  /// Optional step label; defaults to
  /// <c>BulkTransfer_{source.Label}_to_{target.Label}</c>.
  /// </param>
  public static FlowBuilder AddBulkTransfer<T>(
    this FlowBuilder builder,
    IItem<IEnumerable<T>> source,
    IItem<IEnumerable<T>> target,
    string? label = null
  )
    where T : notnull
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (source is null)
      throw new ArgumentNullException(nameof(source));
    if (target is null)
      throw new ArgumentNullException(nameof(target));

    // One negotiation per transfer, computed lazily and shared by both
    // endpoints: pre-flight forces it (and reports it); the endpoints
    // re-read the same cached verdict at execution time, so selection and
    // execution can never disagree.
    var stepLabel = label ?? BulkTransferNegotiation.DefaultStepLabel(source, target);
    var negotiation = new Lazy<Validated<PreFlightError, BulkTransferDecision>>(
      () => BulkTransferNegotiation.Negotiate(source, target, stepLabel)
    );

    return builder.AddStep<FlowSource<T>, FlowSource<T>>(
      label: stepLabel,
      transform: static s => s,
      inputs: new BulkTransferSourceItem<T>(source, negotiation),
      // The target endpoint also holds the source item: the native rung
      // pumps bytes from the source's bulk-export channel inside the
      // target's Save, re-probing both capabilities exactly as
      // negotiation did.
      outputs: new BulkTransferTargetItem<T>(target, source, negotiation)
    );
  }

  /// <summary>
  /// Move the contents of one catalog item to another natively, engine-side:
  /// the source store exports its rows in its own bulk format (a Postgres
  /// binary <c>COPY … TO</c>) and the target store imports them (<c>COPY …
  /// FROM</c>), so no row enters .NET. The step's input and output are the
  /// endpoints' in-place views.
  /// </summary>
  /// <remarks>
  /// <para>
  /// The source's declaration must opt into <c>.BulkExportable()</c> and the
  /// target's into <c>.BulkImportable()</c>; FT1414 reports a missing opt-in
  /// at design time. A pairing whose provider or wire format differ, or a
  /// source that declines to export (it reads only part of its store), fails
  /// pre-flight rather than falling back to streaming.
  /// </para>
  /// <para>
  /// The endpoints' checks are honored in place: the source's
  /// <c>BeforeRead</c> checks by a separate read before the export; the
  /// target's write checks on the staged import when its binding stages one
  /// (judged before the import is published), otherwise its <c>AfterWrite</c>
  /// checks by a separate read afterwards. A <c>BeforeWrite</c> check asked
  /// for explicitly on a target that can't stage the import fails pre-flight.
  /// </para>
  /// </remarks>
  /// <typeparam name="T">The row type moving from source to target.</typeparam>
  /// <param name="builder">The flow builder.</param>
  /// <param name="source">The source item's in-place view, <c>source.InPlace()</c>.</param>
  /// <param name="target">The target item's in-place view, <c>target.InPlace()</c>.</param>
  /// <param name="label">
  /// Optional step label; defaults to
  /// <c>BulkTransfer_{source.Label}_to_{target.Label}</c>.
  /// </param>
  /// <exception cref="InvalidOperationException">
  /// The source can't export or the target can't import natively.
  /// </exception>
  public static FlowBuilder AddBulkTransfer<T>(
    this FlowBuilder builder,
    [DemandsCapability(ItemCapability.BulkExportable)] InPlaceView<IEnumerable<T>> source,
    [DemandsCapability(ItemCapability.BulkImportable)] InPlaceView<IEnumerable<T>> target,
    string? label = null
  )
    where T : notnull
  {
    if (builder is null)
      throw new ArgumentNullException(nameof(builder));
    if (source is null)
      throw new ArgumentNullException(nameof(source));
    if (target is null)
      throw new ArgumentNullException(nameof(target));

    return builder.Add(
      new InPlaceTransferStep<T>(
        label ?? BulkTransferNegotiation.DefaultStepLabel(source, target),
        source,
        target
      )
    );
  }
}
