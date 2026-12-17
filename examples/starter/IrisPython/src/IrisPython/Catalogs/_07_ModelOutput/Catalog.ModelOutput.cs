using Flowthru.Data.Catalog;
using IrisPython.Catalogs._07_ModelOutput.Schemas;

namespace IrisPython.Catalogs;

/// <summary>
/// Model output layer: Predictions, scores, and inference results.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<PredictionSchema>> Predictions =>
    Declare(
      Item.Of<IEnumerable<PredictionSchema>>("Predictions")
        .CheckEach(
          condition: p => p.Prediction is 0 or 1 or 2,
          label: "predicted class should be 0, 1 or 2"
        )
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("07_ModelOutput/predictions.parquet"))
    );
}
