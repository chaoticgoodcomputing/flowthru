using Flowthru.Data.Catalog;
using IrisPython.Data._01_Raw.Schemas;

namespace IrisPython.Data;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisRawSchema>> IrisRaw =>
    Declare(
      Item.Of<IEnumerable<IrisRawSchema>>("IrisRaw")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/iris.csv"))
    );
}
