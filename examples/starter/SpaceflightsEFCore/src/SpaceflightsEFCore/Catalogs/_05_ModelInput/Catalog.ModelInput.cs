using Flowthru.Data.Catalog;
using SpaceflightsEFCore.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsEFCore.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  #region docs:item-efcore-table
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(
      Item.Of<IEnumerable<TrainingData>>("XTrain")
        .CheckWriteTarget()
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );
  #endregion

  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(
      Item.Of<IEnumerable<TestData>>("XTest")
        .CheckWriteTarget()
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );
}
