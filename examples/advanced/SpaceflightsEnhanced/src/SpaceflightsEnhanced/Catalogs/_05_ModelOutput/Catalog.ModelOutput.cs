using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._05_ModelOutput.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Model evaluation metrics.</summary>
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelOutput/model_metrics.json"))
    );

  /// <summary>Model predictions with actual and predicted values.</summary>
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("05_ModelOutput/model_predictions.csv"))
    );
}
