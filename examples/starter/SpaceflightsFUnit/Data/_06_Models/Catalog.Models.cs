using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Data._06_Models.Schemas;

namespace SpaceflightsFUnit.Data;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_06_Models/Datasets/regressor.json"))
    );
}
