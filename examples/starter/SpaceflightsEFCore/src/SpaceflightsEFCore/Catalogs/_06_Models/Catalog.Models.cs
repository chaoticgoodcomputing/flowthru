using Flowthru.Data.Catalog;
using SpaceflightsEFCore.Catalogs._06_Models.Schemas;

namespace SpaceflightsEFCore.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .CheckWriteTarget()
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreEntity())
    );
}
