using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Data._06_Models.Schemas;
using static SpaceflightsHybridCatalog.Data.Deployment;

namespace SpaceflightsHybridCatalog.Data;

/// <summary>
/// Models layer: JSON in Development, a SQLite entity in Staging and
/// Production.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .CheckWriteTarget()
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Json()
                .OnLocal(LocalRoot.Data)
                .At("_06_Models/Datasets/regressor.json"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreEntity(),
            }
        )
    );
}
