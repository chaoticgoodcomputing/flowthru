using Flowthru.Data.Catalog;

namespace SimpleEffectsExample.Data;

/// <summary>
/// Raw data layer: Immutable source data, never modified.
/// </summary>
public partial class Catalog
{
  /// <summary>
  /// Format string consumed by the reporting step. <c>{0}</c> is substituted with
  /// the fetched UTC timestamp.
  /// </summary>
  public IItem<string> ReportTemplate =>
    Declare(
      Item.Of<string>("ReportTemplate")
        .CheckExists()
        .CheckConformsToSchema()
        .Bind(b => b.Text().AtPath("_01_Raw/Datasets/report-template.txt"))
    );
}
