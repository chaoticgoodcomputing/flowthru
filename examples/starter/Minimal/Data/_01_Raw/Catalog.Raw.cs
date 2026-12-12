using Flowthru.Data.Catalog;
using Minimal.Data._01_Raw.Schemas;

namespace Minimal.Data;

public partial class Catalog
{
  /// <summary>
  /// Raw name data imported from CSV file.
  /// </summary>
  public IItem<IEnumerable<NameSchema>> Names =>
    Declare(
      Item.Of<IEnumerable<NameSchema>>("Names")
        .CheckConformsToSchema()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/names.csv"))
    );
}
