# FlowthruCoverage Advanced

> [!NOTE]
> How does Flowthru analyze its own test coverage with full control over the output shape?

Flowthru is the analytical workload analyzing itself here. This pipeline reads the Cobertura XML produced by `dotnet test` across the Flowthru monorepo and renders a custom artifact set — a per-library coverage table, per-library provenance icicles with RGB unit/integration encoding, a coverage heatmap, two forms of uncovered-method audit, and a templated Markdown work-queue — that off-the-shelf tools like ReportGenerator and CodeCov don't surface. It exists because the team wanted analytical shapes those tools wouldn't give them.

This project:

- Reads the declared runs of the repo's [coverage runner](https://github.com/chaoticgoodcomputing/flowthru/blob/main/scripts/coverage-runner/run.mjs), staged by [`stage-coverage.mjs`](./src/FlowthruCoverage/scripts/stage-coverage.mjs): by default the overlay of every run (each test project and example from the newest run in which it passed), or exactly one run; their Cobertura reports and manifests, and the solution's projects and `src/` inventory from a snapshot of the working tree.
- Checks the staged run against a coverage input contract (checks on the raw catalog items, before any step), then runs a `Coverage` Flow (C# Steps) that flattens Cobertura XML to row form keyed by repo-relative path, folds compiler-generated code into the methods it was written in, and builds the canonical line-level fact table (`line_facts.csv`) that every figure downstream counts, plus method-level summaries.
- Runs a `Reporting` Flow (mixed C# + Python) that builds the run header and the per-library coverage table, lays out the heatmap by each test project's declared target, renders a Plotly heatmap (Python) and per-library provenance icicle SVGs (Python), produces two forms of uncovered-method audit, and templates a Markdown work-queue from a checked-in `.md` template.
- Runs on demand via `nx run FlowthruCoverage:run`, not gated into CI — the artifacts surface the *state* of coverage for the team to act on, not pass/fail.

**This is not a template** — `dotnet new` does not scaffold it, and the analysis is hard-wired to the Flowthru monorepo's directory structure, project-naming conventions, and Cobertura XML schema. Assumes you've worked through [Spaceflights](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/Spaceflights/) and [SpaceflightsPython](https://github.com/chaoticgoodcomputing/flowthru/tree/main/examples/starter/SpaceflightsPython/).

## Getting Started

Requires Python 3.13+ and the [`uv`](https://docs.astral.sh/uv/) CLI.

```bash
dotnet run --project src/FlowthruCoverage
```

This analyses the coverage staged in `data/01_Raw/Staged/`. Until something is staged, it analyses a small committed sample run instead, says so, and writes its reports to `data/.flowthru/sample-run/`. The sample's numbers mean nothing.

To analyse real coverage you need the Flowthru repo. Run these commands from the **repo root**:

```bash
uv sync --project examples/advanced/FlowthruCoverage/src/FlowthruCoverage                   # bootstrap the Python venv
node scripts/coverage-runner/run.mjs --projects default --examples all  # one coverage run: every library test project and every example
nx run FlowthruCoverage:run                                            # stage that run, then run the analysis
```

`nx run FlowthruCoverage:run:with-tests` does the last two in one go. A full run takes a while (every test project and every example, each under Microsoft Code Coverage); the analysis then takes about a minute.

No coverage is committed. The reports always say which run supplied each number, how old it is, and what was left out (see [Input selection](#input-selection) below). Between full runs, the on-stop hook's partial runs stack on the last one, so the report works as an information radiator while you develop.

### Input selection

[`stage-coverage.mjs`](./src/FlowthruCoverage/scripts/stage-coverage.mjs) stages into `data/01_Raw/Staged/` (gitignored), replacing whatever was staged before:

```bash
node examples/advanced/FlowthruCoverage/src/FlowthruCoverage/scripts/stage-coverage.mjs                    # the overlay of every run under dist/coverage/runs
node examples/advanced/FlowthruCoverage/src/FlowthruCoverage/scripts/stage-coverage.mjs --run <run-id|dir>  # exactly one full run
node examples/advanced/FlowthruCoverage/src/FlowthruCoverage/scripts/stage-coverage.mjs --run-root <dir>    # the overlay of the runs elsewhere
```

**The overlay (default).** Runs stack. A full run measures every library test project and example; the on-stop hook leaves a partial run of just the affected test projects (with `TestCategory!=RequiresDocker`, measured from the uncommitted working tree) at every stop. For each entry (a library test project or an example), staging takes, of the finished runs in which it passed (newest first, by the run's start), the newest that is **wholly fresh** for it (nothing it measured has changed since), else the newest that is only **partly stale** (see below), else the newest. So an edit you have since reverted does not penalise the older run that matches the working tree again. Runs of an older manifest schema and runs that never finished are left out and listed in `staged.json`. The runner prunes runs with [`overlay.mjs`](https://github.com/chaoticgoodcomputing/flowthru/blob/main/scripts/coverage-runner/overlay.mjs)'s `runsToKeep`, which keeps every run of the last 7 days and, beyond that, only each entry's newest passing run: an older run that staging would fall back on can eventually be pruned, and the entry then comes from its newest run, partly stale.

**The staged tree.** Staging snapshots the working tree (tracked files and untracked files git does not ignore) as a git tree, and reads the solution's projects and the `src/` inventory from it. Every run records the tree it measured, and staleness is judged per (entry, file) against it:

- A file the entry's report covers that differs between its run's tree and the staged tree is **dropped from that entry's facts**, and from no other entry's. The entry still counts for every other file it measured: those are byte-identical in the staged tree, so its facts for them still hold, and line-level facts from different runs never disagree. The entry is *partly stale*. A file one entry dropped is still counted from every entry whose own tree matches the staged tree for it. (A change in one file can change which lines of another file a test reaches; counting those facts is the approximation the overlay makes, and the report says how many files were dropped.)
- An entry is **wholly stale** when the change invalidates everything it measured:

  | Changed | Stales |
  | --- | --- |
  | a file of its tests: its test project (for an example, its own project and `Flowthru.Tests.Examples`, which runs it), and every project outside `src/` they reference, transitively (the shared `tests/helpers/` kits and helpers) | that entry |
  | `coverage.runsettings` | every entry |
  | a repo-wide build file: `Directory.Build.props`, `Directory.Build.targets`, `Directory.Packages.props`, `global.json`, `NuGet.config`, anything under the root `build/`, and the `.props`/`.targets` under `src/` (which `Directory.Build.targets` imports everywhere) | every entry |
  | one of those names in a directory above one of its projects (e.g. `tests/NuGet.Config`; an example's own `Directory.Packages.props` stales only that example) | the entries below it |
  | a build input of a project whose code it measured: its `.csproj`, `.props`, `.targets`, `packages.lock.json`, or anything under its `build/` directory (MSBuild logic and the content it ships, such as the Python worker) | the entries that measured it |
  | anything else of such a project that is not `.cs` source (a README, a skill, the analyzers' release notes) | nothing: it builds nothing, and no library declares an embedded resource |

  It is also wholly stale when the tree it measured is gone, or its run measured with another build than the staged one (configuration, coverage tool or version, instrumentation, or settings hash; the staged build is that of the newest run supplying an entry not wholly stale by its source), with a reason such as *measured with different coverage settings (coverage tool … 18.12.1, the staged build's … 18.13.0)*. A change to the target's own `.cs` files is not among these: those files are dropped one by one like any other covered file.

A wholly stale entry is staged as a row with its reason but without its report. Each staged report stays byte-identical to its run's: dropped facts are left out when the Coverage flow flattens the reports, never by rewriting a report.

What the reports do with each entry:

| Entry | Shown as | In totals and `line_facts.csv` |
| --- | --- | --- |
| counted (passed, fresh) | its run id and age | yes |
| partly stale | counted, with how many changed files it does not count; the header's *PARTLY STALE* warning names them | yes, less its changed files |
| stale | greyed (a grey heatmap column, italics in the report's entry table), with the files that changed or the settings that differ | no |
| never passed in any run | *no data* (a grey column), with the latest failure if there was one; not an error | no |
| latest attempt failed after its last pass | its last passing result, flagged *latest attempt failed* | as counted or stale |
| filtered | marked, e.g. *RequiresDocker tests excluded* | yes |

**One run (`--run`).** Stages exactly that run, and refuses, listing every reason, anything but a full run that finished, passed, was not filtered and measured every library test project and every example. A run of an older manifest schema is refused with the command to re-run. The flows hold the same line on what was staged (see below), so a single staged run is always a complete measurement. A report that changed after its run, or whose totals differ from the manifest's, is refused in either mode.

It stages:

| File | What |
| --- | --- |
| `staged.json` | mode (overlay or single run), staged tree and commit, the reference run (the newest supplying a fresh entry: its coverage tool, settings and gated tiers are the ones disclosed), accepted empty reports, ignored runs, declared skips that name no project |
| `runs.json` | every run that supplies an entry: scope (`full` or `partial`), tree, status, filter, whether it measured every library test project and example, how many entries it supplies |
| `entries.csv` | one row per test project or example, fresh or stale: its run, the run's start and scope, its tree beside the staged one, the covered files it drops as changed and why it is wholly stale, its build id beside the staged one, filter, a newer failed attempt, project type, declared target, whether the profiler attached, totals, tests that did not run and why |
| `entry_files.csv` | one row per (staged report, file it covers): the file's blob in the entry's tree and in the staged tree, whether the entry's facts for it are dropped, and a digest of its instrumented lines beside that of the newest entry counting the file |
| `packages.csv` | one row per (staged report, measured assembly): lines, lines covered, whether it is the entry's target |
| `coverage/<Entry>.xml` | the Cobertura report of each entry not wholly stale, byte-identical to its run's, verified against the manifest's sha256 and totals (none for an accepted empty report or a wholly stale entry) |
| `projects.csv` | the solution's projects (from `Flowthru.slnx` and the csproj files of the staged tree), whether each had to be measured, whether it was, its declared skip, in the overlay why it has no data, and for a library how many libraries depend on it, transitively (the heatmap's order) |
| `src_inventory.csv` | every `.cs` under `src/` in the staged tree, with its owning project, exact line count, any `Sources/Exclude` pattern that matches it and the highest line any counted fact has in it; plus a row for any reported path that is no source file |

To analyse a staged directory kept elsewhere, point the flows at it: `FLOWTHRU_COVERAGE_Flowthru__Roots__Staged=<dir> dotnet run --project src/FlowthruCoverage`.

### How CI stays strict

No check depends on where the flows run. Strictness comes from what is staged: a single staged run must be a full run (a check on `CoverageRun`), a run staged alone must have passed, and any run the runner calls full must have finished, been unfiltered and measured every library test project and example (checks on each row of `CoverageRuns`; each row says whether it was staged alone). In the overlay the first rule holds trivially, and what is missing is recorded per project as *no data*; with one run, a project neither measured nor declared skipped fails `[complete-set]`. So a CI job that wants a strict report stages its run with `--run`. Today CI does not stage at all: the release workflow's `Collect coverage` step takes an affected run for the Codecov upload (`tests:coverage:upload`, which has its own refusals), and the examples harness runs this example on the committed fixture below.

### The coverage input contract

The flows refuse inputs that would make the numbers lie. Every rule is a check on one raw catalog item ([`Catalog.Raw.cs`](./src/FlowthruCoverage/Data/_01_Raw/Catalog.Raw.cs)), so it runs at pre-flight and again before the first step reads the item: staged data that breaks the contract stops before any analysis, and the run log names the rule (the bracketed point that opens each check's message) and the offending rows. Where a rule relates two inputs, staging writes the facts it needs into the item the rule is about: each entry row carries its run's tree and its build id beside the staged ones, each (entry, file) its blob in both trees and its instrumented lines beside the reference ones, each run its scope, each project whether it had to be measured, whether it was, its declared skip and (in the overlay) why it has no data, and each source file the highest line any staged report instruments in it. A *counted* entry is one that passed and is not wholly stale; a counted fact is one of a counted entry for a file it did not drop.

| Point | Checked on | What it refuses |
| --- | --- | --- |
| `single-sha` | `CoverageRun`, `CoverageRuns`, `CoverageEntries`, `CoverageEntryFiles` | a staged tree, run tree or entry tree that is not named; a counted (entry, file) fact whose file's blob in the entry's tree is not the staged one; a dropped file that did not change; a stale entry without a reason, with a staged report or with dropped files |
| `same-build` | `CoverageRun`, `CoverageEntries`, `CoverageEntryFiles` | a counted entry measured with another configuration, coverage tool version, instrumentation or settings than the reference run (staging makes such an entry stale, so this guards staging), or a file instrumented differently by two entries that count it |
| `complete-set` | `CoverageRun`, `CoverageRuns`, `ProjectManifest`, `CoverageEntries` | a single staged run that is not full; a full run that skipped library test projects or examples; a solution test project or example neither measured, declared skipped, nor recorded as no data by the overlay; an entry that is no test project or example of the solution |
| `run-status` | `CoverageRuns`, `CoverageEntries` | a run staged alone that failed; a full run that didn't finish or was filtered; an entry that didn't pass; a filtered entry of a full run |
| `paths` | `CoverageXmlFiles`, `SrcInventory` | URL or absolute filenames, a report with more than one source directory, a reported file that is not under `src/` in the staged tree, is owned by no library, or has a line past its end |
| `exclusions` | `CoverageRun`, `CoverageRuns` | settings or a coverage tool the reference run doesn't disclose; static instrumentation in any run |
| `xml-reconciles` | `CoverageXmlFiles` (and staging) | totals that don't count the report's own unique lines; staging also refuses a report whose sha256 or totals differ from the manifest's |
| `collection` | `CoverageEntries`, `CoveragePackages`, `CoverageXmlFiles` | a profiler that never attached, a report with nothing instrumented (except the one accepted case below), a target with code its own tests never hit, an example that hit nothing |
| `stale-skip` (warning) | `CoverageRun`, `ProjectManifest` | a declared skip that names no project, or a project that was measured |

In the overlay, any run may fail, and a partial run may be filtered: its passing entries still count, and the report marks them. Stale and partly stale entries, entries with no data, filtered entries and entries whose latest attempt failed are not contract failures; the items observe them, and the report header warns about each.

The one empty report the contract accepts is a test project whose target has no code (the `Flowthru` umbrella package's tests): the profiler reports only assemblies a test loads, so its tests can honestly load none. The runner accepts it and says so (warning `empty-report-accepted`, `summary.empty_reports_accepted`), staging stages the entry without a report, and the report header lists it.

Declared skips live in `appsettings.json` under `Flowthru:Flows:Coverage:InputContract:DeclaredSkips`, each with its reason; staging reads them into `projects.csv`. Data staged against an uncommitted tree is accepted with a warning: the staged tree says exactly what was measured, but no commit holds that code. Each check has an FUnit item test that breaks it, on a fixture under `src/FlowthruCoverage/Data/_01_Raw/Fixtures/contract/` (regenerate them with [`make-contract-fixtures.mjs`](./src/FlowthruCoverage/scripts/make-contract-fixtures.mjs)); the overlay's cases (two stacked runs, a stale entry, a project with no data, a newer failure, a filtered entry, an incomplete full run) have fixtures of their own.

Two kinds of coverage are read but not kept, and each drop is a row of `02_Intermediate/dropped_coverage.csv`: assemblies an entry loaded but never ran (no covered line, not its target), and entries whose target has no code. A file compiled into several assemblies counts once, under the project that owns it.

The examples harness runs this example against a small committed fixture (`data/01_Raw/SampleRun/`, cut from a staged overlay by [`make-fixture.mjs`](./src/FlowthruCoverage/scripts/make-fixture.mjs); it keeps a partly stale entry (one changed file dropped), an entry stale because its tests changed, one stale because it measured with another tool version, a filtered entry, one whose latest attempt failed and a test project with no data) with its outputs under `data/.flowthru/sample-run/`. A run with nothing staged does the same, and `FLOWTHRU_COVERAGE_INPUT=fixture` selects it when something is.

### What the numbers mean

Every percentage in every output is counted from one table, `03_Primary/line_facts.csv`, through one definition (`CoverageDefinition`):

- A **coverable line** is a line of a library's source that the coverage tool instrumented in at least one counted entry (passed, not stale). A file compiled into several assemblies counts once, under the library that owns it; the compiling library's own tests' runs of it count as peer coverage of the owner.
- A line is **covered or not**. Microsoft Code Coverage records whether an entry ran a line, never how often, so no output carries execution counts: line rows say `Covered`, line facts count the entries that ran a line, and method summaries count covering entries.
- **Unit**: the library's unit entry — the test project the run manifest says targets it — ran the line in the library's own assembly. **Integration**: an example ran it. **Peer**: any other test project ran it. **Combined**: any of the three.
- A percent is covered ÷ coverable lines, rounded to one decimal. Branch percents count the tool's branches (its per-line `condition-coverage`) on those lines; unit branches are exact, combined branches take the best single entry per line (a lower bound).
- **Branch rules changed with the coverage tool.** Microsoft Code Coverage counts branches inside async lambdas, which coverlet lost, and the compiler-generated branches of async and iterator state machines, which coverlet filtered out; it does not count switch-expression dispatch or `await foreach` branches. Across all libraries the totals land close (75.5% against coverlet's 75.8% on the comparison run), but single libraries move both ways, so branch percentages from before the switch are not comparable. The report's appendix says the same.
- Each library, file and kind of coverage is **measured** (with a percent), **excluded** by the settings (by source pattern or by attribute; listed in the report's appendix), or **not measured** (no entry could have observed it). Not measured shows as `—` or grey, never as 0%.

The `library_coverage.csv` catalog item checks that each library's unit figures equal the run manifest's count of the unit entry's target, less the linked-in lines, and that nothing unmeasured carries a percent.

The headline outputs in [`data/04_Reporting/`](./data/04_Reporting/):

- [`unit_coverage_report.md`](./data/04_Reporting/unit_coverage_report.md) — the prescriptive work-queue. It opens with the run header (staged id and mode, commit, staged tree and dirty flag, collection time, the runs and, per entry, its run, age and state, coverage tool and version, settings hash, gated test tiers and the tests that did not run, the contract verdict, declared skips, accepted empty reports and ignored runs) and its warnings; then a scoreboard of line and branch coverage by unit, integration, peer and combined provenance; what was not measured; drill-downs for libraries below the unit threshold; cold spots and quick wins ranked by the fraction of each method's lines covered; and an appendix of the settings rules and what each removed, dropped assemblies, compiler-generated lines, linked sources, and the line and branch rules.
- [`library_coverage.csv`](./data/04_Reporting/library_coverage.csv) — one row per library: states, line and branch counts and percents by provenance, file states, and the manifest counts it reconciles with (unless its unit entry dropped files of it as changed since its run).
- [`report_header.json`](./data/04_Reporting/report_header.json) — the run header; the CSVs carry its run id per row.
- [`coverage_heatmap.png`](./data/04_Reporting/coverage_heatmap.png) — share of each library's coverable lines each test project or example ran; grey marks libraries no report instrumented, entries that measured nothing, stale entries and entries with no data, each with its reason. Libraries (Y axis, read top to bottom) are grouped Core → Extensions → Misc and, within each group, ordered by how many libraries depend on them through ProjectReference, transitively, most first, then by name (the umbrella `Flowthru` package, which references Core and most extensions but has no code of its own, counts as a dependent like any other library); each library's own test project sits in the same order along the X axis, so they meet on the diagonal, followed by the other test projects and the examples.
- [`icicles_provenance/`](./data/04_Reporting/icicles_provenance/) — per-library SVG icicle trees with RGB-encoded provenance; files no report measured are grey.
- [`uncovered_method_hits.csv`](./data/04_Reporting/uncovered_method_hits.csv) and [`uncovered_method_names.csv`](./data/04_Reporting/uncovered_method_names.csv) — two forms of the uncovered-method audit.

## Concepts

> **Reminder:** the patterns below illustrate how a real analytical workload composes in Flowthru, **not** a template to clone. The XML schemas, project-naming conventions, RGB encoding scheme, and report layout are tuned to the Flowthru monorepo specifically.

- **[A contract that is only catalog checks](./src/FlowthruCoverage/Data/_01_Raw/Catalog.Raw.cs):** every rule of the coverage input contract is a check on one raw item, run at pre-flight and before the item is read, so a bad staged run never reaches a Step. Rules that relate two inputs became checks on one because staging denormalizes the facts they compare into the item they judge (each entry carries its tree and build id beside the staged ones). Each rule has an FUnit item test that breaks it with a JSON fixture.
- **[Cobertura XML → flat row Schema](./src/FlowthruCoverage/Flows/CoverageAnalysis/Steps/FlattenCoberturaStep.cs):** the entire pipeline downstream of `FlattenCobertura` is Schema-to-Schema transformations over flat rows. The XML traversal happens exactly once, in one Step; every other Step composes by joining and projecting typed records. This is the analytical-pipeline reason to use Flowthru over an ad-hoc script — the XML never re-enters the picture.
- **[Mixed C# + Python in one Reporting Flow](./src/FlowthruCoverage/Flows/Reporting/Steps/generate_coverage_heatmap.py):** the C# Steps build the data shape the visualizations need (`PivotCoverageRow`, `ProvenanceIcicleNode`); the Python Steps render the artifacts via Plotly. The seam is at the Catalog — C# writes a typed Item, Python reads it as a DataFrame via the same Arrow IPC bridge from [SpaceflightsPythonEFCore](../SpaceflightsPythonEFCore/).
- **[Provenance icicle visualization with RGB encoding](./src/FlowthruCoverage/Flows/Reporting/Steps/BuildProvenanceIcicleStep.cs):** per library, render a hierarchical icicle (project → directory → file → method) where each tile's R/G/B channels independently encode unit-test coverage, integration coverage, and combined coverage, and tiles that were not measured are grey. This is the analytical shape ReportGenerator and CodeCov don't give you — it's why the dogfood exists.
- **[Templated Markdown work-queue](./data/01_Raw/unit_coverage_report.md):** the Markdown template is a checked-in Catalog Item — a Raw input, not a generated artifact. [`BuildUnitCoverageReportStep`](./src/FlowthruCoverage/Flows/Reporting/Steps/BuildUnitCoverageReportStep.cs) fills in tokens (run header, scoreboard table, not-measured section, per-library drill-downs, cold spots, quick wins, exclusions appendix) from the library table, the icicle nodes and a threshold config Item; it formats numbers but never counts lines. Updating the report layout is a template edit, not a Step rewrite.
- **[Two forms of uncovered-method audit](./src/FlowthruCoverage/Flows/Reporting/ReportingFlow.cs):** `uncovered_method_hits.csv` lists methods (one row per overload) none of whose coverable lines any entry ran; `uncovered_method_names.csv` merges overloads by name and lists every name with at least one such overload. A compiler-generated body whose overload can't be identified keeps the compiler's ordinal (`#N`) as its signature and is listed in the report's appendix.
- **[Compiler-generated code folded, not dropped](./src/FlowthruCoverage/Flows/CoverageAnalysis/Steps/CompilerGeneratedOwner.cs):** an async method's body is reported under its state machine (`Outer/<M>d__4`.`MoveNext`), a lambda's under `<M>b__4_0`; [`FoldCompilerGenerated`](./src/FlowthruCoverage/Flows/CoverageAnalysis/Steps/FoldCompilerGeneratedStep.cs) attributes those lines to `M`, so they count toward the method that was written.
- **[Pre-pipeline staging](./src/FlowthruCoverage/scripts/stage-coverage.mjs):** stacking the runs, snapshotting the working tree, judging each entry fresh or stale and deriving the project list and inventory from git happen before the Flowthru host starts; the script hands typed CSV/JSON/XML inputs to the Catalog, and the Catalog's checks take it from there.

## Structure

### Diagram

<!-- flowthru:mermaid:start -->
#### Coverage

```mermaid
flowchart TB

    %% External Data Inputs
    CoverageEntries[("CoverageEntries")]
    CoveragePackages[("CoveragePackages")]
    CoverageRun[("CoverageRun")]
    CoverageXmlFiles[("CoverageXmlFiles")]
    ProjectManifest[("ProjectManifest")]
    SrcInventory[("SrcInventory")]

    subgraph Coverage["Coverage"]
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
    CoverageXmlFiles --> FlattenCobertura
    CoverageEntries --> FlattenCobertura
    CoveragePackages --> FlattenCobertura
    SrcInventory --> FlattenCobertura
    FlattenCobertura --> LineCoverage
    FlattenCobertura --> DroppedCoverage
    LineCoverage --> FoldCompilerGenerated
    FoldCompilerGenerated --> MethodLineCoverage
    CoverageRun --> BuildLineFacts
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
    CoverageRuns[("CoverageRuns")]
    ProjectManifest[("ProjectManifest")]
    SrcInventory[("SrcInventory")]
    UnitCoverageReportOptions{{"UnitCoverageReportOptions"}}
    UnitCoverageReportTemplate[("UnitCoverageReportTemplate")]

    subgraph Coverage_us["Coverage"]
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
    CoverageRuns --> BuildReportHeader
    CoverageEntries --> BuildReportHeader
    ProjectManifest --> BuildReportHeader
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
    ProjectManifest --> ClassifyCoverage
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
│   │   │   ├── contract/
│   │   │   │   ├── coverage_entries/
│   │   │   │   │   ├── duplicate_name.json
│   │   │   │   │   ├── empty_report_target_with_code.json
│   │   │   │   │   ├── errored_entry.json
│   │   │   │   │   ├── example_hit_nothing.json
│   │   │   │   │   ├── filtered_entry.json
│   │   │   │   │   ├── filtered_partial_entry.json
│   │   │   │   │   ├── lines_valid_zero.json
│   │   │   │   │   ├── newer_failure.json
│   │   │   │   │   ├── no_tree.json
│   │   │   │   │   ├── none.json
│   │   │   │   │   ├── other_build.json
│   │   │   │   │   ├── outside_solution.json
│   │   │   │   │   ├── partly_stale_entry.json
│   │   │   │   │   ├── profiler_not_attached.json
│   │   │   │   │   ├── settings_mismatch_entry.json
│   │   │   │   │   ├── stacked_runs.json
│   │   │   │   │   ├── stale_entry.json
│   │   │   │   │   ├── stale_entry_with_drops.json
│   │   │   │   │   ├── stale_entry_with_report.json
│   │   │   │   │   ├── stale_twin_of_a_unit_entry.json
│   │   │   │   │   ├── target_not_hit.json
│   │   │   │   │   ├── two_tests_one_target.json
│   │   │   │   │   ├── unknown_kind.json
│   │   │   │   │   └── valid.json
│   │   │   │   ├── coverage_entry_files/
│   │   │   │   │   ├── changed_file_counted.json
│   │   │   │   │   ├── changed_file_dropped.json
│   │   │   │   │   ├── file_built_two_ways.json
│   │   │   │   │   ├── listed_twice.json
│   │   │   │   │   ├── unchanged_file_dropped.json
│   │   │   │   │   └── valid.json
│   │   │   │   ├── coverage_packages/
│   │   │   │   │   ├── listed_twice.json
│   │   │   │   │   ├── valid.json
│   │   │   │   │   └── zero_hit_target.json
│   │   │   │   ├── coverage_run/
│   │   │   │   │   ├── dirty_tree.json
│   │   │   │   │   ├── ignored_v2_run.json
│   │   │   │   │   ├── other_build.json
│   │   │   │   │   ├── single_full_run.json
│   │   │   │   │   ├── single_partial_run.json
│   │   │   │   │   ├── static_instrumentation.json
│   │   │   │   │   ├── undisclosed_settings.json
│   │   │   │   │   ├── unknown_declared_skip.json
│   │   │   │   │   ├── unknown_mode.json
│   │   │   │   │   ├── unknown_schema.json
│   │   │   │   │   ├── unnamed_tool_version.json
│   │   │   │   │   ├── unnamed_tree.json
│   │   │   │   │   └── valid.json
│   │   │   │   ├── coverage_runs/
│   │   │   │   │   ├── duplicate_run.json
│   │   │   │   │   ├── failed_full_run_in_overlay.json
│   │   │   │   │   ├── failed_partial_run.json
│   │   │   │   │   ├── failed_run_staged_alone.json
│   │   │   │   │   ├── full_run_filtered.json
│   │   │   │   │   ├── full_run_incomplete.json
│   │   │   │   │   ├── full_run_unfinished.json
│   │   │   │   │   ├── full_run_without_examples.json
│   │   │   │   │   ├── no_tree.json
│   │   │   │   │   ├── none.json
│   │   │   │   │   ├── static_instrumentation.json
│   │   │   │   │   ├── unknown_scope.json
│   │   │   │   │   └── valid.json
│   │   │   │   ├── project_manifest/
│   │   │   │   │   ├── duplicate_assembly.json
│   │   │   │   │   ├── never_measured_overlay.json
│   │   │   │   │   ├── no_data_in_single_run.json
│   │   │   │   │   ├── skip_of_measured_project.json
│   │   │   │   │   ├── unknown_type.json
│   │   │   │   │   ├── unmeasured_example.json
│   │   │   │   │   ├── unmeasured_test_project.json
│   │   │   │   │   └── valid.json
│   │   │   │   └── src_inventory/
│   │   │   │       ├── duplicate_path.json
│   │   │   │       ├── line_past_end.json
│   │   │   │       ├── owned_by_no_library.json
│   │   │   │       ├── reported_path_not_in_source.json
│   │   │   │       ├── reported_url_as_staged.json
│   │   │   │       └── valid.json
│   │   │   └── staged-run/
│   │   │       ├── entries.csv
│   │   │       ├── entry_files.csv
│   │   │       ├── packages.csv
│   │   │       ├── projects.csv
│   │   │       ├── runs.json
│   │   │       ├── src_inventory.csv
│   │   │       ├── staged.json
│   │   │       └── coverage/
│   │   │           ├── Flowthru.Extensions.Csv.Tests.xml
│   │   │           └── Flowthru.Extensions.Excel.Tests.xml
│   │   ├── Schemas/
│   │   │   ├── CoberturaReport.cs
│   │   │   ├── CoverageEntryRow.cs
│   │   │   ├── CoveragePackageRow.cs
│   │   │   ├── CoverageRunRecord.cs
│   │   │   ├── EntryFileRow.cs
│   │   │   ├── ProjectManifestEntry.cs
│   │   │   └── SrcInventoryEntry.cs
│   │   ├── Staged/
│   │   │   ├── entries.csv
│   │   │   ├── entry_files.csv
│   │   │   ├── packages.csv
│   │   │   ├── projects.csv
│   │   │   ├── runs.json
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
│   │       ├── CoverageDefinition.cs
│   │       ├── FlattenCoberturaStep.cs
│   │       └── FoldCompilerGeneratedStep.cs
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
    ├── make-contract-fixtures.mjs
    ├── make-fixture.mjs
    ├── stage-coverage.mjs
    ├── stage-lib.mjs
    └── stage-lib.test.mjs
```
<!-- flowthru:filetree:end -->
