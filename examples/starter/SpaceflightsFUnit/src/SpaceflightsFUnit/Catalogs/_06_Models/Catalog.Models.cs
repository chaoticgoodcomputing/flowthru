using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using SpaceflightsFUnit.Catalogs._06_Models.Schemas;

namespace SpaceflightsFUnit.Catalogs;

/// <summary>
/// Models data layer: Serialized trained models.
/// </summary>
public partial class Catalog
{
  public IItem<LinearRegressionModel> Regressor =>
    Declare(
      Item.Of<LinearRegressionModel>("Regressor")
        .Check(
          condition: m => m.Coefficients.Count == m.FeatureNames.Count,
          label: "should have one coefficient per feature"
        )
        .Check(
          condition: m => double.IsFinite(m.Intercept) && m.Coefficients.All(double.IsFinite),
          label: "intercept and coefficients should be finite"
        )
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("06_Models/regressor.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Regressor))]
  public class RegressorTests : FUnitCatalogContext
  {
    [FUnitItemTest]
    public void Typical_PassesEveryCheck() =>
      Assert.That(
        EvaluateValue(
          new LinearRegressionModel
          {
            Intercept = 912.5,
            Coefficients = [12.5, -3.0],
            FeatureNames = ["engines", "crew"],
          }
        ).Failures,
        Is.Empty
      );

    [FUnitItemTest]
    public void MissingCoefficient_FailsPerFeatureCheck() =>
      Assert.That(
        EvaluateValue(
            new LinearRegressionModel
            {
              Intercept = 912.5,
              Coefficients = [12.5],
              FeatureNames = ["engines", "crew"],
            }
          )
          .FailedOnly(label: "should have one coefficient per feature")
      );

    [FUnitItemTest]
    public void UnsolvableFit_FailsFiniteCheck() =>
      Assert.That(
        EvaluateValue(
            new LinearRegressionModel
            {
              Intercept = 912.5,
              Coefficients = [12.5, double.NaN],
              FeatureNames = ["engines", "crew"],
            }
          )
          .FailedOnly(label: "intercept and coefficients should be finite")
      );
  }
#endif
}
