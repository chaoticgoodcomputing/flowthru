using Flowthru.Data.Catalog;
using SpaceflightsGQL.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsGQL.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// Contains training and test splits ready for model consumption.
/// </summary>
public partial class Catalog
{
  /// <summary>
  /// Training dataset split from the model input table. Transient (memory only).
  /// </summary>
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain").Bind(b => b.Memory()));

  /// <summary>
  /// Test dataset split from the model input table. Transient (memory only).
  /// </summary>
  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(Item.Of<IEnumerable<TestData>>("XTest").Bind(b => b.Memory()));
}
