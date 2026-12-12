using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.FUnit.Tests.Fixtures;
using Flowthru.Prelude;
using Flowthru.Step.Testing;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using Flowthru.Validation.Runtime;

namespace Flowthru.FUnit.Tests;

/// <summary>
/// Exercises the FUnit bulk-transfer affordance (issue #134):
/// <see cref="FUnitContext.NegotiateTransfer{T}"/> runs the same
/// pre-flight rung negotiation <c>AddBulkTransfer</c> performs, so a step
/// test can assert the selected rung — or the negotiation error — without
/// building a flow.
/// </summary>
[TestFixture]
[Category("FUnit")]
#pragma warning disable FU002 // FUnitContext subclass not guarded by #if FUNIT_ENABLED — this IS the test suite.
public class FUnitBulkTransferTests : FUnitContext
{
  [Test]
  public void NegotiateTransfer_HeterogeneousPair_ReportsStreamingRung()
  {
    var negotiation = NegotiateTransfer<NumberRow>(Streamable("numbers"), Sinkable("numbers-copy"));

    Assert.That(negotiation.IsValid, Is.True);
    var decision = ((Validated<PreFlightError, BulkTransferDecision>.Valid)negotiation).Value;
    Assert.That(
      decision.Rung,
      Is.EqualTo(BulkTransferRung.Streaming),
      "A pair with no native capabilities must negotiate the streaming fallback."
    );
    Assert.That(
      decision.Reason,
      Does.Contain("streaming fallback"),
      "The reported rung must carry its selection rationale."
    );
  }

  [Test]
  public void NegotiateTransfer_WithNoExecutableRung_SurfacesThePreFlightError()
  {
    var negotiation = NegotiateTransfer<NumberRow>(
      Streamable("numbers"),
      Streamable("numbers-copy")
    );

    Assert.That(
      negotiation.IsValid,
      Is.False,
      "A target that neither imports natively nor sinks a stream leaves no rung to run."
    );
    var errors = ((Validated<PreFlightError, BulkTransferDecision>.Invalid)negotiation).Errors;
    Assert.That(errors.Single(), Is.InstanceOf<PreFlightError.BulkTransferRungUnavailable>());
  }

  // ---------------------------------------------------------------------------
  // Declared items: a source opted into .Streamable() and a target opted into
  // .StreamingSink(), the minimum shape the streaming rung's feasibility
  // checks read. A capability exists only because a declaration opts in.
  // ---------------------------------------------------------------------------

  private static IItem<IEnumerable<NumberRow>> Streamable(string label) =>
    TestItems.Capable(
      label,
      new MemoryStorageAdapter<IEnumerable<NumberRow>>(),
      streaming: new EmptyStream()
    );

  private static IItem<IEnumerable<NumberRow>> Sinkable(string label) =>
    TestItems.Capable(
      label,
      new MemoryStorageAdapter<IEnumerable<NumberRow>>(),
      sink: new RecordingSinkTarget()
    );

  private sealed class EmptyStream : ISupportsStreamingView<NumberRow>
  {
    public FlowSource<NumberRow> OpenStreamingSource() =>
      FlowSource.FromEnumerable(Array.Empty<NumberRow>());
  }

  private sealed class RecordingSinkTarget : ISupportsStreamingSink<NumberRow>
  {
    public IFlowSink<NumberRow> OpenStreamingSink() => new RecordingSink<NumberRow>();
  }
}
