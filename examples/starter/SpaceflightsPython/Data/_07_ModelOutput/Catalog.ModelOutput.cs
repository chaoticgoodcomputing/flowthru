using Flowthru.Data.Catalog;
using SpaceflightsPython.Data._07_ModelOutput.Schemas;

namespace SpaceflightsPython.Data;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/model_metrics.json")
        )
    );

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/model_predictions.json")
        )
    );
}
