using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using IrisFUnit.Catalogs._05_ModelInput.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Model input data layer: Joined feature tables ("master tables").
/// </summary>
public partial class Catalog
{
  private static bool IsOneHot(TargetLabelSchema y) =>
    new[] { y.Setosa, y.Versicolor, y.Virginica }.Order().SequenceEqual([0, 0, 1]);

  public IItem<IEnumerable<FeatureVectorSchema>> TrainX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TrainX")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/train_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TrainY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TrainY")
        .CheckEach(condition: IsOneHot, label: "each row should mark exactly one species")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/train_y.json"))
    );

  public IItem<IEnumerable<FeatureVectorSchema>> TestX =>
    Declare(
      Item.Of<IEnumerable<FeatureVectorSchema>>("TestX")
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/test_x.json"))
    );

  public IItem<IEnumerable<TargetLabelSchema>> TestY =>
    Declare(
      Item.Of<IEnumerable<TargetLabelSchema>>("TestY")
        .CheckEach(condition: IsOneHot, label: "each row should mark exactly one species")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("05_ModelInput/test_y.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(TrainX))]
  public class TrainXTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/features_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/features_empty.json")]
    [Fails(label: "should not be empty")]
    public void NoRows_Fails() { }
  }

  [FUnitItemTests(nameof(TrainY))]
  public class TrainYTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/labels_typical.json")]
    public void Typical_PassesEveryCheck() { }

    // Stacked fixtures run the test once per file.
    [JsonFixture("Fixtures/labels_no_species.json")]
    [JsonFixture("Fixtures/labels_two_species.json")]
    [Fails(label: "each row should mark exactly one species")]
    public void NotOneHot_Fails() { }
  }

  [FUnitItemTests(nameof(TestX))]
  public class TestXTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/features_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/features_empty.json")]
    [Fails(label: "should not be empty")]
    public void NoRows_Fails() { }
  }

  [FUnitItemTests(nameof(TestY))]
  public class TestYTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/labels_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/labels_no_species.json")]
    [JsonFixture("Fixtures/labels_two_species.json")]
    [Fails(label: "each row should mark exactly one species")]
    public void NotOneHot_Fails() { }
  }
#endif
}
