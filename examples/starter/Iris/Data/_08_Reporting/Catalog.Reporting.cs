using Flowthru.Data.Catalog;
using Iris.Data._08_Reporting.Schemas;

namespace Iris.Data;

/// <summary>
/// Reporting data layer: Ad hoc analyses and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<MetricsSchema> Metrics =>
    Declare(
      Item.Of<MetricsSchema>("Metrics")
        .Bind(b => b.Json().AtPath("_08_Reporting/Datasets/metrics.json"))
    );
}
