using Flowthru.Data.Catalog;
using IrisPython.Catalogs._08_Reporting.Schemas;

namespace IrisPython.Catalogs;

/// <summary>
/// Reporting layer: Metrics, visualizations, and analysis outputs.
/// </summary>
public partial class Catalog
{
  public IItem<AccuracyReportSchema> AccuracyReport =>
    Declare(
      Item.Of<AccuracyReportSchema>("AccuracyReport")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/accuracy_report.json"))
    );
}
