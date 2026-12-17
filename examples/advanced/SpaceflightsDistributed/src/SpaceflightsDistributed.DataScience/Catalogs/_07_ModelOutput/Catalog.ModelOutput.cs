using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataScience.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsDistributed.DataScience.Catalogs;

public partial class DataScienceCatalog
{
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_metrics.json"))
    );

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/model_predictions.json"))
    );
}
