using Flowthru.Data.Catalog;
using IrisFUnit.Catalogs._01_Raw.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisRawSchema>> IrisRaw =>
    Declare(
      Item.Of<IEnumerable<IrisRawSchema>>("IrisRaw")
        .CheckConformsToSchema()
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/iris.json"))
    );
}
