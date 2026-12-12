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
  // The raw files are read-only inputs: a step that writes one is a build
  // error, and a write at run time is refused.
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
        .CheckConformsToSchema()
        .ReadOnly()
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/companies.csv"))
    );

  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
        .CheckConformsToSchema()
        .ReadOnly()
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/reviews.csv"))
    );

  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
        .CheckConformsToSchema()
        .ReadOnly()
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Excel().WithSheet("Sheet1").OnLocal(LocalRoot.Data).At("_01_Raw/Datasets/shuttles.xlsx")
        )
    );
}
