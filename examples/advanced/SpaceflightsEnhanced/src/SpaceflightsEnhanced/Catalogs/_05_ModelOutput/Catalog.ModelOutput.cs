using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._05_ModelOutput.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Model evaluation metrics.</summary>
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Check(condition: m => m.MeanAbsoluteError >= 0, label: "mean error should not be negative")
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
        .Check(condition: m => m.R2Score <= 1, label: "r2 score should be at most 1")
        .Check(
          condition: m => m.RootMeanSquaredError >= m.MeanAbsoluteError,
          label: "root mean squared error should be at least the mean error"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelOutput/model_metrics.json"))
    );

  /// <summary>Model predictions with actual and predicted values.</summary>
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckEach(
          condition: p => double.IsFinite(p.Actual) && double.IsFinite(p.Predicted),
          label: "predictions should be finite"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("05_ModelOutput/model_predictions.csv"))
    );
}
