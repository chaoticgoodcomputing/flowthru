using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsNewTypes.Catalogs;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  /// <summary>Evaluation metrics for the trained regression model.</summary>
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
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_metrics.json"))
    );

  /// <summary>
  /// Model predictions containing actual and predicted values from the test set.
  /// Used for generating confusion matrices and prediction accuracy visualizations.
  /// </summary>
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckEach(
          condition: p => double.IsFinite(p.Actual.Value) && double.IsFinite(p.Predicted.Value),
          label: "predictions should be finite"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_predictions.json"))
    );
}
