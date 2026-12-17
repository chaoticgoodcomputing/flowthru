using Flowthru.Data.Catalog;
using IrisFUnit.Catalogs._04_Feature.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Feature data layer: Engineered features for ML.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisFeatureSchema>> IrisFeatures =>
    Declare(
      Item.Of<IEnumerable<IrisFeatureSchema>>("IrisFeatures")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("04_Feature/iris_features.json"))
    );
}
