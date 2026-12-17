using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDuckDB.Catalogs._08_Reporting.Schemas;

namespace SpaceflightsDuckDB.Catalogs;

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
        .Check(
          condition: r => r.DuplicateValues(c => c.CompanyId).MustBe(0),
          label: "company ids should be unique"
        )
        .CheckEach(
          condition: c => c.AvgReviewScore is >= 0 and <= 100,
          label: "average review score should be between 0 and 100"
        )
        .Bind(b => b.Parquet().OnLocal(LocalRoot.Data).At("08_Reporting/company_summaries.parquet"))
    );

  /// <summary>Top-rated companies report.</summary>
  public IItem<IEnumerable<CompanyRatingReport>> CompanyRatingReport =>
    Declare(
      Item.Of<IEnumerable<CompanyRatingReport>>("CompanyRatingReport")
        .Check(
          condition: r => r.DuplicateValues(c => c.Rank).MustBe(0),
          label: "ranks should be unique"
        )
        .CheckEach(
          condition: c => c.ShuttleCount >= 3,
          label: "companies should have at least 3 rated shuttles"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/company_rating_report.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(CompanySummaries))]
  public class CompanySummariesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/company_summaries_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/company_summaries_duplicate_company.json")]
    [Fails(label: "company ids should be unique")]
    public void DuplicateCompany_FailsUniqueness() { }

    [JsonFixture("Fixtures/company_summaries_score_over_100.json")]
    [Fails(label: "average review score should be between 0 and 100")]
    public void ScoreOver100_FailsRangeCheck() { }
  }

  [FUnitItemTests(nameof(CompanyRatingReport))]
  public class CompanyRatingReportTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/company_rating_report_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/company_rating_report_duplicate_rank.json")]
    [Fails(label: "ranks should be unique")]
    public void DuplicateRank_FailsUniqueness() { }

    [JsonFixture("Fixtures/company_rating_report_too_few_shuttles.json")]
    [Fails(label: "companies should have at least 3 rated shuttles")]
    public void TooFewShuttles_FailsMinimum() { }
  }
#endif
}
