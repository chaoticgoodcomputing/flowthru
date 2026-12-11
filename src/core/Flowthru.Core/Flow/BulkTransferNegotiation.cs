using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;

namespace Flowthru.Flow;

/// <summary>
/// The execution rung a bulk transfer runs on, selected at pre-flight by
/// <see cref="BulkTransferNegotiation.Negotiate{T}"/>.
/// </summary>
public enum BulkTransferRung
{
  /// <summary>
  /// The row-level fallback: the source streams a
  /// <see cref="FlowSource{T}"/> into the target's
  /// <see cref="IFlowSink{T}"/> in O(batch) memory. Always the bottom
  /// rung — correct for any pairing whose endpoints can stream and sink,
  /// but pays row-at-a-time marshalling costs a native pairing avoids.
  /// </summary>
  Streaming,

  /// <summary>
  /// A provider-native byte passthrough between a paired
  /// <see cref="ISupportsBulkExport"/> source and
  /// <see cref="ISupportsBulkImport"/> target (same provider, same wire
  /// format) — e.g. a Postgres source's binary <c>COPY TO</c> pumped
  /// straight into a Postgres target's binary <c>COPY FROM</c>. Selected
  /// whenever the pair matches; transfer bytes never materialise as CLR
  /// rows, and the import side finalizes transactionally (a failed
  /// transfer rolls the target back).
  /// </summary>
  Native,
}

/// <summary>
/// The outcome of pre-flight rung negotiation for one bulk transfer step:
/// which rung was selected and, in <see cref="Reason"/>, why — including
/// the capability-pair status, so a downgrade to the streaming fallback is
/// visible in the validated plan rather than silent.
/// </summary>
/// <param name="StepLabel">The transfer step the decision belongs to.</param>
/// <param name="Rung">The selected execution rung.</param>
/// <param name="Reason">Human-readable selection rationale.</param>
public sealed record BulkTransferDecision(string StepLabel, BulkTransferRung Rung, string Reason);

/// <summary>
/// Pre-flight rung negotiation for
/// <see cref="FlowBuilderBulkTransferExtensions.AddBulkTransfer{T}(FlowBuilder, IItem{IEnumerable{T}}, IItem{IEnumerable{T}}, string?)"/>:
/// probe both endpoints' capabilities, check pair compatibility, and
/// select an execution rung — or fail with an accumulated
/// <see cref="PreFlightError.BulkTransferRungUnavailable"/> when no rung
/// can execute the pairing.
/// </summary>
/// <remarks>
/// <para>
/// Negotiation is deliberately zero-I/O: it reads capability interfaces
/// and their identity metadata but never opens a channel, so it runs in
/// the hermetic pre-flight tier and an offline smoke test still sees an
/// impossible transfer. The same function backs the transfer step's
/// runtime endpoints, so what pre-flight reports is — by construction —
/// what the step executes.
/// </para>
/// </remarks>
public static class BulkTransferNegotiation
{
  /// <summary>
  /// Negotiate the execution rung for a <paramref name="source"/> →
  /// <paramref name="target"/> transfer. Valid results carry the selected
  /// rung and its rationale; Invalid results accumulate one
  /// <see cref="PreFlightError.BulkTransferRungUnavailable"/> per unmet
  /// requirement so the user sees every problem at once.
  /// </summary>
  /// <typeparam name="T">The row type moving from source to target.</typeparam>
  /// <param name="source">The transfer's source item.</param>
  /// <param name="target">The transfer's target item.</param>
  /// <param name="stepLabel">
  /// The transfer step's label, reported on the decision and any errors.
  /// Defaults to the label <c>AddBulkTransfer</c> derives from the
  /// endpoint items.
  /// </param>
  public static Validated<PreFlightError, BulkTransferDecision> Negotiate<T>(
    IItem<IEnumerable<T>> source,
    IItem<IEnumerable<T>> target,
    string? stepLabel = null
  )
    where T : notnull
  {
    if (source is null)
      throw new ArgumentNullException(nameof(source));
    if (target is null)
      throw new ArgumentNullException(nameof(target));

    var label = stepLabel ?? DefaultStepLabel(source, target);

    // Capability-pair probe over the declared evidence (.BulkExportable() on
    // the source, .BulkImportable() on the target) and its identity metadata
    // only; no channel is opened. The status string rides into the
    // decision's Reason so the pairing verdict is always visible, whichever
    // way selection goes.
    if (
      Native(
        label,
        source,
        DeclaredBulkExport(source),
        target,
        ResolveBulkImport(target),
        out var pairStatus
      ) is
      { } native
    )
      return Validated<PreFlightError, BulkTransferDecision>.Pure(native);

    // Streaming-fallback feasibility. The two requirements are
    // independent, so they accumulate rather than short-circuit — a
    // pairing that can neither stream nor sink reports both at once.
    var errors = new List<PreFlightError>();
    if (ResolveStreamingView(source) is null)
    {
      errors.Add(
        new PreFlightError.BulkTransferRungUnavailable(
          label,
          $"the streaming fallback needs a streaming-capable source, but '{source.Label}' cannot "
            + "stream reads. Declare it .Streamable() (every binding's format must stream), or "
            + "wire an ordinary step for the eager path."
        )
      );
    }
    if (ResolveStreamingSink(target) is null)
    {
      errors.Add(
        new PreFlightError.BulkTransferRungUnavailable(
          label,
          $"the streaming fallback needs a sink-capable target, but '{target.Label}' cannot "
            + "receive a batch sink. Declare it .StreamingSink() (every binding must stream "
            + "writes), or wire an ordinary step for the eager path."
        )
      );
    }
    if (errors.Count > 0)
    {
      return Validated<PreFlightError, BulkTransferDecision>.Fail(errors);
    }

    return Validated<PreFlightError, BulkTransferDecision>.Pure(
      new BulkTransferDecision(
        label,
        BulkTransferRung.Streaming,
        $"streaming fallback selected — {pairStatus}"
      )
    );
  }

  /// <summary>
  /// Negotiate an in-place transfer, which runs natively or not at all: the
  /// native rung when the source's export and the target's import pair (same
  /// provider and wire format, and the source doesn't decline), otherwise a
  /// <see cref="PreFlightError.BulkTransferRungUnavailable"/> naming the
  /// pairing. There is no streaming fallback: the Flow Developer asked for
  /// the transfer in place.
  /// </summary>
  internal static Validated<PreFlightError, BulkTransferDecision> NegotiateInPlace(
    string label,
    IItem source,
    ISupportsBulkExport export,
    IItem target,
    ISupportsBulkImport import
  ) =>
    Native(label, source, export, target, import, out var pairStatus) is { } native
      ? Validated<PreFlightError, BulkTransferDecision>.Pure(native)
      : Validated<PreFlightError, BulkTransferDecision>.Fail(
        new PreFlightError.BulkTransferRungUnavailable(
          label,
          $"an in-place transfer runs natively, but {pairStatus}. Pair the endpoints on the "
            + "same provider-native capability (equal provider and wire format), or pass the "
            + "items themselves to AddBulkTransfer to allow the streaming fallback."
        )
      );

  /// <summary>
  /// The native decision when <paramref name="declared"/> exports and
  /// <paramref name="import"/> pairs with it; otherwise <c>null</c>, with
  /// <paramref name="pairStatus"/> saying why not.
  /// </summary>
  internal static BulkTransferDecision? Native(
    string label,
    IItem source,
    ISupportsBulkExport? declared,
    IItem target,
    ISupportsBulkImport? import,
    out string pairStatus
  )
  {
    var export = declared is { SupportsBulkExport: true } ? declared : null;
    if (export is null || import is null)
    {
      var exportStatus =
        export is not null
          ? $"source '{source.Label}' exports {export.BulkProvider}/{export.BulkWireFormat}"
        : declared is null ? $"source '{source.Label}' isn't declared .BulkExportable()"
        : $"source '{source.Label}' declines bulk export (it reads only part of what it stores)";
      var importStatus = import is null
        ? $"target '{target.Label}' isn't declared .BulkImportable()"
        : $"target '{target.Label}' imports {import.BulkProvider}/{import.BulkWireFormat}";
      pairStatus = $"no native capability pair ({exportStatus}; {importStatus})";
      return null;
    }
    if (
      !string.Equals(export.BulkProvider, import.BulkProvider, StringComparison.Ordinal)
      || !string.Equals(export.BulkWireFormat, import.BulkWireFormat, StringComparison.Ordinal)
    )
    {
      pairStatus =
        $"capability pair incompatible (source '{source.Label}' exports "
        + $"{export.BulkProvider}/{export.BulkWireFormat}; target '{target.Label}' imports "
        + $"{import.BulkProvider}/{import.BulkWireFormat})";
      return null;
    }
    // Matched pair — the native rung executes it as a provider-native byte
    // passthrough. Naming the pairing keeps the selection just as visible as
    // a downgrade would be.
    pairStatus = $"capability pair matched ({export.BulkProvider}/{export.BulkWireFormat})";
    return new BulkTransferDecision(
      label,
      BulkTransferRung.Native,
      $"native rung selected — {pairStatus}"
    );
  }

  /// <summary>
  /// The step label <c>AddBulkTransfer</c> derives when the caller does
  /// not supply one.
  /// </summary>
  internal static string DefaultStepLabel(IItem source, IItem target) =>
    $"BulkTransfer_{source.Label}_to_{target.Label}";

  /// <summary>
  /// The native export <paramref name="source"/>'s declaration opted into
  /// (<c>.BulkExportable()</c>), or null when it didn't, declines to export
  /// (<see cref="ISupportsBulkExport.SupportsBulkExport"/>), or is declared
  /// <c>.WriteOnly()</c>. Negotiation and the native rung's execution both
  /// probe through it.
  /// </summary>
  internal static ISupportsBulkExport? ResolveBulkExport(IItem source) =>
    DeclaredBulkExport(source) is { SupportsBulkExport: true } export ? export : null;

  private static ISupportsBulkExport? DeclaredBulkExport(IItem source) =>
    source is IDeclaredItem { PermitsRead: true } item
      ? item.Capabilities.Get<ISupportsBulkExport>(ItemCapability.BulkExportable)
      : null;

  /// <summary>
  /// The native import <paramref name="target"/>'s declaration opted into
  /// (<c>.BulkImportable()</c>), or null when it didn't. Withheld, like the
  /// streaming sink, when the item is declared <c>.ReadOnly()</c>, so the
  /// restriction can't be bypassed.
  /// </summary>
  internal static ISupportsBulkImport? ResolveBulkImport(IItem target) =>
    target is IDeclaredItem { PermitsWrite: true } item
      ? item.Capabilities.Get<ISupportsBulkImport>(ItemCapability.BulkImportable)
      : null;

  /// <summary>
  /// The streaming read <paramref name="source"/>'s declaration opted into
  /// (<c>.Streamable()</c>), as <c>.AsStream()</c> requires, or null when it
  /// didn't or is declared <c>.WriteOnly()</c>. Only a catalog's own items
  /// have one: an item of another kind has no capabilities, whatever
  /// interfaces it implements.
  /// </summary>
  internal static ISupportsStreamingView<T>? ResolveStreamingView<T>(IItem<IEnumerable<T>> source)
    where T : notnull =>
    source is IDeclaredItem { PermitsRead: true } item
      ? item.Capabilities.Get<ISupportsStreamingView<T>>(ItemCapability.Streamable)
      : null;

  /// <summary>
  /// The streaming write <paramref name="target"/>'s declaration opted into
  /// (<c>.StreamingSink()</c>, which also requires a writable medium), or null
  /// when it didn't. Withheld, like the bulk import, when the item is
  /// declared <c>.ReadOnly()</c>, so the restriction can't be bypassed.
  /// </summary>
  internal static ISupportsStreamingSink<T>? ResolveStreamingSink<T>(IItem<IEnumerable<T>> target)
    where T : notnull =>
    target is IDeclaredItem { PermitsWrite: true } item
      ? item.Capabilities.Get<ISupportsStreamingSink<T>>(ItemCapability.StreamingSink)
      : null;
}

/// <summary>
/// Framework-internal window onto a bulk transfer step's negotiation,
/// implemented by the target endpoint item
/// <c>AddBulkTransfer</c> wires as the step's output, or by the in-place
/// transfer step itself. The pre-flight pipeline folds negotiation failures
/// into the aggregate, and the host reports the selected rung in the run's
/// validation output.
/// </summary>
internal interface IBulkTransferEndpoint
{
  /// <summary>The (lazily computed, cached) negotiation outcome for this transfer.</summary>
  Validated<PreFlightError, BulkTransferDecision> Negotiation { get; }

  /// <summary>The target item the transfer writes.</summary>
  IItem Target { get; }
}

/// <summary>Finds the bulk transfers of a flow's steps.</summary>
internal static class BulkTransferEndpoints
{
  /// <summary>
  /// The bulk transfer <paramref name="step"/> runs, if any: the step itself
  /// (an in-place transfer) or one of its outputs (a transfer between items).
  /// </summary>
  public static IEnumerable<IBulkTransferEndpoint> Of(Step.IStepNode step) =>
    (step is IBulkTransferEndpoint own ? [own] : Enumerable.Empty<IBulkTransferEndpoint>()).Concat(
      step.Outputs.OfType<IBulkTransferEndpoint>()
    );

  /// <summary>
  /// <c>true</c> when the transfer's target is read-only by its binding: the
  /// step already fails pre-flight for writing it (FT3013), which says why,
  /// so the negotiation's own verdict would report the same mistake twice.
  /// </summary>
  public static bool TargetIsReadOnly(IBulkTransferEndpoint endpoint) =>
    endpoint.Target is IHasBindingTraits { BindingTraits.ReadOnlyReason: not null };
}
