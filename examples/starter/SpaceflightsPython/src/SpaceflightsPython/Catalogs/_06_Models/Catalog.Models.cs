using Flowthru.Data.Catalog;
using SpaceflightsPython.Catalogs._06_Models.Schemas;

namespace SpaceflightsPython.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );
}
