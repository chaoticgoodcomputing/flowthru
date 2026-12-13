# FlowthruCoverage Advanced

> [!NOTE]
> How does Flowthru analyze its own test coverage with full control over the output shape?

Flowthru is the analytical workload analyzing itself here. This pipeline reads the Cobertura XML produced by `dotnet test` across the Flowthru monorepo and renders a custom artifact set — a per-library coverage table, per-library provenance icicles with RGB unit/integration encoding, a coverage heatmap, two forms of uncovered-method audit, and a templated Markdown work-queue — that off-the-shelf tools like ReportGenerator and CodeCov don't surface. It exists because the team wanted analytical shapes those tools wouldn't give them.

This project:

- Reads one declared run of the repo's [coverage runner](../../../scripts/coverage-runner/run.mjs), staged by [`stage-coverage.mjs`](./scripts/stage-coverage.mjs): the run's Cobertura reports, its manifest, the solution's projects and the `src/` inventory at the measured commit.
- Runs a `Coverage` Flow (C# Steps) that first verifies the staged run against a coverage input contract, then flattens Cobertura XML to row form keyed by repo-relative path, folds compiler-generated code into the methods it was written in, and builds the canonical line-level fact table (`line_facts.csv`) that every figure downstream counts, plus method-level summaries.
- Runs a `Reporting` Flow (mixed C# + Python) that builds the run header and the per-library coverage table, lays out the heatmap by each test project's declared target, renders a Plotly heatmap (Python) and per-library provenance icicle SVGs (Python), produces two forms of uncovered-method audit, and templates a Markdown work-queue from a checked-in `.md` template.
- Runs on demand via `nx run FlowthruCoverage:run`, not gated into CI — the artifacts surface the *state* of coverage for the team to act on, not pass/fail.

**This is not a template** — `dotnet new` does not scaffold it, and the analysis is hard-wired to the Flowthru monorepo's directory structure, project-naming conventions, and Cobertura XML schema. Assumes you've worked through [Spaceflights](../../starter/Spaceflights/) and [SpaceflightsPython](../../starter/SpaceflightsPython/).

## Getting Started

Requires Python 3.10+ and the [`uv`](https://docs.astral.sh/uv/) CLI. Run the commands from the **repo root**:

```bash
uv sync --project examples/advanced/FlowthruCoverage                   # bootstrap the Python venv
node scripts/coverage-runner/run.mjs --projects default --examples all  # one coverage run: every library test project and every example
nx run FlowthruCoverage:run                                            # stage that run, then run the analysis
```

`nx run FlowthruCoverage:run:with-tests` does the last two in one go. A full run takes a while (every test project and every example, each under coverlet); the analysis then takes about a minute.

No coverage is committed. The reports always describe one run, at one commit, and say which (see [Input selection](#input-selection) below).

### Input selection

[`stage-coverage.mjs`](./scripts/stage-coverage.mjs) stages exactly one declared run into `Data/_01_Raw/Staged/` (gitignored), replacing whatever was staged before:

```bash
node examples/advanced/FlowthruCoverage/scripts/stage-coverage.mjs                       # dist/coverage/last-run
node examples/advanced/FlowthruCoverage/scripts/stage-coverage.mjs --run <run-id|dir>     # a specific run
node examples/advanced/FlowthruCoverage/scripts/stage-coverage.mjs --run <lib-run> --examples-run <examples-run>
```

It reads the run's `manifest.json` and refuses, listing every reason, a run that failed, didn't finish, was filtered, or didn't measure every library test project. Examples come from the same run when it measured them. A separate examples run is accepted only if it measured the same commit and the same working tree, with the same configuration, collector and runsettings; anything else is refused rather than mixed. With no examples, integration coverage is reported as not measured, never as zero.

It stages:

| File | What |
| --- | --- |
| `staged.json` | which run(s), commit, tree state, runsettings (hash, include/exclude filters), gated test tiers |
| `entries.csv` | one row per test project or example: status, declared target, totals, tests that did not run and why |
| `packages.csv` | one row per (entry, instrumented assembly): lines, hits, whether it is the entry's target |
| `coverage/<Entry>.xml` | each entry's Cobertura report, verified against the manifest's sha256 |
| `projects.csv` | the solution's projects (from `Flowthru.slnx` and the csproj files at the commit) |
| `src_inventory.csv` | every `.cs` under `src/` at the commit, with its owning project, exact line count and any `ExcludeByFile` glob that matches it |

The project list and inventory are read from git at the measured commit, so they describe the code the run measured even if the working tree has moved on. A run that measured uncommitted changes to `src/` is staged only while the working tree still matches it.

To analyse a staged run kept elsewhere, point the flows at it: `FLOWTHRU_COVERAGE_Flowthru__Roots__Staged=<dir> dotnet run`.

### The coverage input contract

The flows refuse inputs that would make the numbers lie. Rules on a single input are checks on its catalog item, so they run at pre-flight, before any step; rules that compare inputs run in the `Coverage` flow's first two steps. Those write their findings (`run_scope_findings.csv`, `coverage_contract.csv` under `_02_Intermediate/Datasets/`), and the findings' checks fail the next step when it loads them, listing every violation in the run log:

| Rule | Where |
| --- | --- |
| one commit: every entry measured the staged commit, from a staged run | `CoverageRun`, `CoverageEntries` checks; `VerifyRunScope` |
| one build: runs paired by tree and settings; each assembly has the same instrumented lines in every report | `CoverageRun` check; `VerifyCoverageXml` |
| complete set: every library test project measured, every example measured when examples are staged, every solution test project measured or declared skipped, no entry outside the solution | `CoverageRun` checks; `VerifyRunScope` |
| run status: runs passed, finished, unfiltered; every expected entry ok | `CoverageRun`, `CoverageEntries` checks; `VerifyRunScope` |
| paths: no URL or absolute filenames; every covered file exists under `src/` at the commit, is owned by a library, and no line is past its end | `CoverageXmlFiles` checks; `VerifyCoverageXml` |
| exclusions disclosed: the runsettings hash and filters are recorded and shared by every run | `CoverageRun` check; `VerifyRunScope` |
| collection sanity: every report instruments something and hits its target (an example, anything); reports match the manifest's totals | `CoverageEntries`, `CoverageXmlFiles` checks; `VerifyCoverageXml` |

Declared skips live in `appsettings.json` under `Flowthru:Flows:Coverage:InputContract:DeclaredSkips`, each with its reason. A run from a dirty tree is accepted with a warning: staging verified what was measured, but no commit holds that code. Every judgement, holding or not, is written to `_02_Intermediate/Datasets/coverage_contract.csv`.

Two kinds of coverage are read but not kept, and each drop is a row of `_02_Intermediate/Datasets/dropped_coverage.csv`: assemblies an entry loaded but never ran (zero hits, not its target), and entries whose target has no code. A file compiled into several assemblies counts once, under the project that owns it.

The examples harness runs this example against a small committed fixture run (`Data/_01_Raw/Fixtures/staged-run/`, cut from a real run by [`make-fixture.mjs`](./scripts/make-fixture.mjs)) with its outputs under `.flowthru/fixture-run/`; set `FLOWTHRU_COVERAGE_INPUT=fixture` to do the same.

### What the numbers mean

Every percentage in every output is counted from one table, `_03_Primary/Datasets/line_facts.csv`, through one definition (`CoverageDefinition`):

- A **coverable line** is a line of a library's source that coverlet instrumented in at least one entry. A file compiled into several assemblies counts once, under the library that owns it; the compiling library's own tests' hits on it count as peer coverage of the owner.
- **Unit**: the library's unit entry — the test project the run manifest says targets it — ran the line in the library's own assembly. **Integration**: an example ran it. **Peer**: any other test project ran it. **Combined**: any of the three.
- A percent is covered ÷ coverable lines, rounded to one decimal. Branch percents count coverlet's branches on those lines; unit branches are exact, combined branches take the best single entry per line (a lower bound).
- Each library, file and kind of coverage is **measured** (with a percent), **excluded** by the runsettings (by file glob or by attribute; listed in the report's appendix), or **not measured** (no entry could have observed it). Not measured shows as `—` or grey, never as 0%.

The `library_coverage.csv` catalog item checks that each library's unit figures equal the run manifest's count of the unit entry's target, less the linked-in lines, and that nothing unmeasured carries a percent.

The headline outputs in [`Data/_04_Reporting/Datasets/`](./Data/_04_Reporting/Datasets/):

- [`unit_coverage_report.md`](./Data/_04_Reporting/Datasets/unit_coverage_report.md) — the prescriptive work-queue. It opens with the run header (run id, commit and dirty flag, collection time, coverlet version, runsettings hash, gated test tiers and the tests that did not run, the contract verdict) and its warnings; then a scoreboard of line and branch coverage by unit, integration, peer and combined provenance; what was not measured; drill-downs for libraries below the unit threshold; cold spots and quick wins ranked by the fraction of each method's lines covered; and an appendix of the runsettings rules and what each removed, dropped assemblies, compiler-generated lines and linked sources.
- [`library_coverage.csv`](./Data/_04_Reporting/Datasets/library_coverage.csv) — one row per library: states, line and branch counts and percents by provenance, file states, and the manifest counts it reconciles with.
- [`report_header.json`](./Data/_04_Reporting/Datasets/report_header.json) — the run header; the CSVs carry its run id per row.
- [`coverage_heatmap.png`](./Data/_04_Reporting/Datasets/coverage_heatmap.png) — share of each library's coverable lines each test project or example ran; grey marks libraries no report instrumented and entries that measured nothing.
- [`icicles_provenance/`](./Data/_04_Reporting/Datasets/icicles_provenance/) — per-library SVG icicle trees with RGB-encoded provenance; files no report measured are grey.
- [`uncovered_method_hits.csv`](./Data/_04_Reporting/Datasets/uncovered_method_hits.csv) and [`uncovered_method_names.csv`](./Data/_04_Reporting/Datasets/uncovered_method_names.csv) — two forms of the uncovered-method audit.

## Concepts

> **Reminder:** the patterns below illustrate how a real analytical workload composes in Flowthru, **not** a template to clone. The XML schemas, project-naming conventions, RGB encoding scheme, and report layout are tuned to the Flowthru monorepo specifically.

- **[Contract gates before analysis](./Flows/CoverageAnalysis/Steps/VerifyCoverageXmlStep.cs):** per-input rules are catalog item checks; cross-input rules are a gate Step that writes its findings, and the findings item carries `BeforeRead` checks, so a violation fails the next Step, the findings stay on disk to read, and nothing downstream runs. Each rule has an FUnit item test that breaks it.
- **[Cobertura XML → flat row Schema](./Flows/CoverageAnalysis/Steps/FlattenCoberturaStep.cs):** the entire pipeline downstream of `FlattenCobertura` is Schema-to-Schema transformations over flat rows. The XML traversal happens exactly once, in one Step; every other Step composes by joining and projecting typed records. This is the analytical-pipeline reason to use Flowthru over an ad-hoc script — the XML never re-enters the picture.
- **[Mixed C# + Python in one Reporting Flow](./Flows/Reporting/Steps/generate_coverage_heatmap.py):** the C# Steps build the data shape the visualizations need (`PivotCoverageRow`, `ProvenanceIcicleNode`); the Python Steps render the artifacts via Plotly. The seam is at the Catalog — C# writes a typed Item, Python reads it as a DataFrame via the same Arrow IPC bridge from [SpaceflightsPythonEFCore](../SpaceflightsPythonEFCore/).
- **[Provenance icicle visualization with RGB encoding](./Flows/Reporting/Steps/BuildProvenanceIcicleStep.cs):** per library, render a hierarchical icicle (project → directory → file → method) where each tile's R/G/B channels independently encode unit-test coverage, integration coverage, and combined coverage, and tiles that were not measured are grey. This is the analytical shape ReportGenerator and CodeCov don't give you — it's why the dogfood exists.
- **[Templated Markdown work-queue](./Data/_01_Raw/Templates/unit_coverage_report.md):** the Markdown template is a checked-in Catalog Item — a Raw input, not a generated artifact. [`BuildUnitCoverageReportStep`](./Flows/Reporting/Steps/BuildUnitCoverageReportStep.cs) fills in tokens (run header, scoreboard table, not-measured section, per-library drill-downs, cold spots, quick wins, exclusions appendix) from the library table, the icicle nodes and a threshold config Item; it formats numbers but never counts lines. Updating the report layout is a template edit, not a Step rewrite.
- **[Two forms of uncovered-method audit](./Flows/Reporting/ReportingFlow.cs):** `uncovered_method_hits.csv` lists methods (one row per overload) none of whose coverable lines any entry ran; `uncovered_method_names.csv` merges overloads by name and lists every name with at least one such overload. A compiler-generated body whose overload can't be identified keeps the compiler's ordinal (`#N`) as its signature and is listed in the report's appendix.
- **[Compiler-generated code folded, not dropped](./Flows/CoverageAnalysis/Steps/CompilerGeneratedOwner.cs):** an async method's body is reported under its state machine (`Outer/<M>d__4`.`MoveNext`), a lambda's under `<M>b__4_0`; [`FoldCompilerGenerated`](./Flows/CoverageAnalysis/Steps/FoldCompilerGeneratedStep.cs) attributes those lines to `M`, so they count toward the method that was written.
- **[Pre-pipeline staging](./scripts/stage-coverage.mjs):** selecting a run and deriving the project list and inventory from git happen before the Flowthru host starts; the script hands typed CSV/JSON/XML inputs to the Catalog, and the Catalog's checks take it from there.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
#### Coverage

```mermaid
flowchart TB

    %% External Data Inputs
    CoverageEntries[("CoverageEntries")]
    CoverageInputContract{{"CoverageInputContract"}}
    CoveragePackages[("CoveragePackages")]
    CoverageRun[("CoverageRun")]
    CoverageXmlFiles[("CoverageXmlFiles")]
    ProjectManifest[("ProjectManifest")]
    SrcInventory[("SrcInventory")]

    subgraph Coverage["Coverage"]
        VerifyRunScope["VerifyRunScope"]
        RunScopeFindings[("RunScopeFindings")]
        VerifyCoverageXml["VerifyCoverageXml"]
        CoverageContract[("CoverageContract")]
        FlattenCobertura["FlattenCobertura"]
        LineCoverage[("LineCoverage")]
        DroppedCoverage[("DroppedCoverage")]
        FoldCompilerGenerated["FoldCompilerGenerated"]
        MethodLineCoverage[("MethodLineCoverage")]
        BuildLineFacts["BuildLineFacts"]
        LineFacts[("LineFacts")]
        UnitReconciliation[("UnitReconciliation")]
        AggregateCoverage["AggregateCoverage"]
        PackageCoverage[("PackageCoverage")]
        BuildMethodCoverage["BuildMethodCoverage"]
        MethodCoverage[("MethodCoverage")]
        BuildMethodHitSummary["BuildMethodHitSummary"]
        MethodHitSummary[("MethodHitSummary")]
        BuildMethodNameSummary["BuildMethodNameSummary"]
        MethodNameSummary[("MethodNameSummary")]
    end

    subgraph Reporting_ds["Reporting"]
        BuildLibraryCoverage["BuildLibraryCoverage"]
        BuildProvenanceIcicleCoverage["BuildProvenanceIcicleCoverage"]
        BuildReportHeader["BuildReportHeader"]
        ClassifyCoverage["ClassifyCoverage"]
        FilterUncoveredMethodHits["FilterUncoveredMethodHits"]
        FilterUncoveredMethodNames["FilterUncoveredMethodNames"]
    end

    %% Edges
    CoverageRun --> VerifyRunScope
    CoverageEntries --> VerifyRunScope
    ProjectManifest --> VerifyRunScope
    CoverageInputContract --> VerifyRunScope
    VerifyRunScope --> RunScopeFindings
    CoverageXmlFiles --> VerifyCoverageXml
    CoverageEntries --> VerifyCoverageXml
    CoveragePackages --> VerifyCoverageXml
    SrcInventory --> VerifyCoverageXml
    RunScopeFindings --> VerifyCoverageXml
    VerifyCoverageXml --> CoverageContract
    CoverageXmlFiles --> FlattenCobertura
    CoverageEntries --> FlattenCobertura
    CoveragePackages --> FlattenCobertura
    SrcInventory --> FlattenCobertura
    CoverageContract --> FlattenCobertura
    FlattenCobertura --> LineCoverage
    FlattenCobertura --> DroppedCoverage
    LineCoverage --> FoldCompilerGenerated
    FoldCompilerGenerated --> MethodLineCoverage
    MethodLineCoverage --> BuildLineFacts
    CoverageEntries --> BuildLineFacts
    ProjectManifest --> BuildLineFacts
    SrcInventory --> BuildLineFacts
    BuildLineFacts --> LineFacts
    BuildLineFacts --> UnitReconciliation
    LineFacts --> AggregateCoverage
    AggregateCoverage --> PackageCoverage
    LineFacts --> BuildMethodCoverage
    BuildMethodCoverage --> MethodCoverage
    MethodCoverage --> BuildMethodHitSummary
    ProjectManifest --> BuildMethodHitSummary
    BuildMethodHitSummary --> MethodHitSummary
    MethodCoverage --> BuildMethodNameSummary
    ProjectManifest --> BuildMethodNameSummary
    BuildMethodNameSummary --> MethodNameSummary
    LineFacts --> BuildLibraryCoverage
    UnitReconciliation --> BuildLibraryCoverage
    LineFacts --> BuildProvenanceIcicleCoverage
    CoverageContract --> BuildReportHeader
    DroppedCoverage --> BuildReportHeader
    PackageCoverage --> ClassifyCoverage
    MethodHitSummary --> FilterUncoveredMethodHits
    MethodNameSummary --> FilterUncoveredMethodNames

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Reporting_ds collapsed
```

#### Reporting

```mermaid
flowchart TB

    %% External Data Inputs
    CoverageEntries[("CoverageEntries")]
    CoverageRun[("CoverageRun")]
    ProjectManifest[("ProjectManifest")]
    SrcInventory[("SrcInventory")]
    UnitCoverageReportOptions{{"UnitCoverageReportOptions"}}
    UnitCoverageReportTemplate[("UnitCoverageReportTemplate")]

    subgraph Coverage_us["Coverage"]
        CoverageContract[("CoverageContract")]
        DroppedCoverage[("DroppedCoverage")]
        LineFacts[("LineFacts")]
        MethodHitSummary[("MethodHitSummary")]
        MethodNameSummary[("MethodNameSummary")]
        PackageCoverage[("PackageCoverage")]
        UnitReconciliation[("UnitReconciliation")]
    end

    subgraph Reporting["Reporting"]
        BuildReportHeader["BuildReportHeader"]
        ReportHeader[("ReportHeader")]
        BuildReportBanner["BuildReportBanner"]
        ReportBanner[("ReportBanner")]
        BuildLibraryCoverage["BuildLibraryCoverage"]
        LibraryCoverage[("LibraryCoverage")]
        ClassifyCoverage["ClassifyCoverage"]
        PivotCoverage[("PivotCoverage")]
        BuildProvenanceIcicleCoverage["BuildProvenanceIcicleCoverage"]
        ProvenanceIcicleCoverage[("ProvenanceIcicleCoverage")]
        FilterUncoveredMethodHits["FilterUncoveredMethodHits"]
        UncoveredMethodHits[("UncoveredMethodHits")]
        FilterUncoveredMethodNames["FilterUncoveredMethodNames"]
        UncoveredMethodNames[("UncoveredMethodNames")]
        GenerateCoverageHeatmap["GenerateCoverageHeatmap<br>──<br>IPythonExecutor"]
        CoverageHeatmap[("CoverageHeatmap")]
        GenerateProvenanceCoverageIcicle["GenerateProvenanceCoverageIcicle<br>──<br>IPythonExecutor"]
        ProvenanceCoverageIcicles[("ProvenanceCoverageIcicles")]
        BuildUnitCoverageReport["BuildUnitCoverageReport"]
        UnitCoverageReport[("UnitCoverageReport")]
    end

    %% Service legend
    subgraph service_legend["services"]
        svc_Flowthru_Step_Python_IPythonExecutor["IPythonExecutor<br>• cache: neutral<br>• cap: 1"]
    end
    style service_legend fill:#EEF4FF,stroke:#3B6FB0
    classDef serviceNode fill:#EEF4FF,stroke:#3B6FB0
    class svc_Flowthru_Step_Python_IPythonExecutor serviceNode

    %% Edges
    CoverageRun --> BuildReportHeader
    CoverageEntries --> BuildReportHeader
    CoverageContract --> BuildReportHeader
    DroppedCoverage --> BuildReportHeader
    BuildReportHeader --> ReportHeader
    ReportHeader --> BuildReportBanner
    BuildReportBanner --> ReportBanner
    LineFacts --> BuildLibraryCoverage
    UnitReconciliation --> BuildLibraryCoverage
    ProjectManifest --> BuildLibraryCoverage
    CoverageRun --> BuildLibraryCoverage
    SrcInventory --> BuildLibraryCoverage
    BuildLibraryCoverage --> LibraryCoverage
    PackageCoverage --> ClassifyCoverage
    CoverageEntries --> ClassifyCoverage
    LibraryCoverage --> ClassifyCoverage
    ClassifyCoverage --> PivotCoverage
    LineFacts --> BuildProvenanceIcicleCoverage
    LibraryCoverage --> BuildProvenanceIcicleCoverage
    SrcInventory --> BuildProvenanceIcicleCoverage
    BuildProvenanceIcicleCoverage --> ProvenanceIcicleCoverage
    MethodHitSummary --> FilterUncoveredMethodHits
    FilterUncoveredMethodHits --> UncoveredMethodHits
    MethodNameSummary --> FilterUncoveredMethodNames
    FilterUncoveredMethodNames --> UncoveredMethodNames
    PivotCoverage --> GenerateCoverageHeatmap
    ReportBanner --> GenerateCoverageHeatmap
    GenerateCoverageHeatmap --> CoverageHeatmap
    ProvenanceIcicleCoverage --> GenerateProvenanceCoverageIcicle
    ReportBanner --> GenerateProvenanceCoverageIcicle
    GenerateProvenanceCoverageIcicle --> ProvenanceCoverageIcicles
    LibraryCoverage --> BuildUnitCoverageReport
    ProvenanceIcicleCoverage --> BuildUnitCoverageReport
    ReportHeader --> BuildUnitCoverageReport
    UnitCoverageReportTemplate --> BuildUnitCoverageReport
    UnitCoverageReportOptions --> BuildUnitCoverageReport
    BuildUnitCoverageReport --> UnitCoverageReport

    classDef collapsed stroke-dasharray:5 5,fill:transparent
    class Coverage_us collapsed
```
<!-- flowthru:mermaid:end -->

### Files

<!-- flowthru:filetree:start -->
```
FlowthruCoverage/
├── Program.cs  # entry point
├── Data/
│   ├── _01_Raw/
│   │   ├── Fixtures/
│   │   │   └── staged-run/
│   │   │       ├── entries.csv
│   │   │       ├── packages.csv
│   │   │       ├── projects.csv
│   │   │       ├── src_inventory.csv
│   │   │       ├── staged.json
│   │   │       └── coverage/
│   │   │           ├── Flowthru.Core.Architecture.Tests.xml
│   │   │           ├── Flowthru.Extensions.Csv.Tests.xml
│   │   │           ├── Flowthru.Extensions.Excel.Tests.xml
│   │   │           └── Flowthru.Extensions.Parquet.Tests.xml
│   │   ├── Schemas/
│   │   │   ├── CoberturaReport.cs
│   │   │   ├── CoverageEntryRow.cs
│   │   │   ├── CoveragePackageRow.cs
│   │   │   ├── CoverageRunRecord.cs
│   │   │   ├── ProjectManifestEntry.cs
│   │   │   └── SrcInventoryEntry.cs
│   │   ├── Staged/
│   │   │   ├── entries.csv
│   │   │   ├── packages.csv
│   │   │   ├── projects.csv
│   │   │   ├── src_inventory.csv
│   │   │   ├── staged.json
│   │   │   └── coverage/
│   │   │       ├── Flowthru.Cli.Tests.xml
│   │   │       ├── Flowthru.Core.Architecture.Tests.xml
│   │   │       ├── Flowthru.Core.CodeFixes.Tests.xml
│   │   │       ├── Flowthru.Core.SourceGenerators.Tests.xml
│   │   │       ├── Flowthru.Core.Tests.xml
│   │   │       ├── Flowthru.Extensions.AWS.S3.Tests.xml
│   │   │       ├── Flowthru.Extensions.Csv.Tests.xml
│   │   │       ├── Flowthru.Extensions.DuckDB.Tests.xml
│   │   │       ├── Flowthru.Extensions.EFCore.Npgsql.Tests.xml
│   │   │       ├── Flowthru.Extensions.EFCore.Tests.xml
│   │   │       ├── Flowthru.Extensions.Excel.Tests.xml
│   │   │       ├── Flowthru.Extensions.GQL.Tests.xml
│   │   │       ├── Flowthru.Extensions.Http.Tests.xml
│   │   │       ├── Flowthru.Extensions.Metadata.Diagnostics.Tests.xml
│   │   │       ├── Flowthru.Extensions.Metadata.Json.Tests.xml
│   │   │       ├── Flowthru.Extensions.Metadata.Mermaid.Tests.xml
│   │   │       ├── Flowthru.Extensions.Parquet.Tests.xml
│   │   │       ├── Flowthru.Extensions.Python.SourceGenerators.Tests.xml
│   │   │       ├── Flowthru.Extensions.Python.Tests.xml
│   │   │       ├── Flowthru.Extensions.Xml.Tests.xml
│   │   │       ├── Flowthru.FUnit.CodeFixes.Tests.xml
│   │   │       ├── Flowthru.FUnit.SourceGenerators.Tests.xml
│   │   │       ├── Flowthru.FUnit.Tests.xml
│   │   │       ├── Flowthru.Misc.DataFrames.SourceGenerators.Tests.xml
│   │   │       ├── Flowthru.Misc.DataFrames.Tests.xml
│   │   │       ├── Flowthru.Tests.xml
│   │   │       ├── FlowthruCoverage.xml
│   │   │       ├── Iris.xml
│   │   │       ├── IrisFUnit.xml
│   │   │       ├── IrisPython.xml
│   │   │       ├── Minimal.xml
│   │   │       ├── MnistDistributed.xml
│   │   │       ├── RetailDataSplitFlow.xml
│   │   │       ├── SimpleEffectsExample.xml
│   │   │       ├── Spaceflights.xml
│   │   │       ├── SpaceflightsDistributed.xml
│   │   │       ├── SpaceflightsDuckDB.xml
│   │   │       ├── SpaceflightsEFCore.xml
│   │   │       ├── SpaceflightsEnhanced.xml
│   │   │       ├── SpaceflightsFUnit.xml
│   │   │       ├── SpaceflightsGQL.xml
│   │   │       ├── SpaceflightsHybridCatalog.xml
│   │   │       ├── SpaceflightsNewTypes.xml
│   │   │       ├── SpaceflightsPython.xml
│   │   │       ├── SpaceflightsPythonEFCore.xml
│   │   │       ├── SpaceflightsStagingSchema.xml
│   │   │       ├── StreamingBulkLoad.xml
│   │   │       └── WideTransformBenchmark.xml
│   │   └── Templates/
│   │       └── unit_coverage_report.md
│   ├── ...
│   └── _04_Reporting/
│       ├── Datasets/
│       │   ├── coverage_heatmap.csv
│       │   ├── coverage_heatmap.png
│       │   ├── icicle_coverage_provenance.csv
│       │   ├── library_coverage.csv
│       │   ├── report_banner.json
│       │   ├── report_header.json
│       │   ├── uncovered_method_hits.csv
│       │   ├── uncovered_method_names.csv
│       │   ├── unit_coverage_report.md
│       │   └── icicles_provenance/
│       │       ├── Flowthru.Cli.svg
│       │       ├── Flowthru.Core.CodeFixes.svg
│       │       ├── Flowthru.Core.SourceGenerators.svg
│       │       ├── Flowthru.Core.svg
│       │       ├── Flowthru.Extensions.AWS.S3.svg
│       │       ├── Flowthru.Extensions.Csv.svg
│       │       ├── Flowthru.Extensions.DuckDB.svg
│       │       ├── Flowthru.Extensions.EFCore.Npgsql.svg
│       │       ├── Flowthru.Extensions.EFCore.svg
│       │       ├── Flowthru.Extensions.Excel.svg
│       │       ├── Flowthru.Extensions.GQL.svg
│       │       ├── Flowthru.Extensions.Http.svg
│       │       ├── Flowthru.Extensions.Metadata.Diagnostics.svg
│       │       ├── Flowthru.Extensions.Metadata.Json.svg
│       │       ├── Flowthru.Extensions.Metadata.Mermaid.svg
│       │       ├── Flowthru.Extensions.Parquet.svg
│       │       ├── Flowthru.Extensions.Python.SourceGenerators.svg
│       │       ├── Flowthru.Extensions.Python.svg
│       │       ├── Flowthru.Extensions.Xml.svg
│       │       ├── Flowthru.FUnit.CodeFixes.svg
│       │       ├── Flowthru.FUnit.SourceGenerators.svg
│       │       ├── Flowthru.FUnit.svg
│       │       ├── Flowthru.Misc.DataFrames.SourceGenerators.svg
│       │       └── Flowthru.Misc.DataFrames.svg
│       └── Schemas/
│           ├── LibraryCoverageRow.cs
│           ├── PivotCoverageRow.cs
│           ├── ProvenanceIcicleNode.cs
│           └── ReportHeader.cs
├── Flows/
│   ├── CoverageAnalysis/
│   │   ├── CoverageFlow.cs
│   │   └── Steps/
│   │       ├── AggregateCoverageStep.cs
│   │       ├── BuildLineFactsStep.cs
│   │       ├── BuildMethodCoverageStep.cs
│   │       ├── BuildMethodHitSummaryStep.cs
│   │       ├── BuildMethodNameSummaryStep.cs
│   │       ├── CoberturaPaths.cs
│   │       ├── CompilerGeneratedOwner.cs
│   │       ├── ContractPoints.cs
│   │       ├── CoverageDefinition.cs
│   │       ├── FlattenCoberturaStep.cs
│   │       ├── FoldCompilerGeneratedStep.cs
│   │       ├── VerifyCoverageXmlStep.cs
│   │       └── VerifyRunScopeStep.cs
│   └── Reporting/
│       ├── __init__.py
│       ├── __pycache__/
│       │   └── __init__.cpython-313.pyc
│       └── Steps/
│           ├── __init__.py
│           ├── BuildLibraryCoverageStep.cs
│           ├── BuildProvenanceIcicleStep.cs
│           ├── BuildReportBannerStep.cs
│           ├── BuildReportHeaderStep.cs
│           ├── BuildUnitCoverageReportStep.cs
│           ├── ClassifyCoverageStep.cs
│           ├── generate_coverage_heatmap.py
│           ├── generate_coverage_icicle.py
│           └── __pycache__/
│               ├── __init__.cpython-313.pyc
│               ├── generate_coverage_heatmap.cpython-313.pyc
│               └── generate_coverage_icicle.cpython-313.pyc
└── scripts/
    ├── make-fixture.mjs
    ├── stage-coverage.mjs
    ├── stage-lib.mjs
    └── stage-lib.test.mjs
```
<!-- flowthru:filetree:end -->
