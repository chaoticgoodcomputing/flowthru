using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using FlowthruCoverage.Data._03_Primary.Schemas;

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  /// <summary>
  /// The canonical fact table: one row per coverable line of each library, with
  /// who covered it. Every published coverage figure counts these rows through
  /// <c>CoverageDefinition</c>.
  /// </summary>
  public IItem<IEnumerable<LineFact>> LineFacts =>
    Declare(
      Item.Of<IEnumerable<LineFact>>("LineFacts")
        .Check(
          condition: r => r.DuplicateValues(f => (f.RepoPath, f.LineNumber)).MustBe(0),
          label: "each source line should be one fact"
        )
        .CheckEach(
          condition: f => !f.UnitCovered || f.UnitEntry.Length > 0,
          label: "unit coverage should come from a declared unit entry"
        )
        .CheckEach(
          condition: f => f.BranchesValid >= Math.Max(f.UnitBranchesCovered, Math.Max(f.IntegrationBranchesCovered, f.PeerBranchesCovered)),
          label: "covered branches should not exceed the line's branches"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/line_facts.csv"))
    );

  /// <summary>
  /// Each library's unit entry with the run manifest's count of its target
  /// assembly and the linked-source lines that count leaves to another library:
  /// the evidence <c>LibraryCoverage</c> reconciles its unit figures against.
  /// </summary>
  public IItem<IEnumerable<UnitReconciliationRow>> UnitReconciliation =>
    Declare(
      Item.Of<IEnumerable<UnitReconciliationRow>>("UnitReconciliation")
        .Check(
          condition: r => r.DuplicateValues(u => u.Library).MustBe(0),
          label: "each library should have at most one unit entry"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/unit_reconciliation.csv"))
    );

  /// <summary>Lines of each library each entry ran, over the library's coverable lines: the heatmap's cells.</summary>
  public IItem<IEnumerable<PackageCoverageRow>> PackageCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageRow>>("PackageCoverage")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/package_coverage.csv"))
    );

  /// <summary>Method coverage nested library → namespace → class → method, counted from <see cref="LineFacts"/>.</summary>
  public IItem<IEnumerable<PackageCoverageReport>> MethodCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageReport>>("MethodCoverage")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_coverage.json"))
    );

  /// <summary>One row per method (per overload): the fraction of its lines covered, least covered first.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodHitSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodHitSummary")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_hit_summary.csv")
        )
    );

  /// <summary>One row per method name, overloads merged, with how many overloads no entry ran.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodNameSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodNameSummary")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_03_Primary/Datasets/method_name_summary.csv")
        )
    );
}
