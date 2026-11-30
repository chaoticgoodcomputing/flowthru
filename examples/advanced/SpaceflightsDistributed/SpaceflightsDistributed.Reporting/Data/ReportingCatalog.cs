using Flowthru.Data.Catalog;
using SpaceflightsDistributed.Reporting.Flows.Reporting.Steps;

namespace SpaceflightsDistributed.Reporting.Data;

/// <summary>
/// Data catalog for the Reporting pipeline library.
/// Owns reporting outputs — capacity reports and visualization charts —
/// plus configuration-bound option records that flow into steps as
/// ordinary inputs.
/// </summary>
public partial class ReportingCatalog : CatalogAbstract
{
  /// <summary>Confusion-matrix options sourced from <c>Flowthru:Flows:Reporting:ConfusionMatrixOptions</c>.</summary>
  public IItem<CreateConfusionMatrixStep.Options> ConfusionMatrixOptions =>
    Declare(
      Item.Of<CreateConfusionMatrixStep.Options>("ConfusionMatrixOptions")
        .CheckExists()
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:ConfusionMatrixOptions")
        )
    );
}
