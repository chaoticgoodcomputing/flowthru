using System.Collections.Generic;
using Flowthru.Data.Catalog;
using Flowthru.Data.Storage;
using FlowthruCoverage.Data._03_Primary.Schemas;
using FlowthruCoverage.Data._04_Reporting.Schemas;

namespace FlowthruCoverage.Data;

public partial class Catalog
{
  public IItem<IEnumerable<PivotCoverageRow>> PivotCoverage =>
    Declare(
      Item.Of<IEnumerable<PivotCoverageRow>>("PivotCoverage")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/coverage_heatmap.csv")
        )
    );

  public IItem<byte[]> CoverageHeatmap =>
    Declare(
      Item.Of<byte[]>("CoverageHeatmap")
        .Bind(b =>
          b.Binary().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/coverage_heatmap.png")
        )
    );

  /// <summary>
  /// Flat project → directory → file → method icicle nodes augmented with
  /// line-level provenance counts (total / any / unit / integration). One
  /// row per node carries everything the downstream renderer needs to
  /// colour each tile by unit + integration + total coverage simultaneously.
  /// </summary>
  public IItem<IEnumerable<ProvenanceIcicleNode>> ProvenanceIcicleCoverage =>
    Declare(
      Item.Of<IEnumerable<ProvenanceIcicleNode>>("ProvenanceIcicleCoverage")
        .Bind(b =>
          b.Csv()
            .OnLocal(LocalRoot.Data)
            .At("_04_Reporting/Datasets/icicle_coverage_provenance.csv")
        )
    );

  /// <summary>
  /// Per-library Plotly icicle SVGs with provenance-encoded colour:
  /// <c>R = 1 − Integration%</c>, <c>G = Any%</c>, <c>B = 1 − Unit%</c>.
  /// One file per src project.
  /// </summary>
  public IItem<DirectoryOf<byte[]>> ProvenanceCoverageIcicles =>
    Declare(
      Item.Of<DirectoryOf<byte[]>>("ProvenanceCoverageIcicles")
        .Bind(b =>
          b.Directory(file => file.Binary())
            .OnLocal(LocalRoot.Data)
            .At("_04_Reporting/Datasets/icicles_provenance")
            .WithFilePattern("*.svg")
        )
    );

  /// <summary>Methods with zero total hits — full-signature variant — pre remote-source filter.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodHitsRaw =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodHitsRaw").Bind(b => b.Memory())
    );

  /// <summary>Methods with zero total hits — method-name variant — pre remote-source filter.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodNamesRaw =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodNamesRaw").Bind(b => b.Memory())
    );

  /// <summary>Methods with zero total hits — full-signature variant.</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodHits =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodHits")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/uncovered_method_hits.csv")
        )
    );

  /// <summary>Methods with zero total hits — method-name variant (overloads collapsed).</summary>
  public IItem<IEnumerable<MethodHitSummaryRow>> UncoveredMethodNames =>
    Declare(
      Item.Of<IEnumerable<MethodHitSummaryRow>>("UncoveredMethodNames")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/uncovered_method_names.csv")
        )
    );

  /// <summary>
  /// Markdown report ranking src libraries (and sub-trees within failing
  /// libraries) by unit-coverage gap, plus a per-library method checklist
  /// split into "quick wins" (covered by integration but not unit) and
  /// "cold spots" (no coverage at all).
  /// </summary>
  public IItem<byte[]> UnitCoverageReport =>
    Declare(
      Item.Of<byte[]>("UnitCoverageReport")
        .Bind(b =>
          b.Binary().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/unit_coverage_report.md")
        )
    );

  /// <summary>Per-source-package coverage rolled up to the maximum across test projects.</summary>
  public IItem<IEnumerable<PackageCoverageMaxRow>> PackageCoverageMax =>
    Declare(
      Item.Of<IEnumerable<PackageCoverageMaxRow>>("PackageCoverageMax")
        .Bind(b =>
          b.Csv().OnLocal(LocalRoot.Data).At("_04_Reporting/Datasets/package_coverage_max.csv")
        )
    );
}
