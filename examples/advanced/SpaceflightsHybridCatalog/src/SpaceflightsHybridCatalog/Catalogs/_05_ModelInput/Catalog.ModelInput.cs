using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Catalogs._05_ModelInput.Schemas;
using static SpaceflightsHybridCatalog.Catalogs.Deployment;

namespace SpaceflightsHybridCatalog.Catalogs;

/// <summary>
/// Model input layer: in-memory in Development, SQLite tables in Staging and
/// Production.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(
      Item.Of<IEnumerable<TrainingData>>("XTrain")
        .CheckWriteTarget()
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Memory(),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreTable(),
            }
        )
    );

  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(
      Item.Of<IEnumerable<TestData>>("XTest")
        .CheckWriteTarget()
        .Bind(
          (env, b) =>
            env switch
            {
              Development => b.Memory(),
              Staging or Production => b.Using<SpaceflightsDbContext>().EFCoreTable(),
            }
        )
    );
}
