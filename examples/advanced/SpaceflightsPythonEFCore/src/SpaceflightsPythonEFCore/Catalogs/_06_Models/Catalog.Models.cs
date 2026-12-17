using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Catalogs._06_Models.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Models data layer: Serialized trained model artifact.
/// Written by the Python train_model node, stored as a JSON file.
/// </summary>
public partial class Catalog
{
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
