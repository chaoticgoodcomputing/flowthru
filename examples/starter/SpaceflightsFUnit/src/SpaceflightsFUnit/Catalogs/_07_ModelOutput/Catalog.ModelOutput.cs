using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsFUnit.Catalogs;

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
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Check(
          condition: m => m.MeanAbsoluteError >= 0m,
          label: "mean error should not be negative"
        )
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
        .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
        // A single-value item observes the value itself.
        .Observe(metric: m => m.R2Score, label: "r2 score")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_metrics.json"))
    );

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckEach(
          condition: p => double.IsFinite(p.Actual) && double.IsFinite(p.Predicted),
          label: "predictions should be finite"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_predictions.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(ModelMetrics))]
  public class ModelMetricsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void MaxErrorBelowMean_FailsOrderingCheck()
    {
      var report = EvaluateValue(
        new ModelMetrics
        {
          R2Score = 0.4m,
          MeanAbsoluteError = 10m,
          MaxError = 2m,
        }
      );
      Assert.That(report.FailedOnly(label: "max error should be at least the mean error"));
      Assert.That(report.Observed<decimal>(label: "r2 score"), Is.EqualTo(0.4m));
    }

    [FUnitItemTest]
    public void NegativeMeanError_FailsTheSignCheck() =>
      Assert.That(
        EvaluateValue(
            new ModelMetrics
            {
              R2Score = 0.4m,
              MeanAbsoluteError = -1m,
              MaxError = 2m,
            }
          )
          .Failed(label: "mean error should not be negative")
      );

    [FUnitItemTest]
    public void R2AboveOne_FailsTheBoundCheck() =>
      Assert.That(
        EvaluateValue(
            new ModelMetrics
            {
              R2Score = 1.2m,
              MeanAbsoluteError = 1m,
              MaxError = 2m,
            }
          )
          .FailedOnly(label: "r2 score should be at most 1")
      );
  }

  [FUnitItemTests(nameof(ModelPredictions))]
  public class ModelPredictionsTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void Typical_PassesEveryCheck() =>
      Assert.That(
        Evaluate(Samples.Of(new ModelPredictions { Actual = 1715, Predicted = 1650.5 })).Failures,
        Is.Empty
      );

    [FUnitItemTest]
    public void NaNPrediction_FailsFiniteCheck() =>
      Assert.That(
        Evaluate(Samples.Of(new ModelPredictions { Actual = 1715, Predicted = double.NaN }))
          .FailedOnly(label: "predictions should be finite")
      );
  }
#endif
}
