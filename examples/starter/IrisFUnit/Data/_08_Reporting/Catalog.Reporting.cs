using Flowthru.Data.Catalog;
using IrisFUnit.Data._08_Reporting.Schemas;

namespace IrisFUnit.Data;

/// <summary>
/// Reporting data layer: Ad hoc analyses and visualizations.
/// </summary>
public partial class Catalog
{
  public IItem<MetricsSchema> Metrics =>
    Declare(
      Item.Of<MetricsSchema>("Metrics")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_08_Reporting/Datasets/metrics.json"))
    );
}
