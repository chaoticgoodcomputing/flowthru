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
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("07_ModelOutput/predictions.parquet"))
    );
}
