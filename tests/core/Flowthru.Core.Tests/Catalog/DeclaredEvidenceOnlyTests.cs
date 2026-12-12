using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using Flowthru.Flow;
using Flowthru.Prelude;
using Flowthru.Tests.Kits.Catalog;
using Flowthru.Validation.PreFlight;
using static Flowthru.Core.Tests.Flow.AddBulkTransferTests;
using TestRow = Flowthru.Core.Tests.Storage.TestRow;

namespace Flowthru.Core.Tests.Catalog;

/// <summary>
/// <see cref="IItem"/> isn't an extension surface: a capability exists only
/// because a catalog item's declaration opted into it. An item of another
/// kind that implements a capability interface itself gets nothing from it,
/// and a declared item gets nothing from its adapter's type.
/// </summary>
[TestFixture]
[Category("Catalog")]
public class DeclaredEvidenceOnlyTests
{
  [Test]
  public void InPlace_OnAnItemACatalogDidntDeclare_Throws_EvenWhenItLocatesItsBytes()
  {
    var item = new SelfLocatingItem("orders");

    var ex = Assert.Throws<InvalidOperationException>(() => item.InPlace());

    Assert.That(
      ex!.Message,
      Does.Contain("'orders'").And.Contain("not an item a catalog declared")
    );
  }

  [Test]
  public void Negotiate_ASinkTheTargetItemImplementsItself_IsNotEvidence()
  {
    var source = new StubStreamingSource<TestRow>("orders").Item;
    var target = new SelfSinkingItem("warehouse");

    var negotiation = BulkTransferNegotiation.Negotiate(source, target);

    var error = (PreFlightError.BulkTransferRungUnavailable)
      ((Validated<PreFlightError, BulkTransferDecision>.Invalid)negotiation).Errors.Single();
    Assert.That(error.Detail, Does.Contain("'warehouse'").And.Contain(".StreamingSink()"));
  }

  [Test]
  public void Negotiate_AStreamTheSourceItemImplementsItself_IsNotEvidence()
  {
    var source = new SelfStreamingItem("orders");
    var target = new StubSinkTarget<TestRow>("warehouse").Item;

    var negotiation = BulkTransferNegotiation.Negotiate(source, target);

    var error = (PreFlightError.BulkTransferRungUnavailable)
      ((Validated<PreFlightError, BulkTransferDecision>.Invalid)negotiation).Errors.Single();
    Assert.That(error.Detail, Does.Contain("'orders'").And.Contain(".Streamable()"));
  }

  [Test]
  public void Negotiate_TheNativeRung_NeedsTheDeclaredOptIns_NotTheAdaptersType()
  {
    var export = new StubBulkExport("postgresql", "pgcopy-binary");
    var import = new StubBulkImport("postgresql", "pgcopy-binary");
    // The adapters export and import natively, but neither item declares it.
    var undeclared = BulkTransferNegotiation.Negotiate(
      TestItems.Capable("orders", new NativeAdapter(export, import), streaming: Rows()),
      TestItems.Capable("warehouse", new NativeAdapter(export, import), sink: Sink())
    );
    var declared = BulkTransferNegotiation.Negotiate(
      TestItems.Capable("orders", new NativeAdapter(export, import), bulkExport: export),
      TestItems.Capable("warehouse", new NativeAdapter(export, import), bulkImport: import)
    );

    var fallback = ((Validated<PreFlightError, BulkTransferDecision>.Valid)undeclared).Value;
    Assert.That(fallback.Rung, Is.EqualTo(BulkTransferRung.Streaming));
    Assert.That(
      fallback.Reason,
      Does.Contain("isn't declared .BulkExportable()")
        .And.Contain("isn't declared .BulkImportable()")
    );
    Assert.That(
      ((Validated<PreFlightError, BulkTransferDecision>.Valid)declared).Value.Rung,
      Is.EqualTo(BulkTransferRung.Native)
    );
  }

  [Test]
  public void Negotiate_AWriteOnlySource_HasNoDeclaredExport()
  {
    var export = new StubBulkExport("postgresql", "pgcopy-binary");
    var import = new StubBulkImport("postgresql", "pgcopy-binary");

    var negotiation = BulkTransferNegotiation.Negotiate(
      TestItems.Capable(
        "orders",
        new NativeAdapter(export, import),
        bulkExport: export,
        declare: a => a.WriteOnly()
      ),
      TestItems.Capable("warehouse", new NativeAdapter(export, import), bulkImport: import)
    );

    Assert.That(negotiation.IsValid, Is.False);
  }

  // ── Publishing: Core picks the rung, from the binding's halves ─────────

  public sealed class BulkStagedCatalog : CatalogAbstract
  {
    public IItem<IEnumerable<TestRow>> Input =>
      Declare(Item.Of<IEnumerable<TestRow>>("Input").Bind(b => b.Memory()));

    // No .BulkExportable() / .BulkImportable(): the publish rung isn't
    // something the Catalog Developer asks for.
    public IItem<IEnumerable<TestRow>> Orders =>
      Declare(
        Item.Of<IEnumerable<TestRow>>("Orders")
          .Staged(_ => new BulkStore("orders_staging"))
          .Bind(_ => new BulkStore("orders"))
      );
  }

  [Test]
  public void Publish_TakesItsNativeBulkRung_FromTheBindingsHalves_WithoutOptIns()
  {
    var catalog = new BulkStagedCatalog();
    var flow = FlowBuilder.CreateFlow(
      "main",
      p => p.AddStep("copy", (IEnumerable<TestRow> r) => r, catalog.Input, catalog.Orders)
    );

    var decision = (
      (Validated<PreFlightError, IReadOnlyList<PublishDecision>>.Valid)
        ((PublishStep)flow.Steps.Single(s => s is PublishStep)).Negotiation
    ).Value.Single();

    Assert.That(decision.Rung, Is.EqualTo(PublishRung.Native));
    Assert.That(decision.Reason, Does.Contain("capability pair matched (test/bytes)"));
  }

  /// <summary>A store whose medium half exports and imports natively.</summary>
  public sealed record BulkStore(string Table)
    : StoreBinding<IEnumerable<TestRow>, BulkStore>,
      IWritableFormat,
      IWritableMedium,
      IBulkExportBinding,
      IBulkImportBinding
  {
    protected override BulkStore Self => this;

    public override string Format => "bulk-store";

    public override IReadOnlyDictionary<string, string> Values =>
      new Dictionary<string, string> { ["Table"] = Table };

    public override IReadOnlyList<string> AcceptedKeys => [];

    public override BulkStore WithValues(IReadOnlyDictionary<string, string> values) => this;

    public override IStorageAdapter<IEnumerable<TestRow>> CreateAdapter(BindingContext context) =>
      new MemoryStorageAdapter<IEnumerable<TestRow>>();

    public ISupportsBulkExport CreateBulkExport(BindingContext context) =>
      new StubBulkExport("test", "bytes");

    public ISupportsBulkImport CreateBulkImport(BindingContext context) =>
      new StubBulkImport("test", "bytes");
  }

  private static ISupportsStreamingView<TestRow> Rows() => new StubStreamingSource<TestRow>("rows");

  private static ISupportsStreamingSink<TestRow> Sink() => new StubSinkTarget<TestRow>("sink");

  /// <summary>A store whose adapter type exports and imports natively.</summary>
  private sealed class NativeAdapter(ISupportsBulkExport export, ISupportsBulkImport import)
    : StubAdapter<TestRow>([]),
      ISupportsBulkExport,
      ISupportsBulkImport
  {
    public string BulkProvider => export.BulkProvider;

    public string BulkWireFormat => export.BulkWireFormat;

    public bool SupportsBulkExport => export.SupportsBulkExport;

    public FlowIO<Stream> OpenBulkExport() => export.OpenBulkExport();

    public FlowIO<BulkImportChannel> OpenBulkImport() => import.OpenBulkImport();
  }

  /// <summary>An <see cref="IItem"/> no catalog declared, which locates its own bytes.</summary>
  private sealed class SelfLocatingItem(string label) : BareItem(label), ISupportsByteLocation
  {
    public FlowIO<ByteLocation> LocateBytes() =>
      FlowIO.Pure<ByteLocation>(new ByteLocation.LocalFile("/tmp/orders.bin"));
  }

  /// <summary>An <see cref="IItem"/> no catalog declared, which streams its own rows.</summary>
  private sealed class SelfStreamingItem(string label)
    : BareItem(label),
      ISupportsStreamingView<TestRow>
  {
    public FlowSource<TestRow> OpenStreamingSource() => FlowSource.FromEnumerable<TestRow>([]);
  }

  /// <summary>An <see cref="IItem"/> no catalog declared, which takes rows through its own sink.</summary>
  private sealed class SelfSinkingItem(string label)
    : BareItem(label),
      ISupportsStreamingSink<TestRow>
  {
    public IFlowSink<TestRow> OpenStreamingSink() => new RecordingSink<TestRow>(2);
  }

  private abstract class BareItem(string label) : IItem<IEnumerable<TestRow>>
  {
    public string Label { get; } = label;

    public NodeTraits Traits => new();

    public Type DataType => typeof(IEnumerable<TestRow>);

    public IReadOnlyList<Flowthru.Validation.Runtime.ServiceDependency> ServiceDependencies => [];

    public StorageFacets StorageFacets => StorageFacets.None;

    Flowthru.Data.Quality.ItemChecking IItem.Checking => Flowthru.Data.Quality.ItemChecking.None;

    public FlowIO<IEnumerable<TestRow>> Load() => FlowIO.Pure<IEnumerable<TestRow>>([]);

    public FlowIO<FlowUnit> Save(IEnumerable<TestRow> data) => FlowIO.Pure(FlowUnit.Default);

    public FlowIO<bool> Exists() => FlowIO.Pure(true);

    public FlowIO<ValidationResult> Validate() => FlowIO.Pure(ValidationResult.Success());
  }
}
