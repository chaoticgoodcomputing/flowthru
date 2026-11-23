using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Data._07_ModelOutput.Schemas;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — see /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  // Singleton items use Check(condition: T => bool, label: …). There are no rows, so
  // there's no CheckEach and no dataset checks.
  //
  // This used to be one check ("errors-non-negative") checking two things. A
  // "should" message has to state a single claim, which split it in two, and
  // the test below can now say which claim broke.
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(Item.Of<ModelMetrics>("ModelMetrics")
      .Check(condition: m => m.MeanAbsoluteError >= 0m, label: "mean error should not be negative")
      .Check(condition: m => m.MaxError >= m.MeanAbsoluteError, label: "max error should be at least the mean error")
      .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
      .Bind(b => b.Json().AtPath("_07_ModelOutput/Datasets/model_metrics.json")));

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
      .Bind(b => b.Json().AtPath("_07_ModelOutput/Datasets/model_predictions.json")));

#if FUNIT_ENABLED && FLOWTHRU_PROTOTYPE_ILLUSTRATION
  // FUnit item tests: ticket 16.
  [FUnitItemTests(nameof(ModelMetrics))]
  public class ModelMetricsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void MaxErrorBelowMean_FailsOrderingCheck()
    {
      var report = Evaluate(new ModelMetrics { R2Score = 0.4m, MeanAbsoluteError = 10m, MaxError = 2m });
      Assert.That(report.FailedOnly(label: "max error should be at least the mean error"));
    }
  }
#endif
}
