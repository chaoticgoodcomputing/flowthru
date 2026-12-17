using Flowthru.Data.Catalog;
using SpaceflightsStagingSchema.Catalogs._06_Models.Schemas;

namespace SpaceflightsStagingSchema.Catalogs;

public partial class ProductionCatalog
{
  /// <summary>
  /// Trained linear regression model for price prediction. Single-row, default
  /// save (no bulk needed for one row).
  /// </summary>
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
        .Bind(b => b.Using<ProductionDbContext>().EFCoreEntity())
    );
}
