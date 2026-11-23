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
  // The raw files are read-only inputs. Declaring that on the anchor
  // (`.Constrain(t => t with { CanWrite = false })`) has no binding-era form
  // yet (ticket 22), so it stays behind FLOWTHRU_PROTOTYPE_ILLUSTRATION.
  public IItem<IEnumerable<CompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("Companies")
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION
        .Constrain(t => t with { CanWrite = false })
#endif
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/companies.csv"))
    );

  public IItem<IEnumerable<ReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("Reviews")
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION
        .Constrain(t => t with { CanWrite = false })
#endif
        .Bind(b => b.Csv().AtPath("_01_Raw/Datasets/reviews.csv"))
    );

  public IItem<IEnumerable<ShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("Shuttles")
#if FLOWTHRU_PROTOTYPE_ILLUSTRATION
        .Constrain(t => t with { CanWrite = false })
#endif
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b => b.Excel().AtPath("_01_Raw/Datasets/shuttles.xlsx").WithSheet("Sheet1"))
    );
}
