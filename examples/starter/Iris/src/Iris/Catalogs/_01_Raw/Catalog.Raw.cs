using Flowthru.Data.Catalog;
using Iris.Catalogs._01_Raw.Schemas;

namespace Iris.Catalogs;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  /// <summary>
  /// Raw iris dataset with measurements and species labels.
  /// </summary>
  public IItem<IEnumerable<IrisRawSchema>> IrisRaw =>
    Declare(
      Item.Of<IEnumerable<IrisRawSchema>>("IrisRaw")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .CheckEach(
          condition: r =>
            r.SepalLength > 0 && r.SepalWidth > 0 && r.PetalLength > 0 && r.PetalWidth > 0,
          label: "measurements should be positive"
        )
        // Each species becomes a one-hot column, so an unknown one would have nowhere to go.
        .CheckEach(
          condition: r => r.Species is "setosa" or "versicolor" or "virginica",
          label: "species should be setosa, versicolor or virginica"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/flowers.json"))
    );
}
