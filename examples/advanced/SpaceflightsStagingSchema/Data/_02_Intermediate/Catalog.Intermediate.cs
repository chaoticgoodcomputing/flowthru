using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Bulk;
using SpaceflightsStagingSchema.Data._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class StagingCatalog
{
  /// <summary>
  /// Preprocessed company data, written to staging by DataProcessing and
  /// promoted to production with FK enforcement.
  /// </summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("StagingCompanies")
        .Bind(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedCompanySchema, StagingDbContext>())
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );

  /// <summary>
  /// Preprocessed shuttle data, written to staging by DataProcessing.
  /// Promoted under FK constraint <c>Shuttles.CompanyId → Companies.Id</c>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("StagingShuttles")
        .Bind(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedShuttleSchema, StagingDbContext>())
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );

  /// <summary>
  /// Preprocessed review data, written to staging by DataProcessing.
  /// Promoted under FK constraint <c>Reviews.ShuttleId → Shuttles.Id</c>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("StagingReviews")
        .Bind(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedReviewSchema, StagingDbContext>())
            .WithScope(DbScope.Explicit(SharedScope))
        )
    );
}
