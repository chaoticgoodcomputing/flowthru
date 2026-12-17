using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDistributed.Reporting.Flows.Reporting.Steps;

namespace SpaceflightsDistributed.Reporting.Catalogs;

/// <summary>
/// Data catalog for the Reporting pipeline library.
/// Owns reporting outputs — capacity reports and visualization charts —
/// plus configuration-bound option records that flow into steps as
/// ordinary inputs.
/// </summary>
public partial class ReportingCatalog : CatalogAbstract
{
  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .Check(condition: o => o.NumBins >= 2, label: "bin count should be at least 2")
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        )
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(ConfusionMatrixOptions))]
  public class ConfusionMatrixOptionsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void Typical_PassesEveryCheck() =>
      Assert.That(
        EvaluateValue(new CreateConfusionMatrixStep.Options { NumBins = 5 }).Failures,
        Is.Empty
      );

    [FUnitItemTest]
    public void OneBin_FailsBinCountCheck() =>
      Assert.That(
        EvaluateValue(new CreateConfusionMatrixStep.Options { NumBins = 1 })
          .FailedOnly(label: "bin count should be at least 2")
      );
  }
#endif
}
