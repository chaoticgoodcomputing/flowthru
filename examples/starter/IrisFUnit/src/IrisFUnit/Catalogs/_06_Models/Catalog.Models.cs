using Flowthru.Data.Catalog;
using IrisFUnit.Catalogs._06_Models.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<ModelWeightsSchema> IrisModel =>
    Declare(
      Item.Of<ModelWeightsSchema>("IrisModel")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/iris_model.json"))
    );
}
