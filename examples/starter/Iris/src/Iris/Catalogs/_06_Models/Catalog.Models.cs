using Flowthru.Data.Catalog;
using Iris.Catalogs._06_Models.Schemas;

namespace Iris.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<ModelWeightsSchema> IrisModel =>
    Declare(
      Item.Of<ModelWeightsSchema>("IrisModel")
        // The weights are a flattened matrix, and Predict indexes into it by these dimensions.
        .Check(
          condition: m => m.Weights.Count == (m.NumFeatures + 1) * m.NumClasses,
          label: "each class should have a bias and one weight per feature"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/iris_model.json"))
    );
}
