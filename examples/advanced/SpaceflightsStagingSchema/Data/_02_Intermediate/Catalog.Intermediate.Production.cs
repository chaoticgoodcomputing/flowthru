using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Bulk;
using SpaceflightsStagingSchema.Data._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class ProductionCatalog
{
  /// <summary>
  /// Production companies. Promotion target for staging companies; read by
  /// downstream flows as a deferred queryable handle.
  /// </summary>
  public IItem<IEnumerable<PreprocessedCompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("ProductionCompanies")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedCompanySchema, ProductionDbContext>())
            .WithScope(DbScope.Explicit(StagingCatalog.SharedScope))
        )
    );

  /// <summary>
  /// Production shuttles. FK-constrained to <see cref="Companies"/>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("ProductionShuttles")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedShuttleSchema, ProductionDbContext>())
            .WithScope(DbScope.Explicit(StagingCatalog.SharedScope))
        )
    );

  /// <summary>
  /// Production reviews. FK-constrained to <see cref="Shuttles"/>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("ProductionReviews")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.Insert<PreprocessedReviewSchema, ProductionDbContext>())
            .WithScope(DbScope.Explicit(StagingCatalog.SharedScope))
        )
    );
}
