using Flowthru.Data.Catalog;
using SpaceflightsEFCore.Catalogs._06_Models.Schemas;

namespace SpaceflightsEFCore.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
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
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreEntity())
    );
}
