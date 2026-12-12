using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Data._07_ModelOutput.Schemas;

namespace SpaceflightsNewTypes.Data;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  /// <summary>Evaluation metrics for the trained regression model.</summary>
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/model_metrics.json")
        )
    );

  /// <summary>
  /// Model predictions containing actual and predicted values from the test set.
  /// Used for generating confusion matrices and prediction accuracy visualizations.
  /// </summary>
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/model_predictions.json")
        )
    );
}
