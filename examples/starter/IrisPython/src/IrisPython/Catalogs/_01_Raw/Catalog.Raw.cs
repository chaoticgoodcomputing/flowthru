using Flowthru.Data.Catalog;
using IrisPython.Catalogs._01_Raw.Schemas;

namespace IrisPython.Catalogs;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisRawSchema>> IrisRaw =>
    Declare(
      Item.Of<IEnumerable<IrisRawSchema>>("IrisRaw")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("01_Raw/iris.csv"))
    );
}
