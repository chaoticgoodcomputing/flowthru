using Flowthru.Data.Catalog;
using FlowthruCoverage.Flows.Coverage.Steps;
using FlowthruCoverage.Flows.Reporting.Steps;

namespace FlowthruCoverage.Data;

/// <summary>
/// The local roots this catalog's bindings sit under. <c>Program</c> binds them;
/// configuration can move them (<c>Flowthru:Roots:&lt;Name&gt;</c>).
/// </summary>
public static class Roots
{
  /// <summary>
  /// The staged coverage run: <c>Data/_01_Raw/Staged</c>, written by
  /// <c>scripts/stage-coverage.mjs</c>, or the committed fixture run when the
  /// example runs under the examples harness.
  /// </summary>
  public static readonly LocalRoot Staged = LocalRoot.Named("Staged");

  /// <summary>Checked-in report templates: <c>Data/_01_Raw/Templates</c>.</summary>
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

  /// <summary>
  /// The coverage input contract's declared skips, sourced from
  /// <c>Flowthru:Flows:Coverage:InputContract</c>: test projects in the
  /// solution that no coverage run measures, each with its reason.
  /// </summary>
  public IItem<VerifyRunScopeStep.Options> CoverageInputContract =>
    Declare(
      Item.Of<VerifyRunScopeStep.Options>("CoverageInputContract")
        .Bind(b => b.FromConfiguration().AtSection("Flowthru:Flows:Coverage:InputContract"))
    );
}
