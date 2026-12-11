using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Data._01_Raw.Schemas;

namespace SpaceflightsHybridCatalog.Data;

/// <summary>
/// Raw layer: the pipeline's external inputs. The same files in every
/// environment, so each uses the one-argument <c>Bind</c>. A deployment that
/// lands raw files elsewhere overrides the path through configuration
/// (<c>Flowthru:Catalog:Companies:Path</c>), not code.
/// </summary>
public partial class Catalog
{
  // The raw files are read-only inputs: hermetic pre-flight fails a flow that
  // writes one, and a write at run time is refused.
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckExists()
        .CheckConformsToSchema()
        .Constrain(t => t with { CanWrite = false })
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckExists()
        .CheckConformsToSchema()
        .Constrain(t => t with { CanWrite = false })
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckExists()
        .CheckConformsToSchema()
        .Constrain(t => t with { CanWrite = false })
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Excel().WithSheet("Sheet1").AtPath("_01_Raw/Datasets/shuttles.xlsx"))
    );
}
