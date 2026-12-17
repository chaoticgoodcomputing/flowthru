using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._04_Models.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Trained ordinary least squares linear regression model.</summary>
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("04_Models/regressor.json"))
    );
}
