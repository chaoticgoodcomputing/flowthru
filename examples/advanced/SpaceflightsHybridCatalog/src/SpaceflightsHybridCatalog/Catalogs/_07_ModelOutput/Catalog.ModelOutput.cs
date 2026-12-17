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
        .Check(
          condition: m => m.MeanAbsoluteError >= 0m,
          label: "mean error should not be negative"
        )
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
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
        .CheckEach(
          condition: p => double.IsFinite(p.Actual) && double.IsFinite(p.Predicted),
          label: "predictions should be finite"
        )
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
