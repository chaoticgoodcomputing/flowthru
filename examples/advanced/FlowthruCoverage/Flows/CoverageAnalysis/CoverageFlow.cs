using Flowthru.Data.Storage;
using Flowthru.Flow;
using FlowthruCoverage.Data;
using FlowthruCoverage.Data._01_Raw.Schemas;
using FlowthruCoverage.Data._02_Intermediate.Schemas;
using FlowthruCoverage.Data._03_Primary.Schemas;
using FlowthruCoverage.Flows.Coverage.Steps;

namespace FlowthruCoverage.Flows.Coverage;

/// <summary>Verifies a staged coverage run against the input contract, then processes its reports into coverage aggregates.</summary>
public static class CoverageAnalysisFlow
{
  public static BuiltFlow Create(Catalog catalog)
  {
    // The first two steps are the coverage input contract's gates. Each
    // writes its findings; the findings' checks run when the next step loads
    // them, so a violation fails that step with the findings on disk, and
    // every later step depends on it, so a staged run that breaks the
    // contract never reaches analysis. Every step is a [FlowthruStep] pure transform, so a
    // second invocation with unchanged staged input is a no-op.
    return FlowBuilder.CreateFlow(
      "Coverage",
      pipeline =>
      {
        pipeline.AddStep<
          CoverageRunRecord,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<ProjectManifestEntry>,
          VerifyRunScopeStep.Options,
          IEnumerable<ContractFinding>
        >(
          label: "VerifyRunScope",
          transform: VerifyRunScopeStep.Create(),
          inputs: (
            catalog.CoverageRun,
            catalog.CoverageEntries,
            catalog.ProjectManifest,
            catalog.CoverageInputContract
          ),
          outputs: catalog.RunScopeFindings
        );

        pipeline.AddStep<
          DirectoryOf<CoberturaReport>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<CoveragePackageRow>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<ContractFinding>,
          IEnumerable<ContractFinding>
        >(
          label: "VerifyCoverageXml",
          transform: VerifyCoverageXmlStep.Create(),
          inputs: (
            catalog.CoverageXmlFiles,
            catalog.CoverageEntries,
            catalog.CoveragePackages,
            catalog.SrcInventory,
            catalog.RunScopeFindings
          ),
          outputs: catalog.CoverageContract
        );

        pipeline.AddStep<
          DirectoryOf<CoberturaReport>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<CoveragePackageRow>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<ContractFinding>,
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
            catalog.CoverageContract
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
        pipeline.AddStep<
          IEnumerable<MethodLineRow>,
          IEnumerable<CoverageEntryRow>,
          IEnumerable<ProjectManifestEntry>,
          IEnumerable<SrcInventoryEntry>,
          IEnumerable<LineFact>,
          IEnumerable<UnitReconciliationRow>
        >(
          label: "BuildLineFacts",
          transform: BuildLineFactsStep.Create(),
          inputs: (catalog.MethodLineCoverage, catalog.CoverageEntries, catalog.ProjectManifest, catalog.SrcInventory),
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
