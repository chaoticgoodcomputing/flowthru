using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDistributed.DataScience.Flows.DataScience.Steps;

namespace SpaceflightsDistributed.DataScience.Catalogs;

/// <summary>
/// Data catalog for the DataScience pipeline library.
/// Owns the model input splits, trained model, and model output layers,
/// plus configuration-bound option records that flow into steps as
/// ordinary inputs.
/// </summary>
public partial class DataScienceCatalog : CatalogAbstract
{
  /// <summary>Train/test split options sourced from <c>Flowthru:Flows:DataScience:ModelOptions</c>.</summary>
  public IItem<SplitDataStep.ModelOptions> ModelOptions =>
    Declare(
      Item.Of<SplitDataStep.ModelOptions>("ModelOptions")
        .Check(
          condition: o => o.TestSize is > 0 and < 1,
          label: "test size should be between 0 and 1"
        )
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:DataScience:ModelOptions"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(ModelOptions))]
  public class ModelOptionsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void Typical_PassesEveryCheck() =>
      Assert.That(
        EvaluateValue(new SplitDataStep.ModelOptions { TestSize = 0.2 }).Failures,
        Is.Empty
      );

    [FUnitItemTest]
    public void WholeSetAsTest_FailsTestSizeCheck() =>
      Assert.That(
        EvaluateValue(new SplitDataStep.ModelOptions { TestSize = 1.0 })
          .FailedOnly(label: "test size should be between 0 and 1")
      );
  }
#endif
}
