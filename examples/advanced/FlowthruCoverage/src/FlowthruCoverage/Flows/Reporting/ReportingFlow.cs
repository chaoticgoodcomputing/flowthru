using Flowthru.Flow;
using Flowthru.Step.Python;
using FlowthruCoverage.Catalogs;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._02_Intermediate.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Catalogs._04_Reporting.Schemas;
using FlowthruCoverage.Flows.Reporting.Steps;

namespace FlowthruCoverage.Flows.Reporting;

/// <summary>
/// Reporting pipeline: the run header, the library coverage table, the heatmap,
/// the icicles, the markdown report and the uncovered-method lists, all counted
/// from the canonical fact table.
/// </summary>
public static class ReportingFlow
{
  public static BuiltFlow Create(Catalog catalog, IPythonExecutor executor)
  {
    return FlowBuilder.CreateFlow(
      "Reporting",
      flow =>
      {
        // Every figure below is counted from LineFacts through
        // CoverageDefinition: the library table, the icicle nodes and the
        // heatmap cells are three views of one count, and the report and the
        // charts only format them.

        flow.AddStep<
          CoverageRunRecord,
          IEnumerable<CoverageRunInfo>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<DroppedCoverageRow>,
          ReportHeader
        >(
          label: "BuildReportHeader",
          transform: BuildReportHeaderStep.Create(),
          inputs: (
            catalog.CoverageRun,
            catalog.CoverageRuns,
            catalog.CoverageEntries,
            catalog.ProjectManifest,
            catalog.DroppedCoverage
          ),
          outputs: catalog.ReportHeader
        );

        flow.AddStep<ReportHeader, ReportBanner>(
          label: "BuildReportBanner",
          transform: BuildReportBannerStep.Create(),
          inputs: catalog.ReportHeader,
          outputs: catalog.ReportBanner
        );

        flow.AddStep<
          IEnumerable<LineFact>,
          IEnumerable<UnitReconciliationRow>,
          IEnumerable<ProjectManifestEntry>,
          CoverageRunRecord,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<LibraryCoverageRow>
        >(
          label: "BuildLibraryCoverage",
          transform: BuildLibraryCoverageStep.Create(),
          inputs: (
            catalog.LineFacts,
            catalog.UnitReconciliation,
            catalog.ProjectManifest,
            catalog.CoverageRun,
            catalog.SrcInventory
          ),
          outputs: catalog.LibraryCoverage
        );

        // Stale entries and entries with no data have no cells; they become
        // grey columns with their reason.
        flow.AddStep<
          IEnumerable<PackageCoverageRow>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<LibraryCoverageRow>,
          IEnumerable<PivotCoverageRow>
        >(
          label: "ClassifyCoverage",
          transform: ClassifyCoverageStep.Create(),
          inputs: (
            catalog.PackageCoverage,
            catalog.CoverageEntries,
            catalog.ProjectManifest,
            catalog.LibraryCoverage
          ),
          outputs: catalog.PivotCoverage
        );

        // Python steps opt into caching via @step(cacheable=True): the
        // framework folds the .py file hash, uv.lock and interpreter version
        // into their code version.
        flow.AddPythonStep(
          label: "GenerateCoverageHeatmap",
          module: "Flows.Reporting.Steps.generate_coverage_heatmap",
          function: "generate_coverage_heatmap",
          input: (catalog.PivotCoverage, catalog.ReportBanner),
          output: catalog.CoverageHeatmap,
          executor: executor
        );

        // ── Provenance icicle ──────────────────────────────────────────
        // One tree per library; each node carries its state and its unit,
        // integration, peer and combined counts. The renderer maps them to a
        // per-tile RGB and draws what was not measured grey.

        flow.AddStep<
          IEnumerable<LineFact>,
          IEnumerable<LibraryCoverageRow>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<ProvenanceIcicleNode>
        >(
          label: "BuildProvenanceIcicleCoverage",
          transform: BuildProvenanceIcicleStep.Create(),
          inputs: (catalog.LineFacts, catalog.LibraryCoverage, catalog.SrcInventory),
          outputs: catalog.ProvenanceIcicleCoverage
        );

        flow.AddPythonStep(
          label: "GenerateProvenanceCoverageIcicle",
          module: "Flows.Reporting.Steps.generate_coverage_icicle",
          function: "generate_provenance_coverage_icicle",
          input: (catalog.ProvenanceIcicleCoverage, catalog.ReportBanner),
          output: catalog.ProvenanceCoverageIcicles,
          executor: executor
        );

        flow.AddStep<
          IEnumerable<LibraryCoverageRow>,
          IEnumerable<ProvenanceIcicleNode>,
          ReportHeader,
          string,
          BuildUnitCoverageReportStep.Options,
          byte[]
        >(
          label: "BuildUnitCoverageReport",
          transform: BuildUnitCoverageReportStep.Create(),
          inputs: (
            catalog.LibraryCoverage,
            catalog.ProvenanceIcicleCoverage,
            catalog.ReportHeader,
            catalog.UnitCoverageReportTemplate,
            catalog.UnitCoverageReportOptions
          ),
          outputs: catalog.UnitCoverageReport
        );

        // Inline steps stay uncacheable: there's no [FlowthruStep] companion
        // to source a code version from.
        Func<IEnumerable<MethodHitSummaryRow>, IEnumerable<MethodHitSummaryRow>> filterUncovered =
          rows => rows.Where(r => r.CoveredLines == 0);
        Func<
          IEnumerable<MethodHitSummaryRow>,
          IEnumerable<MethodHitSummaryRow>
        > filterUncoveredNames = rows => rows.Where(r => r.UncoveredOverloads > 0);

        flow.AddStep<IEnumerable<MethodHitSummaryRow>, IEnumerable<MethodHitSummaryRow>>(
          label: "FilterUncoveredMethodHits",
          transform: filterUncovered,
          inputs: catalog.MethodHitSummary,
          outputs: catalog.UncoveredMethodHits
        );

        flow.AddStep<IEnumerable<MethodHitSummaryRow>, IEnumerable<MethodHitSummaryRow>>(
          label: "FilterUncoveredMethodNames",
          transform: filterUncoveredNames,
          inputs: catalog.MethodNameSummary,
          outputs: catalog.UncoveredMethodNames
        );
      }
    );
  }
}
