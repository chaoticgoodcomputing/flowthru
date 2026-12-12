using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Data._03_Primary.Schemas;

namespace SpaceflightsFUnit.Data;

/// <summary>
/// Primary data layer: Domain model data.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/model_input_table.parquet")
        )
    );
}
