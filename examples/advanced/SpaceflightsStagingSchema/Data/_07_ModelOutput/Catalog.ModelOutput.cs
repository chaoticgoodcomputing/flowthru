using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Bulk;
using SpaceflightsStagingSchema.Data._07_ModelOutput.Schemas;

namespace SpaceflightsStagingSchema.Data;

public partial class ProductionCatalog
{
  /// <summary>Evaluation metrics for the trained model. Single row.</summary>
  public IItem<ModelMetrics> ModelMetrics =>
    Declare(
      Item.Of<ModelMetrics>("ModelMetrics")
        .CheckWriteTarget()
        .Bind(b => b.Using<ProductionDbContext>().EFCoreEntity())
    );

  /// <summary>
  /// Per-row model predictions on the test set. Bulk-inserted via
  /// <c>BulkSave.TruncateAndInsert</c>; consumed by Reporting as a deferred query handle.
  /// </summary>
  #region docs:item-efcore-bulk
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithSave(BulkSave.TruncateAndInsert<ModelPredictions, ProductionDbContext>())
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
  #endregion
}
