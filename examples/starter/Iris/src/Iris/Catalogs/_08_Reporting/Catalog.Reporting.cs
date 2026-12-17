using Flowthru.Data.Catalog;
using Iris.Catalogs._08_Reporting.Schemas;

namespace Iris.Catalogs;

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
}
