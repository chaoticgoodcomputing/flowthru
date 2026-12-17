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
        .Check(
          condition: m => m.MeanAbsoluteError >= 0m,
          label: "mean error should not be negative"
        )
        .Check(
          condition: m => m.MaxError >= m.MeanAbsoluteError,
          label: "max error should be at least the mean error"
        )
        .Check(condition: m => m.R2Score <= 1m, label: "r2 score should be at most 1")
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
        .CheckEach(
          condition: p => double.IsFinite(p.Actual) && double.IsFinite(p.Predicted),
          label: "predictions should be finite"
        )
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
  #endregion
}
