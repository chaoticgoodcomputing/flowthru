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
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/metrics.json"))
    );
}
