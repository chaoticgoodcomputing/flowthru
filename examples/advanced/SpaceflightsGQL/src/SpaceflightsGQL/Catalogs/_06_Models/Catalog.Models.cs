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
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );
}
