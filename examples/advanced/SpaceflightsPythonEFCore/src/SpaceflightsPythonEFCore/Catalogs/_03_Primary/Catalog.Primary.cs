using Flowthru.Data.Catalog;
using SpaceflightsPythonEFCore.Catalogs._03_Primary.Schemas;

namespace SpaceflightsPythonEFCore.Catalogs;

/// <summary>
/// Primary data layer: Joined model input table.
/// Written by the C# DataProcessing pipeline and read by the Python DataScience pipeline.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<ModelInputTableSchema>> ModelInputTable =>
    Declare(
      Item.Of<IEnumerable<ModelInputTableSchema>>("ModelInputTable")
        .CheckWriteTarget()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Check(
          condition: r => r.DuplicateValues(m => m.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .CheckEach(
          condition: m => m.ReviewScoresRating is >= 0 and <= 100,
          label: "review score should be between 0 and 100"
        )
        .Bind(b =>
          b.Using<SpaceflightsDbContext>().EFCoreTable().WithQuery(q => q.OrderBy(r => r.ShuttleId))
        )
    );
}
