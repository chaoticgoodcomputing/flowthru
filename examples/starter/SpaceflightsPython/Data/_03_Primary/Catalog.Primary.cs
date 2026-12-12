using Flowthru.Data.Catalog;
using SpaceflightsPython.Data._03_Primary.Schemas;

namespace SpaceflightsPython.Data;

/// <summary>
/// Primary data layer: Domain model data.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.parquet")
        )
    );
}
