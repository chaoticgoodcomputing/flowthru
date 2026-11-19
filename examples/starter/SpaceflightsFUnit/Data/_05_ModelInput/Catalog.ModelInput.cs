using Flowthru.Data.Catalog;
using SpaceflightsFUnit.Data._05_ModelInput.Schemas;

namespace SpaceflightsFUnit.Data;

// PROTOTYPE — does not compile. See /examples/starter/SpaceflightsFUnit/PROTOTYPE.md.

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  // No `.Bind`: SplitDataStep writes these and TrainModel / EvaluateModel read
  // them within the same run, so they get the implicit in-memory binding.
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain"));

  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(Item.Of<IEnumerable<TestData>>("XTest"));
}
