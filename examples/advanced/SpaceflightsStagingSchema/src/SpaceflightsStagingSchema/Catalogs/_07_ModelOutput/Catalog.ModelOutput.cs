using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using SpaceflightsStagingSchema.Catalogs._07_ModelOutput.Schemas;

namespace SpaceflightsStagingSchema.Catalogs;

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
  /// Per-row model predictions on the test set. Bulk-inserted with
  /// <c>.WithBulkSave(BulkSave.TruncateAndInsert)</c>; consumed by Reporting as a deferred
  /// query handle.
  /// </summary>
  #region docs:item-efcore-bulk
  public IItem<IEnumerable<ModelPredictions>> ModelPredictions =>
    Declare(
      Item.Of<IEnumerable<ModelPredictions>>("ModelPredictions")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
  #endregion
}
