using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Step.Testing;
using IrisFUnit.Catalogs._01_Raw.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<IrisRawSchema>> IrisRaw =>
    Declare(
      Item.Of<IEnumerable<IrisRawSchema>>("IrisRaw")
        .CheckConformsToSchema()
        .Check(condition: r => r.RowCount().MustBeGreaterThan(0), label: "should not be empty")
        .CheckEach(
          condition: r =>
            r.SepalLength > 0 && r.SepalWidth > 0 && r.PetalLength > 0 && r.PetalWidth > 0,
          label: "measurements should be positive"
        )
        // Each species becomes a one-hot column, so an unknown one would have nowhere to go.
        .CheckEach(
          condition: r => r.Species is "setosa" or "versicolor" or "virginica",
          label: "species should be setosa, versicolor or virginica"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("01_Raw/iris.json"))
    );

#if FUNIT_ENABLED
  // Item tests: one class per item, one fixture file per test. The fixture stands in for the item's
  // own file, and [Fails] names every check expected to fail on it. With no [Fails], none may.
  [FUnitItemTests(nameof(IrisRaw))]
  public class IrisRawTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/iris_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/iris_empty.json")]
    [Fails(label: "should not be empty")]
    public void NoRows_Fails() { }

    [JsonFixture("Fixtures/iris_zero_petal_width.json")]
    [Fails(label: "measurements should be positive")]
    public void ZeroMeasurement_Fails() { }

    // A body is optional. Add one to assert what the attributes can't, like which rows failed.
    [JsonFixture("Fixtures/iris_unknown_species.json")]
    [Fails(label: "species should be setosa, versicolor or virginica")]
    public void UnknownSpecies_Fails(ItemReport<IrisRawSchema> report) =>
      Assert.That(
        report[label: "species should be setosa, versicolor or virginica"]
          .Offenders.Single()
          .Species,
        Is.EqualTo("tulip")
      );

    // Built-in checks are named through BuiltinChecks.
    [JsonFixture("Fixtures/iris_missing_species.json")]
    [Fails(label: BuiltinChecks.ShouldConformToSchema)]
    public void MissingSpecies_FailsSchemaConformance() { }
  }
#endif
}
