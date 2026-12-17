// Generates the fixtures for the raw catalog's FUnit item tests
// (Catalogs/_01_Raw/Fixtures/contract/<item>/<case>.json): one valid staged input
// per item, plus one variant per contract check that the check must fail.
//
//   node scripts/make-contract-fixtures.mjs [out-dir]
//
// The output directory is deleted and rewritten.
import { mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const OUT = process.argv[2]
  ?? join(dirname(fileURLToPath(import.meta.url)), '..', 'Catalogs', '_01_Raw', 'Fixtures', 'contract');
const COMMIT = '785054b6c7f1d2e3a4b5c6d7e8f90a1b2c3d4e5f';
const TREE = '4b825dc642cb6eb9a060e54bf8d69288fbee4904';
const OLD_TREE = '9b2f3c1d4e5a6b7c8d9e0f1a2b3c4d5e6f7a8b9c';
const RS = '62a9eca9754687a9c1e3f082f306ef2246b18849df1ba8da45de32df111378cd';
const BUILD = `Debug/Microsoft Code Coverage 18.13.0/dynamic/${RS}`;
const OLD_BUILD = `Debug/Microsoft Code Coverage 18.12.1/dynamic/${RS}`;
const DOCKER = 'TestCategory!=RequiresDocker';

// A full run (every library test project and example) and a later partial run
// (the on-stop hook's: the affected test projects, RequiresDocker tests
// filtered out), stacked by the overlay.
const run = (id = 'full', scope = 'full') => ({
  RunId: id, Status: 'passed',
  StartedAt: scope === 'full' ? '2026-12-13T01:39:23Z' : '2026-12-13T09:12:00Z',
  FinishedAt: scope === 'full' ? '2026-12-13T01:51:01Z' : '2026-12-13T09:13:40Z',
  ScopeKind: scope, Tree: scope === 'full' ? OLD_TREE : TREE,
  CommitSha: COMMIT, Branch: 'main', Dirty: scope !== 'full', Configuration: 'Debug', Build: 'performed',
  CoverageTool: 'Microsoft Code Coverage', CoverageToolVersion: '18.13.0', Instrumentation: 'dynamic', BuildId: BUILD,
  DotnetSdk: '10.0.405', Filtered: scope !== 'full', Filter: scope === 'full' ? '' : DOCKER,
  ProjectSelection: scope === 'full' ? 'default' : 'affected', ExampleSelection: scope === 'full' ? 'all' : 'affected',
  CompleteLibrarySet: scope === 'full', CompleteExampleSet: scope === 'full',
  ExpectedLibraryProjects: ['Pkg.Tests', 'Umbrella.Tests'], UnselectedLibraryProjects: scope === 'full' ? [] : ['Umbrella.Tests'],
  SelectedExamples: scope === 'full' ? ['Ex'] : [], EmptyReportsAccepted: scope === 'full' ? ['Umbrella.Tests'] : [],
  RunSettingsSha256: RS, GatedTiers: [{ Name: 'postgres', Active: false }, { Name: 'docker', Active: true }],
  Supplies: scope === 'full' ? 3 : 1, StagedAlone: false,
});
const settings = () => ({
  Path: 'coverage.runsettings', Sha256: RS,
  ModuleInclude: ['.*[\\\\/]Flowthru[^\\\\/]*\\.dll$'],
  ModuleExclude: ['.*[\\\\/][^\\\\/]*\\.Tests\\.dll$'],
  AttributeExclude: ['^System\\.ObsoleteAttribute$'],
  SourceExclude: ['.*[\\\\/]obj[\\\\/].*\\.cs$'],
  MergeDefaults: 'module_paths=false; attributes=false; sources=false',
  SkipAutoProperties: true, DynamicManagedInstrumentation: true, StaticManagedInstrumentation: false, CollectFromChildProcesses: false,
});
// The overlay of the two runs; the partial run is the reference (the newest
// supplying a fresh entry).
const record = () => ({
  Schema: 'flowthru.coverage-staged/v3', StagedAt: '2026-12-13T10:00:00Z', StagedId: `overlay-20261213T100000Z-${TREE.slice(0, 8)}`,
  Mode: 'overlay', SingleRunScope: '', StagedTree: TREE, CommitSha: COMMIT, Branch: 'main', Dirty: false, BuildId: BUILD,
  ReferenceRun: run('hook', 'partial'), ExamplesMeasured: true, EmptyReportsAccepted: ['Umbrella.Tests'],
  RunSettings: settings(), IgnoredRuns: [], UnknownDeclaredSkips: [],
});
const single = () => ({
  ...record(), StagedId: 'full', Mode: 'single-run', SingleRunScope: 'full', ReferenceRun: { ...run('full', 'full'), StagedAlone: true },
});
const entry = (name = 'Pkg.Tests', kind = 'project') => ({
  RunId: 'full', RunStartedAt: '2026-12-13T01:39:23Z', RunScope: 'full', CommitSha: COMMIT, Tree: TREE, StagedTree: TREE,
  DroppedFiles: 0, DroppedPaths: '', Stale: false, StaleReason: '', BuildId: BUILD, StagedBuildId: BUILD,
  Kind: kind, Name: name, Csproj: kind === 'project' ? `tests/core/${name}/${name}.csproj` : '',
  ProjectType: kind === 'project' ? 'LibraryTest' : 'Example', Status: 'ok', Errors: '', Warnings: '', Filtered: false, Filter: '',
  NewerFailureRunId: '', NewerFailure: '',
  TargetAssembly: kind === 'project' ? 'Pkg' : '', TargetProject: kind === 'project' ? 'src/core/Pkg/Pkg.csproj' : '',
  TargetHasCode: kind === 'project', TargetLinesValid: kind === 'project' ? 10 : 0, TargetLinesCovered: kind === 'project' ? 8 : 0,
  TargetState: kind === 'project' ? 'measured' : 'example', ProfilerInitialized: true, EmptyReportAccepted: false,
  XmlFile: `${name}.xml`, XmlSha256: RS, LinesValid: 10, LinesCovered: 8, BranchesValid: 4, BranchesCovered: 2,
  SourceDir: 'src/', TestsPassed: 3, TestsFailed: 0, TestsNotRun: 0, NotRunReasons: '', DurationS: 1,
});
const umbrella = () => ({
  ...entry('Umbrella.Tests'), TargetAssembly: 'Umbrella', TargetProject: 'src/core/Umbrella/Umbrella.csproj',
  TargetHasCode: false, TargetLinesValid: 0, TargetLinesCovered: 0, TargetState: 'target-has-no-code',
  EmptyReportAccepted: true, Warnings: 'empty-report-accepted;target-has-no-code', XmlFile: '', XmlSha256: '',
  LinesValid: 0, LinesCovered: 0, BranchesValid: 0, BranchesCovered: 0, SourceDir: '',
});
const entries = () => [entry(), umbrella(), entry('Ex', 'example')];
/** Pkg.Tests re-measured by the later partial run, filtered; the rest from the full run, whose own files did not change. */
const stacked = () => {
  const e = entries();
  Object.assign(e[0], { RunId: 'hook', RunStartedAt: '2026-12-13T09:12:00Z', RunScope: 'partial', Filtered: true, Filter: DOCKER });
  for (const x of [e[1], e[2]]) x.Tree = OLD_TREE;
  return e;
};
/** Pkg.Tests' own tests changed since (and it used an older tool): a row, with its reason, without a report. */
const stale = () => {
  const e = entries();
  Object.assign(e[0], {
    Tree: OLD_TREE, Stale: true, StaleReason: '1 file(s) of its tests, settings or build changed since: tests/core/Pkg.Tests/ATests.cs',
    XmlFile: '', BuildId: OLD_BUILD,
  });
  return e;
};
// Both entries cover A.cs and B.cs of Pkg; the blobs are the files' contents.
const A = 'a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1a1';
const A_OLD = 'a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0a0';
const B = 'b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1b1';
const entryFile = (entry, rel, blob, digest, runId = 'full') => ({
  Entry: entry, RunId: runId, RepoPath: `src/core/Pkg/${rel}`, EntryBlob: blob, StagedBlob: blob, Dropped: false,
  InstrumentedLines: 6, LinesDigest: digest, ReferenceLinesDigest: digest,
});
const entryFiles = () => [
  entryFile('Ex', 'A.cs', A, 'd-a'), entryFile('Ex', 'B.cs', B, 'd-b'),
  entryFile('Pkg.Tests', 'A.cs', A, 'd-a', 'hook'), entryFile('Pkg.Tests', 'B.cs', B, 'd-b', 'hook'),
];
const pkg = (entry = 'Pkg.Tests', name = 'Pkg', isTarget = true) => ({
  RunId: 'full', Entry: entry, Package: name, IsTarget: isTarget, ZeroHit: false, LinesValid: 10, LinesCovered: 8, Files: 1, Classes: 1,
});
const project = (name, type, mode = 'single-run') => ({
  AssemblyName: name, ProjectType: type, Subgroup: type === 'Library' || type === 'LibraryTest' ? 'Core' : '',
  Csproj: `${type === 'Library' ? 'src' : type === 'Example' ? 'examples/starter' : type === 'IntegrationTest' ? 'tests/integration' : 'tests/core'}/${name}/${name}.csproj`,
  ProjectDir: `${type === 'Library' ? 'src' : type === 'Example' ? 'examples/starter' : type === 'IntegrationTest' ? 'tests/integration' : 'tests/core'}/${name}/`,
  InSolution: true, HasCode: name !== 'Umbrella',
  CoverageExpected: type === 'LibraryTest' || type === 'IntegrationTest' || type === 'Example',
  Measured: type === 'LibraryTest' || type === 'Example', DeclaredSkip: '', StagedMode: mode, NoDataReason: '', LibraryDependents: type === 'Library' && name === 'Pkg' ? 1 : 0,
});
const projects = (mode = 'single-run') => [
  project('Pkg', 'Library', mode), project('Umbrella', 'Library', mode), project('Pkg.Tests', 'LibraryTest', mode),
  project('Umbrella.Tests', 'LibraryTest', mode),
  { ...project('Packaging.Tests', 'IntegrationTest', mode), DeclaredSkip: 'tests the packed nupkgs, not the src assemblies' },
  project('Ex', 'Example', mode), { ...project('Kits', 'TestSupport', mode), CoverageExpected: false, Measured: false },
];
const file = (rel, max = 12, owner = 'Pkg') => ({
  AssemblyName: owner, RelativePath: rel, TotalLines: 20, RepoPath: `src/core/${owner}/${rel}`, ExcludedByFile: '',
  ExcludeAttributes: '', InSource: true, ReportedMaxLine: max,
});
const inventory = () => [file('A.cs'), file('B.cs', 0), { ...file('Obj.cs', 0), ExcludedByFile: '.*[\\\\/]obj[\\\\/].*\\.cs$' }];
const runs = () => [run('hook', 'partial'), run('full', 'full')];
const edit = (make, change) => { const v = make(); change(v); return v; };

const cases = {
  coverage_run: {
    valid: record(),
    single_full_run: single(),
    unknown_schema: edit(record, (r) => { r.Schema = 'flowthru.coverage-staged/v2'; }),
    unknown_mode: edit(record, (r) => { r.Mode = 'merged'; }),
    single_partial_run: edit(single, (r) => { r.SingleRunScope = 'partial'; r.ReferenceRun = run('hook', 'partial'); r.StagedId = 'hook'; }),
    unnamed_tree: edit(record, (r) => { r.StagedTree = ''; }),
    other_build: edit(record, (r) => { r.BuildId = OLD_BUILD; }),
    undisclosed_settings: edit(record, (r) => { r.RunSettings.Sha256 = ''; }),
    unnamed_tool_version: edit(record, (r) => { r.ReferenceRun.CoverageToolVersion = ''; }),
    static_instrumentation: edit(record, (r) => { r.RunSettings.StaticManagedInstrumentation = true; }),
    dirty_tree: edit(record, (r) => { r.Dirty = true; }),
    unknown_declared_skip: edit(record, (r) => { r.UnknownDeclaredSkips = ['Gone.Tests']; }),
    ignored_v2_run: edit(record, (r) => {
      r.IgnoredRuns = [{ RunId: '20261210T120000Z-785054b6-4242', Reason: 'manifest schema "flowthru.coverage-run/v2": the overlay reads flowthru.coverage-run/v3 runs only (older runs carry no measured tree)' }];
    }),
  },
  coverage_runs: {
    valid: runs(),
    failed_partial_run: edit(runs, (r) => { r[0].Status = 'failed'; }),
    failed_full_run_in_overlay: edit(runs, (r) => { r[1].Status = 'failed'; }),
    failed_run_staged_alone: [{ ...run('full', 'full'), Status: 'failed', StagedAlone: true }],
    full_run_unfinished: edit(runs, (r) => { r[1].Status = 'running'; r[1].FinishedAt = ''; }),
    full_run_filtered: edit(runs, (r) => { r[1].Filtered = true; r[1].Filter = DOCKER; }),
    full_run_incomplete: edit(runs, (r) => { r[1].CompleteLibrarySet = false; r[1].UnselectedLibraryProjects = ['Umbrella.Tests']; }),
    full_run_without_examples: edit(runs, (r) => { r[1].CompleteExampleSet = false; r[1].ExampleSelection = 'none'; }),
    unknown_scope: edit(runs, (r) => { r[0].ScopeKind = 'affected'; }),
    no_tree: edit(runs, (r) => { r[0].Tree = ''; }),
    static_instrumentation: edit(runs, (r) => { r[0].Instrumentation = 'static'; }),
    duplicate_run: [...runs(), run('full', 'full')],
    none: [],
  },
  coverage_entries: {
    valid: entries(),
    stacked_runs: stacked(),
    stale_entry: stale(),
    newer_failure: edit(entries, (e) => { e[0].NewerFailureRunId = 'hook'; e[0].NewerFailure = 'tests-failed'; }),
    filtered_partial_entry: edit(entries, (e) => { Object.assign(e[0], { RunId: 'hook', RunScope: 'partial', Filtered: true, Filter: DOCKER }); }),
    errored_entry: edit(entries, (e) => { e[0].Status = 'error'; e[0].Errors = 'tests-failed'; }),
    filtered_entry: edit(entries, (e) => { e[0].Filtered = true; e[0].Filter = DOCKER; }),
    partly_stale_entry: edit(entries, (e) => { Object.assign(e[2], { Tree: OLD_TREE, DroppedFiles: 1, DroppedPaths: 'src/core/Pkg/A.cs' }); }),
    stale_entry_with_drops: edit(stale, (e) => { Object.assign(e[0], { DroppedFiles: 1, DroppedPaths: 'src/core/Pkg/A.cs' }); }),
    no_tree: edit(entries, (e) => { e[0].Tree = ''; }),
    stale_entry_with_report: edit(stale, (e) => { e[0].XmlFile = 'Pkg.Tests.xml'; }),
    other_build: edit(entries, (e) => { e[2].BuildId = OLD_BUILD; }),
    settings_mismatch_entry: edit(entries, (e) => {
      Object.assign(e[2], {
        BuildId: OLD_BUILD, Stale: true, XmlFile: '',
        StaleReason: "measured with different coverage settings (coverage tool Microsoft Code Coverage 18.12.1, the staged build's Microsoft Code Coverage 18.13.0)",
      });
    }),
    unknown_kind: edit(entries, (e) => { e[0].Kind = 'benchmark'; }),
    outside_solution: edit(entries, (e) => { e[0].ProjectType = ''; }),
    profiler_not_attached: edit(entries, (e) => { e[0].ProfilerInitialized = false; }),
    lines_valid_zero: edit(entries, (e) => { Object.assign(e[0], { LinesValid: 0, LinesCovered: 0, BranchesValid: 0, BranchesCovered: 0 }); }),
    empty_report_target_with_code: edit(entries, (e) => { Object.assign(e[1], { TargetHasCode: true, TargetState: 'measured', TargetLinesCovered: 1 }); }),
    target_not_hit: edit(entries, (e) => { e[0].TargetLinesCovered = 0; }),
    example_hit_nothing: edit(entries, (e) => { e[2].LinesCovered = 0; }),
    duplicate_name: [...entries(), entry('Ex', 'example')],
    two_tests_one_target: [...entries(), { ...entry('Pkg.MoreTests'), XmlFile: 'Pkg.MoreTests.xml' }],
    stale_twin_of_a_unit_entry: [
      ...entries(),
      { ...entry('Pkg.MoreTests'), Tree: OLD_TREE, Stale: true, XmlFile: '', StaleReason: '1 file(s) of its tests, settings or build changed since: tests/core/Pkg.MoreTests/A.cs' },
    ],
    none: [],
  },
  coverage_entry_files: {
    valid: entryFiles(),
    changed_file_dropped: edit(entryFiles, (f) => { Object.assign(f[0], { EntryBlob: A_OLD, Dropped: true, InstrumentedLines: 5, LinesDigest: 'd-a-old' }); }),
    changed_file_counted: edit(entryFiles, (f) => { f[0].EntryBlob = A_OLD; }),
    unchanged_file_dropped: edit(entryFiles, (f) => { f[0].Dropped = true; }),
    file_built_two_ways: edit(entryFiles, (f) => { f[1].LinesDigest = 'd-b-other'; }),
    listed_twice: [...entryFiles(), entryFile('Ex', 'A.cs', A, 'd-a')],
  },
  coverage_packages: {
    valid: [pkg(), pkg('Pkg.Tests', 'Core', false), pkg('Ex', 'Pkg', false)],
    listed_twice: [pkg(), pkg()],
    zero_hit_target: [{ ...pkg(), ZeroHit: true, LinesCovered: 0 }],
  },
  project_manifest: {
    valid: projects(),
    never_measured_overlay: edit(() => projects('overlay'), (p) => { p[3].Measured = false; p[3].NoDataReason = 'no run measured it'; }),
    unmeasured_test_project: edit(projects, (p) => { p[3].Measured = false; }),
    no_data_in_single_run: edit(projects, (p) => { p[3].Measured = false; p[3].NoDataReason = 'no run measured it'; }),
    unmeasured_example: edit(projects, (p) => { p[5].Measured = false; }),
    skip_of_measured_project: edit(projects, (p) => { p[2].DeclaredSkip = 'stale reason'; }),
    duplicate_assembly: [...projects(), project('Pkg.Tests', 'LibraryTest')],
    unknown_type: edit(projects, (p) => { p[6].ProjectType = 'Other'; }),
  },
  src_inventory: {
    valid: inventory(),
    reported_path_not_in_source: edit(inventory, (i) => { i[1].InSource = false; i[1].ReportedMaxLine = 3; }),
    reported_url_as_staged: [...inventory(), { ...file('https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', 7, ''), RepoPath: 'src/https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', RelativePath: 'src/https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', TotalLines: 0, InSource: false }],
    owned_by_no_library: edit(inventory, (i) => { i[0].AssemblyName = ''; }),
    line_past_end: edit(inventory, (i) => { i[0].ReportedMaxLine = 21; }),
    duplicate_path: [...inventory(), file('A.cs')],
  },
};

rmSync(OUT, { recursive: true, force: true });
for (const [item, cs] of Object.entries(cases)) {
  mkdirSync(join(OUT, item), { recursive: true });
  for (const [name, value] of Object.entries(cs)) writeFileSync(join(OUT, item, `${name}.json`), JSON.stringify(value, null, 2) + '\n');
}
console.log('ok');
