using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Catalogs._06_Models.Schemas;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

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
              Development => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreEntity(),
            }
        )
    );
}
