using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Catalogs._05_ModelInput.Schemas;

namespace SpaceflightsFUnit.Catalogs;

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
    Declare(
      Item.Of<IEnumerable<TestData>>("XTest")
        // EvaluateModel scores an empty test set as zero error, so an empty split would look perfect.
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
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
