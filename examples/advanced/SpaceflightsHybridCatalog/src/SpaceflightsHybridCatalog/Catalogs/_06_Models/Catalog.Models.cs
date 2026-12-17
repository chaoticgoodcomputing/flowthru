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
        .Check(
          condition: m => m.Coefficients.Count == m.FeatureNames.Count,
          label: "should have one coefficient per feature"
        )
        .Check(
          condition: m => double.IsFinite(m.Intercept) && m.Coefficients.All(double.IsFinite),
          label: "intercept and coefficients should be finite"
        )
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
