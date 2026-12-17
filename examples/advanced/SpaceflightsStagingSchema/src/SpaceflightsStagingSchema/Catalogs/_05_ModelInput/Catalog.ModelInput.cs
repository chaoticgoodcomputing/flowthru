using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using SpaceflightsStagingSchema.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsStagingSchema.Catalogs;

public partial class ProductionCatalog
{
  /// <summary>Training dataset with features and labels.</summary>
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(
      Item.Of<IEnumerable<TrainingData>>("XTrain")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );

  /// <summary>Test dataset with features and labels for model evaluation.</summary>
  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(
      Item.Of<IEnumerable<TestData>>("XTest")
        .CheckWriteTarget()
        .Bind(b =>
          b.Using<ProductionDbContext>()
            .EFCoreQuery()
            .WithBulkSave(BulkSave.TruncateAndInsert)
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
}
