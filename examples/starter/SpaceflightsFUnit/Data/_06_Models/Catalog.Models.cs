using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Data._06_Models.Schemas;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(Item.Of<LinearRegressionModel>("Regressor")
      .Bind(b => b.Json().AtPath("_06_Models/Datasets/regressor.json")));
}
