using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Catalogs._03_Primary.Schemas;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

/// <summary>
/// Primary layer: Parquet in Development, a SQLite table in Staging and
/// Production.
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
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Parquet()
                .OnLocal(LocalRoot.Data)
                .At("03_Primary/model_input_table.parquet"),
              Staging or Production => b.Using<SpaceflightsDbContext>()
                .EFCoreTable()
                .WithQuery(q => q.OrderBy(r => r.ShuttleId)),
            }
        )
    );
}
