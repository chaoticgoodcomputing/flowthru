using System.Collections.Generic;
using Flowthru.Data.Catalog;
using Flowthru.Data.Quality;
using Flowthru.Data.Storage;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Reporting.Steps;
#if FUNIT_ENABLED
using Flowthru.Step.Testing;
using FlowthruCoverage.Flows.Coverage.Steps;
#endif

namespace FlowthruCoverage.Catalogs;

public partial class Catalog
{
  /// <summary>The heatmap's cells (entry × library) and grey ghost anchors, from <see cref="PackageCoverage"/>.</summary>
  public IItem<IEnumerable<PivotCoverageRow>> PivotCoverage =>
    Declare(
      Item.Of<IEnumerable<PivotCoverageRow>>("PivotCoverage")
        // The heatmap keeps the highest of two cells in one place, so a
        // duplicate would be hidden rather than drawn.
        .Check(
          condition: r => r.DuplicateValues(c => (c.TestProject, c.Library)).MustBe(0),
          label: "each entry and library should have one cell"
        )
        // The colour scale draws -1 grey, for "not measured".
        .CheckEach(
          condition: c =>
            c.IsGhost ? c.CoveragePercent == -1 : c.CoveragePercent is >= 0 and <= 100,
          label: "only a ghost should have a percent outside 0 to 100"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("04_Reporting/coverage_heatmap.csv"))
    );

  public IItem<byte[]> CoverageHeatmap =>
    Declare(
      Item.Of<byte[]>("CoverageHeatmap")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("04_Reporting/coverage_heatmap.png"))
    );

  /// <summary>
  /// Flat library → directory → file → method icicle nodes, each with its state
  /// and its line and branch counts by provenance, counted from the fact table.
  /// Feeds the icicle renderer and the report's drill-down and method checklist.
  /// </summary>
  public IItem<IEnumerable<ProvenanceIcicleNode>> ProvenanceIcicleCoverage =>
    Declare(
      Item.Of<IEnumerable<ProvenanceIcicleNode>>("ProvenanceIcicleCoverage")
        // Plotly draws only one of two nodes that share an id, without an error.
        .Check(
          condition: r => r.DuplicateValues(n => n.Id).MustBe(0),
          label: "node ids should be unique"
        )
        .CheckEach(
          condition: n => (n.ParentId.Length == 0) == (n.Level == "Project"),
          label: "only a library should have no parent"
        )
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("04_Reporting/icicle_coverage_provenance.csv")
        )
    );

  /// <summary>
  /// Per-library Plotly icicle SVGs with provenance-encoded colour:
  /// <c>R = 1 − Integration%</c>, <c>G = Combined%</c>, <c>B = 1 − Unit%</c>;
  /// what was not measured is grey. One file per library, each headed by the run.
  /// </summary>
  public IItem<DirectoryOf<byte[]>> ProvenanceCoverageIcicles =>
    Declare(
      Item.Of<DirectoryOf<byte[]>>("ProvenanceCoverageIcicles")
        .Bind(b =>
          b.Directory(file => file.Binary())
            .OnLocal(LocalRoot.Data)
            .At("04_Reporting/icicles_provenance")
            .WithFilePattern("*.svg")
        )
    );

  /// <summary>Methods (full signature) none of whose coverable lines any entry ran.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodHits =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodHits")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("04_Reporting/uncovered_method_hits.csv"))
    );

  /// <summary>Method names (overloads collapsed) with at least one overload no entry ran.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodNames =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodNames")
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("04_Reporting/uncovered_method_names.csv"))
    );

  /// <summary>
  /// The markdown coverage report: run header and warnings, a scoreboard of
  /// line and branch coverage by provenance, what was not measured, drill-downs
  /// for libraries below the unit threshold, cold spots and quick wins ranked
  /// by real fractions, and an exclusions appendix.
  /// </summary>
  public IItem<byte[]> UnitCoverageReport =>
    Declare(
      Item.Of<byte[]>("UnitCoverageReport")
        .Bind(b => b.Binary().OnLocal(LocalRoot.Data).At("04_Reporting/unit_coverage_report.md"))
    );

  /// <summary>
  /// The header every output carries: run, commit, collection time, coverage
  /// tool and settings, gated tiers, tests that did not run, the contract verdict
  /// and the warnings a reader must see first. The CSVs carry its run id; this
  /// file is their sidecar.
  /// </summary>
  public IItem<ReportHeader> ReportHeader =>
    Declare(
      Item.Of<ReportHeader>("ReportHeader")
        .Observe(metric: h => h.ContractVerdict, label: "contract verdict")
        .Observe(metric: h => h.Warnings.Count, label: "warnings")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("04_Reporting/report_header.json"))
    );

  /// <summary>The header's banner lines and warnings, for the charts.</summary>
  public IItem<ReportBanner> ReportBanner =>
    Declare(
      Item.Of<ReportBanner>("ReportBanner")
        .Bind(b => b.Json().OnLocal(LocalRoot.Data).At("04_Reporting/report_banner.json"))
    );

  /// <summary>
  /// One row per library: state, line and branch coverage by unit, integration,
  /// peer and combined provenance, file states, and the run manifest's own
  /// count of the unit target. Every library percent in every output equals
  /// this table's. Its checks hold the unit figures to the runner's counts and
  /// keep a percent off anything that was not measured.
  /// </summary>
  public IItem<IEnumerable<LibraryCoverageRow>> LibraryCoverage =>
    Declare(
      Item.Of<IEnumerable<LibraryCoverageRow>>("LibraryCoverage")
        .CheckEach(
          condition: BuildLibraryCoverageStep.Reconciles,
          label: "unit coverage should reconcile with the run manifest"
        )
        .CheckEach(
          condition: BuildLibraryCoverageStep.PercentsMatchStates,
          label: "only measured coverage should have a percent"
        )
        .Check(
          condition: r => r.DuplicateValues(l => l.Library).MustBe(0),
          label: "each library should be one row"
        )
        .Observe(
          metric: rows =>
            string.Join(
              ", ",
              rows.Where(r => !BuildLibraryCoverageStep.Reconciles(r))
                .Select(r =>
                  $"{r.Library}: {r.UnitCovered}+{r.LinkedInCovered}/{r.Lines}+{r.LinkedInLines} vs manifest {r.ManifestTargetCovered}/{r.ManifestTargetLines}"
                )
            )
              is { Length: > 0 } m
              ? m
              : "none",
          label: "manifest mismatches"
        )
        .Bind(b => b.Csv().OnLocal(LocalRoot.Data).At("04_Reporting/library_coverage.csv"))
    );

#if FUNIT_ENABLED
  [FUnitItemTests(nameof(LibraryCoverage))]
  public class LibraryCoverageTests : FUnitCatalogContext
  {
    private static LibraryCoverageRow Row() =>
      BuildLibraryCoverageStep
        .Create()(
          (
            [
              BuildProvenanceIcicleStep.Tests.Fact("A.cs", 1, "Pkg.Tests"),
              BuildProvenanceIcicleStep.Tests.Fact("A.cs", 2, ""),
            ],
            [BuildLibraryCoverageStep.Tests.Unit("Pkg", 2, 1)],
            [BuildLineFactsStep.Tests.Library("Pkg")],
            Fixtures.Record(examples: true),
            []
          )
        )
        .Single();

    [FUnitItemTest]
    public void BuiltRow_PassesEveryRule() => Assert.That(Evaluate([Row()]).Failures, Is.Empty);

    [FUnitItemTest]
    public void UnitCountsOffTheManifest_Fail() =>
      Assert.That(
        Evaluate([Row() with { ManifestTargetCovered = 2 }])
          .FailedOnly(label: "unit coverage should reconcile with the run manifest")
      );

    /// <summary>A unit entry that lost changed files of its target counts less than the runner did, and is not held to its count.</summary>
    [FUnitItemTest]
    public void UnitEntryWithDroppedTargetFiles_IsNotReconciled() =>
      Assert.That(
        Evaluate([Row() with { ManifestTargetCovered = 2, UnitDroppedFiles = 1 }]).Failures,
        Is.Empty
      );

    [FUnitItemTest]
    public void UnmeasuredUnitWithAPercent_Fails() =>
      Assert.That(
        Evaluate([Row() with { UnitState = "unmeasured", ManifestTargetLines = 0 }])
          .FailedOnly(label: "only measured coverage should have a percent")
      );

    [FUnitItemTest]
    public void UnmeasuredLibraryShownAsZero_Fails() =>
      Assert.That(
        Evaluate([Row() with { State = "unmeasured", CombinedPercent = 0 }])
          .FailedOnly(label: "only measured coverage should have a percent")
      );

    [FUnitItemTest]
    public void LibraryTwice_Fails() =>
      Assert.That(Evaluate([Row(), Row()]).FailedOnly(label: "each library should be one row"));
  }

  [FUnitItemTests(nameof(PivotCoverage))]
  public class PivotCoverageTests : FUnitCatalogContext
  {
    private static PivotCoverageRow Cell(string library = "Pkg") =>
      new()
      {
        RunId = "lib",
        Section = "Library Tests",
        Subgroup = "Core",
        SrcSubgroup = "Core",
        SrcDependentCount = 0,
        TestProject = "Pkg.Tests",
        Library = library,
        CoveredLines = 1,
        TotalLines = 2,
        CoveragePercent = 50,
        IsGhost = false,
        GhostReason = "",
      };

    private static PivotCoverageRow Ghost() =>
      Cell("Dark") with
      {
        CoveredLines = 0,
        TotalLines = 0,
        CoveragePercent = -1,
        IsGhost = true,
        GhostReason = "not measured: no report instrumented this library",
      };

    [FUnitItemTest]
    public void CellAndGhost_PassEveryRule() =>
      Assert.That(Evaluate([Cell(), Ghost()]).Failures, Is.Empty);

    [FUnitItemTest]
    public void CellTwice_Fails() =>
      Assert.That(
        Evaluate([Cell(), Cell() with { CoveragePercent = 40 }])
          .FailedOnly(label: "each entry and library should have one cell")
      );

    [FUnitItemTest]
    public void MeasuredCellDrawnGrey_Fails() =>
      Assert.That(
        Evaluate([Cell() with { CoveragePercent = -1 }])
          .FailedOnly(label: "only a ghost should have a percent outside 0 to 100")
      );

    [FUnitItemTest]
    public void GhostDrawnAsZero_Fails() =>
      Assert.That(
        Evaluate([Ghost() with { CoveragePercent = 0 }])
          .FailedOnly(label: "only a ghost should have a percent outside 0 to 100")
      );
  }

  [FUnitItemTests(nameof(ProvenanceIcicleCoverage))]
  public class ProvenanceIcicleCoverageTests : FUnitCatalogContext
  {
    /// <summary>A library, its file and the file's method, as the step builds them.</summary>
    private static List<ProvenanceIcicleNode> Nodes()
    {
      LineFact[] facts = [BuildProvenanceIcicleStep.Tests.Fact("A.cs", 1, "Pkg.Tests")];
      return BuildProvenanceIcicleStep
        .Create()((facts, [BuildProvenanceIcicleStep.Tests.Library(facts)], []))
        .ToList();
    }

    [FUnitItemTest]
    public void BuiltTree_PassesEveryRule() => Assert.That(Evaluate(Nodes()).Failures, Is.Empty);

    [FUnitItemTest]
    public void NodeTwice_Fails() =>
      Assert.That(
        Evaluate(Nodes().Append(Nodes().Last())).FailedOnly(label: "node ids should be unique")
      );

    [FUnitItemTest]
    public void FileWithoutAParent_Fails() =>
      Assert.That(
        Evaluate(Nodes().Select(n => n.Level == "File" ? n with { ParentId = "" } : n))
          .FailedOnly(label: "only a library should have no parent")
      );
  }
#endif
}
