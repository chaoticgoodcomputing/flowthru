using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using IrisFUnit.Catalogs._07_ModelOutput.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Model output data layer: Model predictions and scores.
/// </summary>
public partial class Catalog
{
  public IItem<IEnumerable<PredictionSchema>> Predictions =>
    Declare(
      Item.Of<IEnumerable<PredictionSchema>>("Predictions")
        .CheckEach(
          condition: p => p.PredictedClass is 0 or 1 or 2,
          label: "predicted class should be 0, 1 or 2"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("07_ModelOutput/predictions.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Predictions))]
  public class PredictionsTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/predictions_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/predictions_unknown_class.json")]
    [Fails(label: "predicted class should be 0, 1 or 2")]
    public void UnknownClass_Fails() { }
  }
#endif
}
