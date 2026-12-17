using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Catalogs._07_ModelOutput.Schemas;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

/// <summary>
/// Model output layer: JSON in Development, SQLite in Staging and Production.
/// </summary>
public partial class Catalog
{
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .CheckWriteTarget()
        .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Json()
                .OnLocal(LocalRoot.Data)
                .At("07_ModelOutput/model_metrics.json"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreEntity(),
            }
        )
    );

  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckWriteTarget()
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Json()
                .OnLocal(LocalRoot.Data)
                .At("07_ModelOutput/model_predictions.json"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreTable(),
            }
        )
    );
}
