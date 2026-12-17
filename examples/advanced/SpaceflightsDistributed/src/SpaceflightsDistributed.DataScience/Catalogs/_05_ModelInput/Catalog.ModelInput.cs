using Flowthru.Data.Catalog;
using SpaceflightsDistributed.DataScience.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsDistributed.DataScience.Catalogs;

public partial class DataScienceCatalog
{
  /// <summary>Training split stored in memory — transient between pipeline runs.</summary>
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain").Bind(b => b.Memory()));

  /// <summary>Test split stored in memory — transient between pipeline runs.</summary>
  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(Item.Of<IEnumerable<TestData>>("XTest").Bind(b => b.Memory()));
}
