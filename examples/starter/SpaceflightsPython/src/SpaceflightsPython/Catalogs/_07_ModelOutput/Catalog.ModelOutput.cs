using Flowthru.Data.Catalog;
using SpaceflightsPython.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsPython.Catalogs;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Check(condition: m => m.MeanAbsoluteError >= 0, label: "mean error should not be negative")
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
        .Check(condition: m => m.R2Score <= 1, label: "r2 score should be at most 1")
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
}
