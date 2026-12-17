using Flowthru.Data.Catalog;
using FlowthruCoverage.Flows.Reporting.Steps;

namespace FlowthruCoverage.Catalogs;

/// <summary>
/// The local roots this catalog's bindings sit under. <c>Program</c> binds them;
/// configuration can move them (<c>Flowthru:Roots:&lt;Name&gt;</c>).
/// </summary>
public static class Roots
{
  /// <summary>
  /// The staged coverage run: <c>data/01_Raw/Staged</c>, written by
  /// <c>scripts/stage-coverage.mjs</c>, or the committed sample run
  /// (<c>data/01_Raw/SampleRun</c>) when nothing has been staged.
  /// </summary>
  public static readonly LocalRoot Staged = LocalRoot.Named("Staged");

  /// <summary>Checked-in report templates: <c>data/01_Raw</c>.</summary>
  public static readonly LocalRoot Templates = LocalRoot.Named("Templates");
}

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
        .Bind(b =>
          b.FromConfiguration().AtSection("Flowthru:Flows:Reporting:UnitCoverageReportOptions")
        )
    );
}
