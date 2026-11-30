using Flowthru.Data.Catalog;
using IrisFUnit.Data._01_Raw.Schemas;

namespace IrisFUnit.Data;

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
        .Bind(b => b.Json().AtPath("_01_Raw/Datasets/iris.json"))
    );
}
