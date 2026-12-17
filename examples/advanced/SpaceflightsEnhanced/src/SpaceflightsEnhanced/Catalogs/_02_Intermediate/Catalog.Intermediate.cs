using Flowthru.Data.Catalog;
using SpaceflightsEnhanced.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsEnhanced.Catalogs;

public partial class Catalog
{
  /// <summary>Preprocessed company data in Parquet format.</summary>
  public IItem<IEnumerable<CompanySchema>> CleanedCompanies =>
    Declare(
      Item.Of<IEnumerable<CompanySchema>>("CleanedCompanies")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_companies.parquet")
        )
    );

  /// <summary>Preprocessed shuttle data in Parquet format.</summary>
  public IItem<IEnumerable<ShuttleSchema>> CleanedShuttles =>
    Declare(
      Item.Of<IEnumerable<ShuttleSchema>>("CleanedShuttles")
        .Bind(b =>
          b.Parquet().OnLocal(LocalRoot.Data).At("02_Intermediate/cleaned_shuttles.parquet")
        )
    );

  /// <summary>Preprocessed review data in Parquet format.</summary>
  public IItem<IEnumerable<ReviewSchema>> CleanedReviews =>
    Declare(
      Item.Of<IEnumerable<ReviewSchema>>("CleanedReviews")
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
