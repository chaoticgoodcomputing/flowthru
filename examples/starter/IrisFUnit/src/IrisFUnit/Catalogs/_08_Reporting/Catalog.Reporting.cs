using Flowthru.Data.Catalog;
using Flowthru.Step.Testing;
using IrisFUnit.Catalogs._08_Reporting.Schemas;

namespace IrisFUnit.Catalogs;

/// <summary>
/// Reporting data layer: Ad hoc analyses and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<MetricsSchema> Metrics =>
    Declare(
      Item.Of<MetricsSchema>("Metrics")
        .Check(
          condition: m => m.Accuracy is >= 0 and <= 1,
          label: "accuracy should be between 0 and 1"
        )
        // A report of all zeros has a valid accuracy, so the range alone would let it through.
        .Check(condition: m => m.NumTotal > 0, label: "should count at least one test row")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/metrics.json"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(Metrics))]
  public class MetricsTests : FUnitCatalogContext
  {
    [JsonFixture("Fixtures/metrics_typical.json")]
    public void Typical_PassesEveryCheck() { }

    [JsonFixture("Fixtures/metrics_accuracy_as_percentage.json")]
    [Fails(label: "accuracy should be between 0 and 1")]
    public void AccuracyAsPercentage_Fails() { }

    // What a report looks like when its values get lost on the way to the file: every field is
    // there, and accuracy is in range. [Passes] shows that only the row count gives it away.
    [JsonFixture("Fixtures/metrics_all_zero.json")]
    [Passes(label: "accuracy should be between 0 and 1")]
    [Fails(label: "should count at least one test row")]
    public void AllZeroReport_Fails() { }
  }
#endif
}
