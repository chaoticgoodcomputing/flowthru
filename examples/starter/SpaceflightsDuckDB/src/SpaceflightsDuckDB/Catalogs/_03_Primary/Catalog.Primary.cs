using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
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
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/model_input_table.parquet"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(ModelInputTable))]
  public class ModelInputTableTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/model_input_table_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/model_input_table_empty.json")]
    [Fails(label: "should not be empty")]
    public void NoRows_FailsNotEmpty() { }

    [JsonFixture("Fixtures/model_input_table_duplicate_shuttle.json")]
    [Fails(label: "shuttle ids should be unique")]
    public void DuplicateShuttle_FailsUniqueness() { }
  }
#endif
}
