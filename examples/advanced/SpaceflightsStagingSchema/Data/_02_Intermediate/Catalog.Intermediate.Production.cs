using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage.EFCore;
using SpaceflightsStagingSchema.Data._02_Intermediate.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class ProductionCatalog
{
  /// <summary>
  /// Production companies. Staged: Conform writes the <c>staging</c> schema,
  /// the rating check audits the rows there, and only then are they
  /// published into <c>public</c>. Downstream flows read it as a deferred
  /// query.
  /// </summary>
  #region docs:staged-efcore-item
  public IItem<IEnumerable<PreprocessedCompanySchema>> Companies =>
    Declare(
      Item.Of<IEnumerable<PreprocessedCompanySchema>>("ProductionCompanies")
        .CheckWriteTarget()
        .CheckEach(
          condition: c => c.CompanyRating is >= 0m and <= 1m,
          label: "rating should be between 0 and 1",
          at: CheckAt.AfterWrite
        )
        .Staged(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
  #endregion

  /// <summary>
  /// Production shuttles, under the foreign key <c>Shuttles.CompanyId →
  /// Companies.Id</c>. Staged like <see cref="Companies"/>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedShuttleSchema>> Shuttles =>
    Declare(
      Item.Of<IEnumerable<PreprocessedShuttleSchema>>("ProductionShuttles")
        .CheckWriteTarget()
        .Staged(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );

  /// <summary>
  /// Production reviews, under the foreign key <c>Reviews.ShuttleId →
  /// Shuttles.Id</c>. Staged like <see cref="Companies"/>.
  /// </summary>
  public IItem<IEnumerable<PreprocessedReviewSchema>> Reviews =>
    Declare(
      Item.Of<IEnumerable<PreprocessedReviewSchema>>("ProductionReviews")
        .CheckWriteTarget()
        .Staged(b =>
          b.Using<StagingDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
}
