using Flowthru.Data.Catalog;
using SpaceflightsGQL.Catalogs._03_Primary.Schemas;

namespace SpaceflightsGQL.Catalogs;

/// <summary>
/// Primary data layer: Domain model data.
/// Contains datasets structured according to the problem being solved, not the source system structure.
/// </summary>
public partial class Catalog
{
  /// <summary>
  /// Unified model input table combining shuttle, company, and review data.
  /// </summary>
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );
}
