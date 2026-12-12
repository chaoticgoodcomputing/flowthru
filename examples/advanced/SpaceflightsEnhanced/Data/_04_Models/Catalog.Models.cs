using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Data._04_Models.Schemas;

namespace SpaceflightsEnhanced.Data;

public partial class Catalog
{
  /// <summary>Trained ordinary least squares linear regression model.</summary>
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_04_Models/Datasets/regressor.json"))
    );
}
