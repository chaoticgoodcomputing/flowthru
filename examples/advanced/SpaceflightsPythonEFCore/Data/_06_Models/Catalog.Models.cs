using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Data._06_Models.Schemas;

namespace SpaceflightsPythonEFCore.Data;

/// <summary>
/// Models data layer: Serialized trained model artifact.
/// Written by the Python train_model node, stored as a JSON file.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_06_Models/Datasets/regressor.json"))
    );
}
