using Flowthru.Data.Catalog;
using Iris.Data._04_Feature.Schemas;

namespace Iris.Data;

/// <summary>
/// Feature data layer: Engineered features for ML.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisFeatureSchema>> IrisFeatures =>
    Declare(
      Item.Of<IEnumerable<IrisFeatureSchema>>("IrisFeatures")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_04_Feature/Datasets/iris_features.json"))
    );
}
