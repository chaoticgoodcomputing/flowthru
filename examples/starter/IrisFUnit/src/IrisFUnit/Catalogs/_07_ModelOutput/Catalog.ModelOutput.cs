using Flowthru.Data.Catalog;
using IrisFUnit.Catalogs._07_ModelOutput.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<PredictionSchema>> Predictions =>
    Declare(
      Item.Of<IEnumerable<PredictionSchema>>("Predictions")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/predictions.json"))
    );
}
