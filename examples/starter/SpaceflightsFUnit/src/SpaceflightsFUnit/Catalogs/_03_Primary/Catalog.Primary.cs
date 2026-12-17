using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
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
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .CheckEach(
          condition: m => m.ReviewScoresRating is >= 0m and <= 100m,
          label: "review score should be between 0 and 100"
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

    [JsonFixture("Fixtures/model_input_table_score_over_100.json")]
    [Fails(label: "review score should be between 0 and 100")]
    public void ScoreOver100_FailsRangeCheck() { }
  }
#endif
}
