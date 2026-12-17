using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Catalogs._03_Primary.Schemas;

namespace SpaceflightsFUnit.Catalogs;

/// <summary>
/// Primary data layer: Domain model data.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );
}
