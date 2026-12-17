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
        .Check(
          condition: m => m.Accuracy is >= 0 and <= 1,
          label: "accuracy should be between 0 and 1"
        )
        // A report of all zeros has a valid accuracy, so the range alone would let it through.
        .Check(condition: m => m.TotalSamples > 0, label: "should count at least one test row")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("08_Reporting/accuracy_report.json"))
    );
}
