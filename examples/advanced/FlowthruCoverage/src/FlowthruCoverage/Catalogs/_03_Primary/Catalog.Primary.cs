using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
using FlowthruCoverage.Flows.Coverage.Steps;
using FlowthruCoverage.Flows.Reporting.Steps;
#endif

namespace FlowthruCoverage.Catalogs;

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
          condition: f =>
            f.BranchesValid
            >= Math.Max(
              f.UnitBranchesCovered,
              Math.Max(f.IntegrationBranchesCovered, f.PeerBranchesCovered)
            ),
          label: "covered branches should not exceed the line's branches"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/line_facts.csv"))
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
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/unit_reconciliation.csv"))
    );

  /// <summary>Lines of each library each entry ran, over the library's coverable lines: the heatmap's cells.</summary>
  public IItem<IEnumerable<PackageCoverageRow>> PackageCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageRow>>("PackageCoverage")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/package_coverage.csv"))
    );

  /// <summary>Method coverage nested library → namespace → class → method, counted from <see cref="LineFacts"/>.</summary>
  public IItem<IEnumerable<PackageCoverageReport>> MethodCoverage =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageReport>>("MethodCoverage")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("03_Primary/method_coverage.json"))
    );

  /// <summary>One row per method (per overload): the fraction of its lines covered, least covered first.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodHitSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodHitSummary")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/method_hit_summary.csv"))
    );

  /// <summary>One row per method name, overloads merged, with how many overloads no entry ran.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> MethodNameSummary =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("MethodNameSummary")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("03_Primary/method_name_summary.csv"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(LineFacts))]
  public class LineFactsTests : FUnitCatalogContext
  {
    private static LineFact Fact(int line = 1) =>
      BuildMethodCoverageStep.Tests.Fact(
        "Pkg.Foo",
        "Bar",
        line,
        "Pkg.Tests",
        branchesValid: 2,
        unitBranches: 2
      );

    [FUnitItemTest]
    public void DistinctLines_PassEveryRule() =>
      Assert.That(Evaluate([Fact(1), Fact(2)]).Failures, Is.Empty);

    [FUnitItemTest]
    public void LineTwice_Fails() =>
      Assert.That(
        Evaluate([Fact(), Fact()]).FailedOnly(label: "each source line should be one fact")
      );

    [FUnitItemTest]
    public void UnitCoverageWithoutAUnitEntry_Fails() =>
      Assert.That(
        Evaluate([Fact() with { UnitEntry = "" }])
          .FailedOnly(label: "unit coverage should come from a declared unit entry")
      );

    /// <summary>Each provenance's branches are held to the line's, not only the unit entry's.</summary>
    [FUnitItemTest]
    public void MoreBranchesCoveredThanTheLineHas_Fails()
    {
      const string rule = "covered branches should not exceed the line's branches";
      Assert.That(
        Evaluate([Fact() with { UnitBranchesCovered = 3 }]).FailedOnly(label: rule),
        "unit"
      );
      Assert.That(
        Evaluate([Fact() with { IntegrationBranchesCovered = 3 }]).FailedOnly(label: rule),
        "integration"
      );
      Assert.That(
        Evaluate([Fact() with { PeerBranchesCovered = 3 }]).FailedOnly(label: rule),
        "peer"
      );
    }
  }

  [FUnitItemTests(nameof(UnitReconciliation))]
  public class UnitReconciliationTests : FUnitCatalogContext
  {
    private static UnitReconciliationRow Unit(string library) =>
      BuildLibraryCoverageStep.Tests.Unit(library, lines: 2, covered: 1);

    [FUnitItemTest]
    public void OneEntryPerLibrary_Passes() =>
      Assert.That(Evaluate([Unit("A"), Unit("B")]).Failures, Is.Empty);

    [FUnitItemTest]
    public void LibraryWithTwoUnitEntries_Fails() =>
      Assert.That(
        Evaluate([Unit("A"), Unit("A") with { UnitEntry = "A.MoreTests" }])
          .FailedOnly(label: "each library should have at most one unit entry")
      );
  }
#endif
}
