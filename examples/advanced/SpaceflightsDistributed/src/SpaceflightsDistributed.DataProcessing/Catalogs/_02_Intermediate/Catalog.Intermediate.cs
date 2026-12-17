using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDistributed.DataProcessing.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsDistributed.DataProcessing.Catalogs;

public partial class DataProcessingCatalog
{
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_companies.parquet")
        )
    );

  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .CheckEach(
          condition: s => s.PassengerCapacity > 0,
          label: "passenger capacity should be positive"
        )
        .CheckEach(condition: s => s.Price >= 0m, label: "price should not be negative")
        .Check(
          condition: r => r.DuplicateValues(s => s.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_shuttles.parquet")
        )
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(PreprocessedCompanies))]
  public class PreprocessedCompaniesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/preprocessed_companies_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/preprocessed_companies_rating_over_one.json")]
    [Fails(label: "rating should be between 0 and 1")]
    public void RatingOverOne_FailsRatioCheck() { }

    [JsonFixture("Fixtures/preprocessed_companies_duplicate_id.json")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }
  }

  [FUnitItemTests(nameof(PreprocessedShuttles))]
  public class PreprocessedShuttlesTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/preprocessed_shuttles_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_no_seats.json")]
    [Fails(label: "passenger capacity should be positive")]
    public void NoSeats_FailsCapacityCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_negative_price.json")]
    [Fails(label: "price should not be negative")]
    public void NegativePrice_FailsPriceCheck() { }

    [JsonFixture("Fixtures/preprocessed_shuttles_duplicate_id.json")]
    [Fails(label: "ids should be unique")]
    public void DuplicateId_FailsUniqueness() { }
  }
#endif
}
