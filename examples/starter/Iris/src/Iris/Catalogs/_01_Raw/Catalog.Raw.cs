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
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/flowers.json"))
    );
}
