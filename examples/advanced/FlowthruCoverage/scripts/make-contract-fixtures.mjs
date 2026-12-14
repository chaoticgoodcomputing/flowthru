// Generates the fixtures for the raw catalog's FUnit item tests
// (Data/_01_Raw/Fixtures/contract/<item>/<case>.json): one valid staged input
// per item, plus one variant per contract check that the check must fail.
//
//   node scripts/make-contract-fixtures.mjs [out-dir]
//
// The output directory is deleted and rewritten.
import { mkdirSync, writeFileSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const OUT = process.argv[2]
  ?? join(dirname(fileURLToPath(import.meta.url)), '..', 'Data', '_01_Raw', 'Fixtures', 'contract');
const COMMIT = '785054b6c7f1d2e3a4b5c6d7e8f90a1b2c3d4e5f';
const RS = '62a9eca9754687a9c1e3f082f306ef2246b18849df1ba8da45de32df111378cd';
const BUILD = `${COMMIT}/clean/Debug/Microsoft Code Coverage 18.13.0/dynamic/${RS}`;
const clone = (o) => JSON.parse(JSON.stringify(o));

const run = (id = 'lib') => ({
  RunId: id, Status: 'passed', StartedAt: '2026-12-13T01:39:23Z', FinishedAt: '2026-12-13T01:51:01Z',
  CommitSha: COMMIT, Branch: 'main', Dirty: false, DiffSha256: '', Configuration: 'Debug', Build: 'performed',
  CoverageTool: 'Microsoft Code Coverage', CoverageToolVersion: '18.13.0', Instrumentation: 'dynamic', BuildId: BUILD,
  DotnetSdk: '10.0.405', Filtered: false, Filter: '', ProjectSelection: 'default', ExampleSelection: id === 'lib' ? 'none' : 'all',
  CompleteLibrarySet: true, ExpectedLibraryProjects: ['Pkg.Tests', 'Umbrella.Tests'], UnselectedLibraryProjects: [],
  SelectedExamples: id === 'lib' ? [] : ['Ex'], EmptyReportsAccepted: id === 'lib' ? ['Umbrella.Tests'] : [],
  RunSettingsSha256: RS, GatedTiers: [{ Name: 'postgres', Active: false }, { Name: 'docker', Active: true }],
});
const record = () => ({
  Schema: 'flowthru.coverage-staged/v2', StagedAt: '2026-12-13T02:00:00Z', CommitSha: COMMIT, Dirty: false, DiffSha256: '',
  TreeMode: 'commit', ExamplesSource: 'separate-run', LibraryRun: run('lib'), ExamplesRun: run('ex'),
  RunSettings: {
    Path: 'coverage.runsettings', Sha256: RS,
    ModuleInclude: ['.*[\\\\/]Flowthru[^\\\\/]*\\.dll$'],
    ModuleExclude: ['.*[\\\\/][^\\\\/]*\\.Tests\\.dll$'],
    AttributeExclude: ['^System\\.ObsoleteAttribute$'],
    SourceExclude: ['.*[\\\\/]obj[\\\\/].*\\.cs$'],
    MergeDefaults: 'module_paths=false; attributes=false; sources=false',
    SkipAutoProperties: true, DynamicManagedInstrumentation: true, StaticManagedInstrumentation: false, CollectFromChildProcesses: false,
  },
  UnknownDeclaredSkips: [],
});
const entry = (name = 'Pkg.Tests', kind = 'project') => ({
  RunId: kind === 'project' ? 'lib' : 'ex', CommitSha: COMMIT, StagedCommitSha: COMMIT, BuildId: BUILD, StagedBuildId: BUILD,
  Kind: kind, Name: name, Csproj: kind === 'project' ? `tests/core/${name}/${name}.csproj` : '',
  ProjectType: kind === 'project' ? 'LibraryTest' : 'Example', Status: 'ok', Errors: '', Warnings: '', Filtered: false,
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
const pkg = (entry = 'Pkg.Tests', name = 'Pkg', isTarget = true) => ({
  RunId: 'lib', Entry: entry, Package: name, IsTarget: isTarget, ZeroHit: false, LinesValid: 10, LinesCovered: 8, Files: 1, Classes: 1,
});
const project = (name, type) => ({
  AssemblyName: name, ProjectType: type, Subgroup: type === 'Library' || type === 'LibraryTest' ? 'Core' : '',
  Csproj: `${type === 'Library' ? 'src' : type === 'Example' ? 'examples/starter' : type === 'IntegrationTest' ? 'tests/integration' : 'tests/core'}/${name}/${name}.csproj`,
  ProjectDir: `${type === 'Library' ? 'src' : type === 'Example' ? 'examples/starter' : type === 'IntegrationTest' ? 'tests/integration' : 'tests/core'}/${name}/`,
  InSolution: true, HasCode: name !== 'Umbrella',
  CoverageExpected: type === 'LibraryTest' || type === 'IntegrationTest' || type === 'Example',
  Measured: type === 'LibraryTest' || type === 'Example', DeclaredSkip: '',
});
const projects = () => [
  project('Pkg', 'Library'), project('Umbrella', 'Library'), project('Pkg.Tests', 'LibraryTest'), project('Umbrella.Tests', 'LibraryTest'),
  { ...project('Packaging.Tests', 'IntegrationTest'), DeclaredSkip: 'tests the packed nupkgs, not the src assemblies' },
  project('Ex', 'Example'), { ...project('Kits', 'TestSupport'), CoverageExpected: false, Measured: false },
];
const file = (rel, max = 12, owner = 'Pkg') => ({
  AssemblyName: owner, RelativePath: rel, TotalLines: 20, RepoPath: `src/core/${owner}/${rel}`, ExcludedByFile: '',
  ExcludeAttributes: '', InSource: true, ReportedMaxLine: max,
});
const inventory = () => [file('A.cs'), file('B.cs', 0), { ...file('Obj.cs', 0), ExcludedByFile: '.*[\\\\/]obj[\\\\/].*\\.cs$' }];

const cases = {
  coverage_run: {
    valid: record(),
    unknown_schema: (() => { const r = record(); r.Schema = 'flowthru.coverage-staged/v1'; return r; })(),
    failed_run: (() => { const r = record(); r.LibraryRun.Status = 'failed'; return r; })(),
    unfinished_run: (() => { const r = record(); r.LibraryRun.Status = 'running'; r.LibraryRun.FinishedAt = ''; return r; })(),
    filtered_run: (() => { const r = record(); r.LibraryRun.Filtered = true; r.LibraryRun.Filter = 'FullyQualifiedName~Csv'; return r; })(),
    partial_library_set: (() => { const r = record(); r.LibraryRun.CompleteLibrarySet = false; r.LibraryRun.UnselectedLibraryProjects = ['Umbrella.Tests']; return r; })(),
    failed_examples_run: (() => { const r = record(); r.ExamplesRun.Status = 'interrupted'; return r; })(),
    partial_examples_run: (() => { const r = record(); r.ExamplesRun.ExampleSelection = 'affected'; return r; })(),
    record_other_commit: (() => { const r = record(); r.CommitSha = 'f'.repeat(40); return r; })(),
    examples_other_commit: (() => { const r = record(); r.ExamplesRun.CommitSha = 'a'.repeat(40); return r; })(),
    examples_other_tree: (() => { const r = record(); r.ExamplesRun.Dirty = true; r.ExamplesRun.DiffSha256 = 'b'.repeat(64); r.ExamplesRun.BuildId = `${COMMIT}/${'b'.repeat(64)}/Debug/Microsoft Code Coverage 18.13.0/dynamic/${RS}`; return r; })(),
    examples_other_tool_version: (() => { const r = record(); r.ExamplesRun.CoverageToolVersion = '18.12.1'; r.ExamplesRun.BuildId = BUILD.replace('18.13.0', '18.12.1'); return r; })(),
    undisclosed_settings: (() => { const r = record(); r.RunSettings.Sha256 = ''; return r; })(),
    unnamed_tool_version: (() => { const r = record(); r.LibraryRun.CoverageToolVersion = ''; r.ExamplesRun.CoverageToolVersion = ''; return r; })(),
    static_instrumentation: (() => { const r = record(); r.RunSettings.StaticManagedInstrumentation = true; return r; })(),
    dirty_tree: (() => { const r = record(); for (const x of [r, r.LibraryRun, r.ExamplesRun]) { x.Dirty = true; x.DiffSha256 = 'c'.repeat(64); } return r; })(),
    unknown_declared_skip: (() => { const r = record(); r.UnknownDeclaredSkips = ['Gone.Tests']; return r; })(),
  },
  coverage_entries: {
    valid: entries(),
    errored_entry: (() => { const e = entries(); e[0].Status = 'error'; e[0].Errors = 'tests-failed'; return e; })(),
    filtered_entry: (() => { const e = entries(); e[0].Filtered = true; return e; })(),
    other_commit: (() => { const e = entries(); e[2].CommitSha = 'f'.repeat(40); return e; })(),
    no_commit: (() => { const e = entries(); e[0].CommitSha = 'HEAD'; e[0].StagedCommitSha = 'HEAD'; return e; })(),
    other_build: (() => { const e = entries(); e[2].BuildId = BUILD.replace('/clean/', `/${'d'.repeat(64)}/`); return e; })(),
    unknown_kind: (() => { const e = entries(); e[0].Kind = 'benchmark'; return e; })(),
    outside_solution: (() => { const e = entries(); e[0].ProjectType = ''; return e; })(),
    profiler_not_attached: (() => { const e = entries(); e[0].ProfilerInitialized = false; return e; })(),
    lines_valid_zero: (() => { const e = entries(); Object.assign(e[0], { LinesValid: 0, LinesCovered: 0, BranchesValid: 0, BranchesCovered: 0 }); return e; })(),
    empty_report_target_with_code: (() => { const e = entries(); Object.assign(e[1], { TargetHasCode: true, TargetState: 'measured', TargetLinesCovered: 1 }); return e; })(),
    target_not_hit: (() => { const e = entries(); e[0].TargetLinesCovered = 0; return e; })(),
    example_hit_nothing: (() => { const e = entries(); e[2].LinesCovered = 0; return e; })(),
    duplicate_name: (() => { const e = entries(); e.push(entry()); return e; })(),
    none: [],
  },
  coverage_packages: {
    valid: [pkg(), pkg('Pkg.Tests', 'Core', false), pkg('Ex', 'Pkg', false)],
    listed_twice: [pkg(), pkg()],
    zero_hit_target: [{ ...pkg(), ZeroHit: true, LinesCovered: 0 }],
  },
  project_manifest: {
    valid: projects(),
    unmeasured_test_project: (() => { const p = projects(); p[3].Measured = false; return p; })(),
    unmeasured_example: (() => { const p = projects(); p[5].Measured = false; return p; })(),
    skip_of_measured_project: (() => { const p = projects(); p[2].DeclaredSkip = 'stale reason'; return p; })(),
    duplicate_assembly: (() => { const p = projects(); p.push(project('Pkg.Tests', 'LibraryTest')); return p; })(),
    unknown_type: (() => { const p = projects(); p[6].ProjectType = 'Other'; return p; })(),
  },
  src_inventory: {
    valid: inventory(),
    reported_path_not_in_source: (() => { const i = inventory(); i[1].InSource = false; i[1].ReportedMaxLine = 3; return i; })(),
    reported_url_as_staged: [...inventory(), { ...file('https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', 7, ''), RepoPath: 'src/https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', RelativePath: 'src/https://raw.githubusercontent.com/o/flowthru/abc/src/core/Pkg/A.cs', TotalLines: 0, InSource: false }],
    owned_by_no_library: (() => { const i = inventory(); i[0].AssemblyName = ''; return i; })(),
    line_past_end: (() => { const i = inventory(); i[0].ReportedMaxLine = 21; return i; })(),
    duplicate_path: [...inventory(), file('A.cs')],
  },
};

rmSync(OUT, { recursive: true, force: true });
for (const [item, cs] of Object.entries(cases)) {
  mkdirSync(join(OUT, item), { recursive: true });
  for (const [name, value] of Object.entries(cs)) writeFileSync(join(OUT, item, `${name}.json`), JSON.stringify(value, null, 2) + '\n');
}
console.log('ok');
