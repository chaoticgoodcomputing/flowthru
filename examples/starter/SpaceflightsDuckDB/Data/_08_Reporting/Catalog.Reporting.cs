using Flowthru.Data.Catalog;
using SpaceflightsDuckDB.Data._08_Reporting.Schemas;

namespace SpaceflightsDuckDB.Data;

/// <summary>
/// Reporting data layer: Ad hoc descriptive cuts and summaries.
/// </summary>
public partial class Catalog
{
  /// <summary>Per-company summary rows aggregated from the model input table.</summary>
  public IItem<IEnumerable<CompanySummarySchema>> CompanySummaries =>
    Declare(
      Item.Of<IEnumerable<CompanySummarySchema>>("CompanySummaries")
        // The DuckDB transforms read or write it in place.
        .ByteAddressable()
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/company_summaries.parquet")
        )
    );

  /// <summary>Top-rated companies report.</summary>
  public IItem<IEnumerable<CompanyRatingReport>> CompanyRatingReport =>
    Declare(
      Item.Of<IEnumerable<CompanyRatingReport>>("CompanyRatingReport")
        .Bind(b =>
          b.Json().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/company_rating_report.json")
        )
    );
}
