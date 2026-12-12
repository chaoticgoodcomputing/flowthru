using Flowthru.Data.Catalog;
using SpaceflightsGQL.Data._02_Intermediate.Schemas;

namespace SpaceflightsGQL.Data;

public partial class Catalog
{
  /// <summary>
  /// Preprocessed company data with validated and strongly-typed fields.
  /// </summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> PreprocessedCompanies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("PreprocessedCompanies")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_companies.parquet")
        )
    );

  /// <summary>
  /// Preprocessed shuttle data with validated and strongly-typed fields.
  /// </summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> PreprocessedShuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("PreprocessedShuttles")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_shuttles.parquet")
        )
    );

  /// <summary>
  /// Preprocessed review data with parsed decimal rating scores.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> PreprocessedReviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("PreprocessedReviews")
        .Bind(b =>
          b.Parquet()
            .OnLocal(LocalRoot.Data)
            .At("_02_Intermediate/Datasets/preprocessed_reviews.parquet")
        )
    );
}
