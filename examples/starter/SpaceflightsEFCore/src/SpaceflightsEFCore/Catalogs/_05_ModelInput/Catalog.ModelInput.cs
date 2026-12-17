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
        // EvaluateModel scores an empty test set as zero error, so an empty split would look perfect.
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Using<SpaceflightsDbContext>().EFCoreTable())
    );
}
