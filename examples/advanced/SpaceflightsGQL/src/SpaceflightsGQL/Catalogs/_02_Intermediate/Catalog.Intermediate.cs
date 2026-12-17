using Flowthru.Data.Catalog;
using SpaceflightsGQL.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsGQL.Catalogs;

public partial class Catalog
{
  /// <summary>
  /// Preprocessed company data with validated and strongly-typed fields.
  /// </summary>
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

  /// <summary>
  /// Preprocessed shuttle data with validated and strongly-typed fields.
  /// </summary>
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

  /// <summary>
  /// Preprocessed review data with parsed decimal rating scores.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> PreprocessedReviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("PreprocessedReviews")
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
}
