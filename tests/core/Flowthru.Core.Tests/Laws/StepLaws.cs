using Flowthru.Core.Tests.Flow;
using Flowthru.Core.Tests.Storage;
using Flowthru.Data.Catalog;
using Flowthru.Flow;
using Flowthru.Step;
using Flowthru.Tests.Kits;
using Flowthru.Tests.Kits.Step;

namespace Flowthru.Core.Tests.Laws;

/// <summary>
/// Runs <see cref="IStepNodeLaws"/> against the in-place transfer step, between
/// two endpoints whose bulk capabilities pair (one exports and one imports the
/// same wire format).
/// </summary>
[LawsSubject(typeof(InPlaceTransferStep<>))]
[TestFixture]
public class InPlaceTransferStepLaws : IStepNodeLaws
{
  protected override IStepNode CreateStep()
  {
    var source = new AddBulkTransferTests.StubStreamingSource<TestRow>(
      "orders",
      export: new AddBulkTransferTests.StubBulkExport(
        "postgresql",
        "pgcopy-binary",
        payload: [1, 2, 3]
      )
    );
    var target = new AddBulkTransferTests.StubSinkTarget<TestRow>(
      "warehouse",
      import: new AddBulkTransferTests.StubBulkImport("postgresql", "pgcopy-binary")
    );
    return FlowBuilder
      .CreateFlow("laws", p => p.AddBulkTransfer(source.Item.InPlace(), target.Item.InPlace()))
      .Steps.Single();
  }

  // The stub target keeps no stored state: what it imported is on its channel.
  protected override bool OutputsExistAfterExecute => false;
}

/// <summary>
/// The write-audit-publish flow the staged-output and publish step laws run on:
/// a step copying an item into one declared <c>.Staged()</c>.
/// </summary>
public abstract class WriteAuditPublishStepLaws : IStepNodeLaws
{
  private string _dir = null!;

  [SetUp]
  public void SetUp() => _dir = LawFixtures.FreshDirectory();

  [TearDown]
  public void TearDown() => LawFixtures.Delete(_dir);

  /// <summary>A fresh catalog over this law's directory.</summary>
  protected WriteAuditPublishTests.DerivedCatalog Catalog() =>
    new(Path.Combine(_dir, "companies.json"), Path.Combine(_dir, "orders.json"));

  /// <summary>The steps of the copy flow over a fresh catalog.</summary>
  protected IReadOnlyList<IStepNode> Steps(WriteAuditPublishTests.DerivedCatalog catalog) =>
    FlowBuilder
      .CreateFlow(
        "main",
        p =>
          p.AddStep(
            "copy",
            (IEnumerable<WriteAuditPublishTests.Company> r) => r,
            catalog.Companies,
            catalog.Orders
          )
      )
      .Steps;

  /// <summary>Well-formed rows.</summary>
  protected static readonly WriteAuditPublishTests.Company[] Rows =
  [
    new("C1", 0.5m),
    new("C2", 0.25m),
  ];
}

/// <summary>
/// Runs <see cref="IStepNodeLaws"/> against the step Core wraps around a step
/// that writes a staged item, redirecting its write to the staging item.
/// </summary>
[LawsSubject(typeof(StagedOutputsStep))]
[TestFixture]
public class StagedOutputsStepLaws : WriteAuditPublishStepLaws
{
  protected override IStepNode CreateStep() => Steps(Catalog()).Single(s => s.Label == "copy");

  protected override async Task PrepareInputs(IStepNode step) =>
    await Ok(Catalog().Companies.Save(Rows));
}

/// <summary>
/// Runs <see cref="IStepNodeLaws"/> against the publish step Core adds after a
/// step that writes a staged item.
/// </summary>
[LawsSubject(typeof(PublishStep))]
[TestFixture]
public class PublishStepLaws : WriteAuditPublishStepLaws
{
  protected override IStepNode CreateStep() => Steps(Catalog()).OfType<PublishStep>().Single();

  protected override async Task PrepareInputs(IStepNode step) =>
    await Ok(((IItem<IEnumerable<WriteAuditPublishTests.Company>>)step.Inputs[0]).Save(Rows));
}
