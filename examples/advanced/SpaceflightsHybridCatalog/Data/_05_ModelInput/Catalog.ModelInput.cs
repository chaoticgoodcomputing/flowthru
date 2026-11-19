using Flowthru.Data.Catalog;
using SpaceflightsHybridCatalog.Data._05_ModelInput.Schemas;

namespace SpaceflightsHybridCatalog.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Model input layer: in-memory in Development, SQLite tables in Staging and
/// Production.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain")
      .Bind((env, b) => env switch
      {
        Development => b.Memory(),
        Staging or Production => b.EFCoreTable<SpaceflightsDbContext>(),
      }));

  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(Item.Of<IEnumerable<TestData>>("XTest")
      .Bind((env, b) => env switch
      {
        Development => b.Memory(),
        Staging or Production => b.EFCoreTable<SpaceflightsDbContext>(),
      }));
}
