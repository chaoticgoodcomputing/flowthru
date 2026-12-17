using Flowthru.Data.Catalog;
using SpaceflightsDuckDB.Catalogs._03_Primary.Schemas;

namespace SpaceflightsDuckDB.Catalogs;

/// <summary>
/// Primary data layer: Domain model data.
/// Contains datasets structured according to the problem being solved, not the source system structure.
/// </summary>
public partial class Catalog
{
  /// <summary>Unified model input table combining shuttle, company, and review data.</summary>
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        // The DuckDB transforms read or write it in place.
        .ByteAddressable()
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );
}
