using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using IrisFUnit.Catalogs._06_Models.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<ModelWeightsSchema> IrisModel =>
    Declare(
      Item.Of<ModelWeightsSchema>("IrisModel")
        // The weights are a flattened matrix, and Predict indexes into it by these dimensions.
        .Check(
          condition: m => m.Weights.Count == (m.NumFeatures + 1) * m.NumClasses,
          label: "each class should have a bias and one weight per feature"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/iris_model.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(IrisModel))]
  public class IrisModelTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/model_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/model_without_bias.json")]
    [Fails(label: "each class should have a bias and one weight per feature")]
    public void MissingBias_Fails() { }
  }
#endif
}
