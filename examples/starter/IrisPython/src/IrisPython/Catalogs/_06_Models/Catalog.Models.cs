using Flowthru.Data.Catalog;

namespace IrisPython.Catalogs;

/// <summary>
/// Models layer: Trained model artifacts (weights, parameters, metadata).
/// </summary>
public partial class Catalog
{
  public IItem<byte[]> ModelWeights =>
    Declare(
      Item.Of<byte[]>("ModelWeights")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("06_Models/model.pkl"))
    );
}
