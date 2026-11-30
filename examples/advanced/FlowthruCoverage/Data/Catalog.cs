using Flowthru.Data.Catalog;
using FlowthruCoverage.Flows.Reporting.Steps;

namespace FlowthruCoverage.Data;

public partial class Catalog : CatalogAbstract
{
  /// <summary>
  /// Unit-coverage report options sourced from
  /// <c>Flowthru:Flows:Reporting:UnitCoverageReportOptions</c>.
  /// Changing the threshold in <c>appsettings.json</c> invalidates the
  /// BuildUnitCoverageReport step's cached output automatically.
  /// </summary>
  public IItem<BuildUnitCoverageReportStep.Options> UnitCoverageReportOptions =>
    Declare(
      Item.Of<BuildUnitCoverageReportStep.Options>("UnitCoverageReportOptions")
        .CheckExists()
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:UnitCoverageReportOptions")
        )
    );
}
