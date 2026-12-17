using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsDistributed.DataScience.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsDistributed.DataScience.Catalogs;

public partial class DataScienceCatalog
{
  /// <summary>Training split stored in memory — transient between pipeline runs.</summary>
  public IItem<IEnumerable<TrainingData>> TrainSplit =>
    Declare(Item.Of<IEnumerable<TrainingData>>("XTrain").Bind(b => b.Memory()));

  /// <summary>Test split stored in memory — transient between pipeline runs.</summary>
  public IItem<IEnumerable<TestData>> TestSplit =>
    Declare(
      Item.Of<IEnumerable<TestData>>("XTest")
        // EvaluateModel scores an empty test set as zero error, so an empty split would look perfect.
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Memory())
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(TestSplit))]
  public class TestSplitTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void OneRow_IsEnough() =>
      Assert.That(Evaluate(Samples.Of(new TestData())).Failures, Is.Empty);

    [FUnitItemTest]
    public void NoRows_FailsNotEmpty() =>
      Assert.That(Evaluate(Samples.Of<TestData>()).FailedOnly(label: "should not be empty"));
  }
#endif
}
