using Flowthru.Data.Catalog;
using Iris.Data._01_Raw.Schemas;

namespace Iris.Data;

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
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Json().AtPath("_01_Raw/Datasets/iris.json"))
    );
}
