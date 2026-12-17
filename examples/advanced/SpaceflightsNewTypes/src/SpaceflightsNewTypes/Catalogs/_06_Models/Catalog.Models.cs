using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Catalogs._06_Models.Schemas;

namespace SpaceflightsNewTypes.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  /// <summary>Trained linear regression model with coefficients and feature names.</summary>
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );
}
