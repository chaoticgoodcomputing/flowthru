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
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/iris.csv"))
    );
}
