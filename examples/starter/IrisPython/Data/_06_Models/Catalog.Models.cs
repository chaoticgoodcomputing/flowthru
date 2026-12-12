using Flowthru.Data.Catalog;

namespace IrisPython.Data;

/// <summary>
/// Models layer: Trained model artifacts (weights, parameters, metadata).
/// </summary>
public partial class Catalog
{
  public IItem<byte[]> ModelWeights =>
    Declare(
      Item.Of<byte[]>("ModelWeights")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("_06_Models/Datasets/model.pkl"))
    );
}
