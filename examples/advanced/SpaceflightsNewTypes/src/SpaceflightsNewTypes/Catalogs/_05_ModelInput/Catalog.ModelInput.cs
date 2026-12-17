using Flowthru.Data.Catalog;
using SpaceflightsNewTypes.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsNewTypes.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  /// <summary>Training dataset split from the model input table. Transient (memory only).</summary>
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain").Bind(b => b.Memory()));

  /// <summary>Test dataset split from the model input table. Transient (memory only).</summary>
  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(Item.Of<IEnumerable<TestData>>("XTest").Bind(b => b.Memory()));
}
