using Flowthru.Data.Catalog;
using SpaceflightsGQL.Catalogs._06_Models.Schemas;

namespace SpaceflightsGQL.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// Contains persisted model artifacts for reproducibility and deployment.
/// </summary>
public partial class Catalog
{
  /// <summary>
  /// Trained linear regression model with coefficients and feature names.
  /// </summary>
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Check(
          condition: m => m.Coefficients.Count == m.FeatureNames.Count,
          label: "should have one coefficient per feature"
        )
        .Check(
          condition: m => double.IsFinite(m.Intercept) && m.Coefficients.All(double.IsFinite),
          label: "intercept and coefficients should be finite"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );
}
