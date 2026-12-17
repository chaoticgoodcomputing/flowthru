using Flowthru.Data.Storage;
using Flowthru.Flow;
using FlowthruCoverage.Catalogs;
using FlowthruCoverage.Catalogs._01_Raw.Schemas;
using FlowthruCoverage.Catalogs._02_Intermediate.Schemas;
using FlowthruCoverage.Catalogs._03_Primary.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;

namespace FlowthruCoverage.Flows.Coverage;

/// <summary>Processes a staged coverage run's reports into coverage aggregates.</summary>
public static class CoverageAnalysisFlow
{
  public static BuiltFlow Create(Catalog catalog)
  {
    // The coverage input contract is the raw items' checks (Catalog.Raw.cs):
    // they run at pre-flight and before a step reads an item, so a staged run
    // that breaks the contract never reaches these steps. Every step is a
    // [FlowthruStep] pure transform, so a second invocation with unchanged
    // staged input is a no-op.
    return FlowBuilder.CreateFlow(
      "Coverage",
      pipeline =>
      {
        pipeline.AddStep<
          DirectoryOf<CoberturaReport>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<CoveragePackageRow>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<EntryFileRow>,
          IEnumerable<LineCoverageRow>,
          IEnumerable<DroppedCoverageRow>
        >(
          label: "FlattenCobertura",
          transform: FlattenCoberturaStep.Create(),
          inputs: (
            catalog.CoverageXmlFiles,
            catalog.CoverageEntries,
            catalog.CoveragePackages,
            catalog.SrcInventory,
            catalog.CoverageEntryFiles
          ),
          outputs: (catalog.LineCoverage, catalog.DroppedCoverage)
        );

        pipeline.AddStep<IEnumerable<LineCoverageRow>, IEnumerable<MethodLineRow>>(
          label: "FoldCompilerGenerated",
          transform: FoldCompilerGeneratedStep.Create(),
          inputs: catalog.LineCoverage,
          outputs: catalog.MethodLineCoverage
        );

        // The canonical fact table: every published figure counts these rows.
        // It stamps the staged id from the run record, which also puts
        // the record's contract checks in this flow's pre-flight.
        pipeline.AddStep<
          CoverageRunRecord,
          IEnumerable<MethodLineRow>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<LineFact>,
          IEnumerable<UnitReconciliationRow>
        >(
          label: "BuildLineFacts",
          transform: BuildLineFactsStep.Create(),
          inputs: (
            catalog.CoverageRun,
            catalog.MethodLineCoverage,
            catalog.CoverageEntries,
            catalog.ProjectManifest,
            catalog.SrcInventory
          ),
          outputs: (catalog.LineFacts, catalog.UnitReconciliation)
        );

        pipeline.AddStep<IEnumerable<LineFact>, IEnumerable<PackageCoverageRow>>(
          label: "AggregateCoverage",
          transform: AggregateCoverageStep.Create(),
          inputs: catalog.LineFacts,
          outputs: catalog.PackageCoverage
        );

        pipeline.AddStep<IEnumerable<LineFact>, IEnumerable<PackageCoverageReport>>(
          label: "BuildMethodCoverage",
          transform: BuildMethodCoverageStep.Create(),
          inputs: catalog.LineFacts,
          outputs: catalog.MethodCoverage
        );

        pipeline.AddStep<
          IEnumerable<PackageCoverageReport>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<MethodHitSummaryRow>
        >(
          label: "BuildMethodHitSummary",
          transform: BuildMethodHitSummaryStep.Create(),
          inputs: (catalog.MethodCoverage, catalog.ProjectManifest),
          outputs: catalog.MethodHitSummary
        );

        pipeline.AddStep<
          IEnumerable<PackageCoverageReport>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<MethodHitSummaryRow>
        >(
          label: "BuildMethodNameSummary",
          transform: BuildMethodNameSummaryStep.Create(),
          inputs: (catalog.MethodCoverage, catalog.ProjectManifest),
          outputs: catalog.MethodNameSummary
        );
      }
    );
  }
}
