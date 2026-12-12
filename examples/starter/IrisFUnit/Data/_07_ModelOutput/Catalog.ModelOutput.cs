using Flowthru.Data.Catalog;
using IrisFUnit.Data._07_ModelOutput.Schemas;

namespace IrisFUnit.Data;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<PredictionSchema>> Predictions =>
    Declare(
      Item.Of<IEnumerable<PredictionSchema>>("Predictions")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_07_ModelOutput/Datasets/predictions.json"))
    );
}
