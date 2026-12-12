using Flowthru.Data.Catalog;
using IrisFUnit.Data._06_Models.Schemas;

namespace IrisFUnit.Data;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<ModelWeightsSchema> IrisModel =>
    Declare(
      Item.Of<ModelWeightsSchema>("IrisModel")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_06_Models/Datasets/iris_model.json"))
    );
}
