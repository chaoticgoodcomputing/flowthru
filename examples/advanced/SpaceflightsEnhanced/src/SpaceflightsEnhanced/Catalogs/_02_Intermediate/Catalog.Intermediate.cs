using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Preprocessed company data in Parquet format.</summary>
  public IItem<IEnumerable<CompanySchema>> CleanedCompanies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("CleanedCompanies")
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1"
        )
        .Check(
          condition: r => r.DuplicateValues(c => c.Id).MustBe(0),
          label: "ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_companies.parquet")
        )
    );

  /// <summary>Preprocessed shuttle data in Parquet format.</summary>
  public IItem<IEnumerable<ShuttleSchema>> CleanedShuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("CleanedShuttles")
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
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_shuttles.parquet")
        )
    );

  /// <summary>Preprocessed review data in Parquet format.</summary>
  public IItem<IEnumerable<ReviewSchema>> CleanedReviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("CleanedReviews")
        .CheckEach(
          condition: r => r.ReviewScoresRating is >= 0m and <= 100m,
          label: "review score should be between 0 and 100"
        )
        .Check(
          condition: r => r.DuplicateValues(review => review.ShuttleId).MustBe(0),
          label: "shuttle ids should be unique"
        )
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_reviews.parquet")
        )
    );

  /// <summary>Preprocessed companies exported as CSV (for debugging).</summary>
  public IItem<IEnumerable<CompanySchema>> CleanedCompaniesCsv =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("CleanedCompaniesCsv")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_companies.csv"))
    );

  /// <summary>Preprocessed shuttles exported as CSV (for debugging).</summary>
  public IItem<IEnumerable<ShuttleSchema>> CleanedShuttlesCsv =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("CleanedShuttlesCsv")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_shuttles.csv"))
    );
}
