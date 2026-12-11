using Flowthru.Data.Catalog;
using Flowthru.Data.Storage.EFCore;
using Flowthru.Extensions.EFCore.Bulk;
using SpaceflightsStagingSchema.Data._05_ModelInput.Schemas;

namespace SpaceflightsStagingSchema.Data;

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
            .WithSave(BulkSave.TruncateAndInsert<TrainingData, ProductionDbContext>())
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
            .WithSave(BulkSave.TruncateAndInsert<TestData, ProductionDbContext>())
            .WithScope(DbScope.Explicit(LandingCatalog.SharedScope))
        )
    );
}
