using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDuckDB.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsDuckDB.Catalogs;

public partial class Catalog
{
  /// <summary>Preprocessed company data with validated and strongly-typed fields.</summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        // The DuckDB transforms read or write it in place.
        .ByteAddressable()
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

  /// <summary>Preprocessed shuttle data with validated and strongly-typed fields.</summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        // The DuckDB transforms read or write it in place.
        .ByteAddressable()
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

  /// <summary>Preprocessed review data with a validated, strongly-typed score.</summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> PreprocessedReviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("PreprocessedReviews")
        // The DuckDB transforms read or write it in place.
        .ByteAddressable()
        .CheckEach(
          condition: r => r.ReviewScoresRating is >= 0m and <= 100m,
          label: "review score should be between 0 and 100"
        )
        .Check(
          condition: r => r.DuplicateValues(review => review.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/preprocessed_reviews.parquet")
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

  [FUnitItemTests(nameof(PreprocessedReviews))]
  public class PreprocessedReviewsTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/preprocessed_reviews_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/preprocessed_reviews_score_over_100.json")]
    [Fails(label: "review score should be between 0 and 100")]
    public void ScoreOver100_FailsRangeCheck() { }

    [JsonFixture("Fixtures/preprocessed_reviews_duplicate_shuttle.json")]
    [Fails(label: "shuttle ids should be unique")]
    public void DuplicateShuttle_FailsUniqueness() { }
  }
#endif
}
