using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataScience.Catalogs._06_Models.Schemas;

namespace SpaceflightsDistributed.DataScience.Catalogs;

public partial class DataScienceCatalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );
}
