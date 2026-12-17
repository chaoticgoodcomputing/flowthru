using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using SpaceflightsStagingSchema.Catalogs._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Catalogs;

public partial class LandingCatalog
{
  /// <summary>Preprocessed companies, landed by DataProcessing.</summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("LandingCompanies")
        .Bind(b =>
          b.Using<LandingDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );

  /// <summary>
  /// Preprocessed shuttles, landed by DataProcessing. Conformed to
  /// <c>Shuttles.CompanyId → Companies.Id</c> on the way to production.
  /// </summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("LandingShuttles")
        .Bind(b =>
          b.Using<LandingDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );

  /// <summary>
  /// Preprocessed reviews, landed by DataProcessing. Conformed to
  /// <c>Reviews.ShuttleId → Shuttles.Id</c> on the way to production.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("LandingReviews")
        .Bind(b =>
          b.Using<LandingDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );
}
