using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using RetailDataMultipipeline.Catalogs._03_Primary.Schemas;

namespace RetailDataMultipipeline.Catalogs;

public partial class CoreCatalog
{
  /// <summary>
  /// All per-country weekly DTU shards concatenated into a single Parquet dataset.
  /// Produced by the variadic-input fan-in step in ConsolidationFlow.
  /// </summary>
  public IItem<IEnumerable<WeeklyDtuSchema>> AllCountriesWeeklyDtu =>
    Declare(
      Item.Of<IEnumerable<WeeklyDtuSchema>>("AllCountriesWeeklyDtu")
        // Each chart draws one line per country, one point per week.
        .Check(
          condition: r => r.DuplicateValues(w => (w.Country, w.WeekStartDate)).MustBe(0),
          label: "each country should have one row per week"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("03_Primary/all_countries_weekly_dtu.parquet")
        )
    );
}
