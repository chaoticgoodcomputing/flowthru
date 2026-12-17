#!/usr/bin/env node
/**
 * Stage coverage runs as FlowthruCoverage's raw inputs.
 *
 * Reads run directories written by scripts/coverage-runner/run.mjs through
 * their manifest.json. It never globs for coverage XMLs and never picks by
 * modification time.
 *
 * Usage (from anywhere in the repo):
 *   node examples/advanced/FlowthruCoverage/src/FlowthruCoverage/scripts/stage-coverage.mjs [options]
 *
 *   (no --run)          the overlay: every finished run under the run root,
 *                       stacked. For each library test project and example,
 *                       of the runs in which it passed (newest first, by the
 *                       run's start), the newest that is wholly fresh supplies
 *                       it, else the newest that is only partly stale, else
 *                       the newest. Runs of an older manifest schema, and
 *                       runs that never finished, are left out and listed in
 *                       staged.json.
 *   --run <id|dir>      exactly one run, which must be a full run that finished,
 *                       passed, was not filtered and measured every library test
 *                       project and every example. Anything else is refused with
 *                       the reasons, and nothing is staged.
 *   --run-root <dir>    where the runs are (default dist/coverage/runs)
 *   --dest <dir>        where to stage (default: the example's
 *                       data/01_Raw/Staged). Replaced as a whole; nothing
 *                       outside it is touched.
 *
 * The staged tree. Staging snapshots the working tree (tracked files and
 * untracked files git does not ignore, as they are on disk) as a git tree, and
 * reads the solution's projects and the src/ inventory from it. Staleness is
 * judged per (entry, file), against the tree its run measured (repo.tree):
 *   - a file its report covers that changed since is dropped from its facts
 *     (listed in entry_files.csv as Dropped); its facts for every other file
 *     still count, as those files are byte-identical in the staged tree;
 *   - a change to its tests (its test project, or for an example its own
 *     project and the examples harness, and the test kits and helpers they
 *     reference), to the coverage settings file, to a repo-wide build file
 *     (root build/, .props/.targets under src/, or a Directory.Build.*,
 *     Directory.Packages.props, NuGet.config or global.json above any of its
 *     projects), or to a build input (csproj, .props, .targets, lock file,
 *     build/) of a project whose code it measured makes it wholly stale, and so does a run measured with another build
 *     than the staged one. A wholly stale entry is staged as a row, with the
 *     reason, but not its report.
 *
 * Staging also writes, into each staged item, the facts the flow's checks
 * need to judge that item alone: every entry carries its run's tree and build
 * id beside the staged ones; every run says its scope; every project says
 * whether it had to be measured, whether it was, its declared skip (read from
 * the example's appsettings.json) and, in the overlay, why it has no data;
 * every source file carries the highest line any staged report instruments
 * in it, and a reported path that is no source file gets a row of its own.
 *
 * What is staged (see the example's README):
 *   staged.json        the staged record: mode, staged tree, reference run, settings, ignored runs
 *   runs.json          every run that supplies an entry, with its scope and verdict
 *   entries.csv        one row per measured test project or example, fresh or stale
 *   entry_files.csv    one row per (staged report, file it covers): the file's blob in
 *                      the entry's tree and in the staged tree, whether it is dropped,
 *                      and a digest of its instrumented lines
 *   packages.csv       one row per (staged report, instrumented assembly)
 *   projects.csv       the solution's projects, from Flowthru.slnx and csproj files
 *   src_inventory.csv  every src/**.cs file in the staged tree, with its owner
 *   coverage/<Name>.xml  each not wholly stale entry's Cobertura report, byte-identical to
 *                        the run's (none for an accepted empty report: a test
 *                        project whose target has no code)
 */

import { createHash } from 'node:crypto';
import { spawnSync } from 'node:child_process';
import {
  copyFileSync,
  existsSync,
  mkdirSync,
  readdirSync,
  readFileSync,
  realpathSync,
  renameSync,
  rmSync,
  statSync,
  writeFileSync,
} from 'node:fs';
import { dirname, isAbsolute, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { changedFiles, objectExists, snapshotTree } from '../../../../../../scripts/coverage-runner/snapshot.mjs';
import {
  STAGED_SCHEMA,
  attributeNames,
  attributeUses,
  buildId,
  buildMismatch,
  countLines,
  entryKey,
  excludedBy,
  overlaySelection,
  judgeEntry,
  libraryDependents,
  linesDigest,
  ownerOf,
  pickCandidate,
  projectReferences,
  projectManifest,
  reportTotals,
  reportedLines,
  runProblems,
  sourcePatterns,
  stagedId,
  staleReason,
  testDirs,
  toCsv,
} from './stage-lib.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const PROJECT_DIR = resolve(HERE, '..');
const EXAMPLE_DIR = resolve(PROJECT_DIR, '../..');
const ROOT = resolve(EXAMPLE_DIR, '../../..');
const DEFAULT_DEST = join(EXAMPLE_DIR, 'data', '01_Raw', 'Staged');
const DEFAULT_RUN_ROOT = join(ROOT, 'dist', 'coverage', 'runs');
const APPSETTINGS = join(PROJECT_DIR, 'appsettings.json');

/** Test projects no coverage run measures, with their reasons, from the example's configuration. */
function declaredSkips() {
  const settings = JSON.parse(readFileSync(APPSETTINGS, 'utf8'));
  return settings?.Flowthru?.Flows?.Coverage?.InputContract?.DeclaredSkips ?? {};
}

function die(lines) {
  const list = Array.isArray(lines) ? lines : [lines];
  process.stderr.write(`stage-coverage: refused\n${list.map((l) => `  - ${l}`).join('\n')}\n`);
  process.exit(1);
}

function git(args, { input, encoding = 'utf8' } = {}) {
  const r = spawnSync('git', args, {
    cwd: ROOT,
    input,
    encoding: encoding === 'buffer' ? undefined : encoding,
    maxBuffer: 1 << 30,
  });
  if (r.status !== 0) die(`git ${args.join(' ')} failed: ${r.stderr?.toString().trim()}`);
  return r.stdout;
}

function parseArgs(argv) {
  const opts = { run: null, runRoot: DEFAULT_RUN_ROOT, dest: DEFAULT_DEST };
  argv = argv.flatMap((a) => {
    const m = a.match(/^(--[a-z-]+)=(.*)$/s);
    return m ? [m[1], m[2]] : [a];
  });
  for (let i = 0; i < argv.length; i++) {
    const take = () => {
      if (i + 1 >= argv.length) die(`missing value for ${argv[i]}`);
      return argv[++i];
    };
    switch (argv[i]) {
      case '--run': opts.run = take(); break;
      case '--run-root': opts.runRoot = resolve(take()); break;
      case '--dest': opts.dest = resolve(take()); break;
      case '--examples-run':
        die('--examples-run is gone: the overlay (no --run) stacks a library run and an examples run on its own');
        break;
      case '-h':
      case '--help':
        process.stdout.write(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('*/')[0] + '*/\n');
        process.exit(0);
      default:
        die(`unknown argument ${argv[i]} (see --help)`);
    }
  }
  return opts;
}

function readManifest(dir) {
  try {
    return JSON.parse(readFileSync(join(dir, 'manifest.json'), 'utf8'));
  } catch (e) {
    return { schema: null, run_id: null, unreadable: e.message };
  }
}

/** A run named by id (under the run root) or by directory. */
function resolveRun(arg, runRoot) {
  const candidates = [isAbsolute(arg) ? arg : resolve(process.cwd(), arg), join(runRoot, arg)];
  const dir = candidates.find((c) => existsSync(join(c, 'manifest.json')));
  if (!dir) die(`no coverage run at ${candidates.join(' or ')}`);
  const real = realpathSync(dir);
  return { dir: real, manifest: readManifest(real) };
}

/** Every run directory under the run root. */
function allRuns(runRoot) {
  if (!existsSync(runRoot)) die(`no coverage runs under ${runRoot} (take one: node scripts/coverage-runner/run.mjs)`);
  return readdirSync(runRoot, { withFileTypes: true })
    .filter((d) => d.isDirectory() && existsSync(join(runRoot, d.name, 'manifest.json')))
    .map((d) => {
      const dir = join(runRoot, d.name);
      return { dir, manifest: readManifest(dir) };
    });
}

/** The staged tree, read from git: its files, a file's text, and a scan of many files. */
function treeReader(tree) {
  const files = git(['ls-tree', '-r', '--name-only', '-z', tree]).split('\0').filter(Boolean);
  return {
    files,
    read: (path) => {
      const r = spawnSync('git', ['cat-file', 'blob', `${tree}:${path}`], { cwd: ROOT, encoding: 'utf8', maxBuffer: 1 << 28 });
      return r.status === 0 ? r.stdout : null;
    },
    scan: (paths, attributes) => catFileScan(tree, paths, attributes),
  };
}

/** A source file's line count and the exclusion attributes it applies. */
function scanSource(buf, attributes) {
  return { lines: countLines(buf), attributes: attributeUses(buf.toString('utf8'), attributes) };
}

/** {@link scanSource} of many blobs of one tree, in one git process. */
function catFileScan(tree, paths, attributes) {
  const counts = new Map();
  if (paths.length === 0) return counts;
  const out = git(['cat-file', '--batch'], { input: paths.map((p) => `${tree}:${p}`).join('\n') + '\n', encoding: 'buffer' });
  let pos = 0;
  for (const p of paths) {
    const nl = out.indexOf(10, pos);
    const header = out.subarray(pos, nl).toString('utf8');
    const m = header.match(/^\S+ blob (\d+)$/);
    if (!m) die(`git cat-file could not read ${tree}:${p} (${header})`);
    const size = Number(m[1]);
    counts.set(p, scanSource(out.subarray(nl + 1, nl + 1 + size), attributes));
    pos = nl + 1 + size + 1;
  }
  return counts;
}

function sha256File(path) {
  return createHash('sha256').update(readFileSync(path)).digest('hex');
}

function runRecord(m, supplies, stagedAlone) {
  const tool = m.toolchain?.coverage_tool ?? {};
  return {
    RunId: m.run_id,
    Status: m.status,
    StartedAt: m.started_at,
    FinishedAt: m.finished_at ?? '',
    ScopeKind: m.scope?.kind ?? '',
    Tree: m.repo?.tree ?? '',
    CommitSha: m.repo?.commit ?? '',
    Branch: m.repo?.branch ?? '',
    Dirty: !!m.repo?.dirty,
    Configuration: m.invocation?.configuration ?? '',
    Build: m.invocation?.build ?? '',
    CoverageTool: tool.name ?? '',
    CoverageToolVersion: [tool.version ?? []].flat().join(','),
    Instrumentation: tool.instrumentation ?? '',
    BuildId: buildId(m),
    DotnetSdk: m.toolchain?.dotnet_sdk ?? '',
    Filtered: !!m.invocation?.filtered,
    Filter: m.invocation?.filter ?? '',
    ProjectSelection: m.invocation?.selection?.projects ?? '',
    ExampleSelection: m.invocation?.selection?.examples ?? '',
    CompleteLibrarySet: !!m.scope?.complete_library_set,
    CompleteExampleSet: !!m.scope?.complete_example_set,
    ExpectedLibraryProjects: m.scope?.expected_library_projects ?? [],
    UnselectedLibraryProjects: m.scope?.unselected_library_projects ?? [],
    SelectedExamples: m.scope?.selected_examples ?? [],
    EmptyReportsAccepted: m.summary?.empty_reports_accepted ?? [],
    RunSettingsSha256: m.runsettings?.sha256 ?? '',
    GatedTiers: Object.entries(m.environment?.gated_tiers ?? {}).map(([name, t]) => ({
      Name: name,
      Active: !!t.active,
    })),
    Supplies: supplies,
    StagedAlone: stagedAlone,
  };
}

function entryRow(m, r, staged) {
  const t = r.target;
  const c = r.coverage;
  const by = r.tests?.by_outcome ?? {};
  const failed = (by.Failed ?? 0) + (by.Error ?? 0) + (by.Timeout ?? 0) + (by.Aborted ?? 0);
  const passed = by.Passed ?? 0;
  const results = r.tests?.results ?? 0;
  const failure = staged.failure;
  return {
    RunId: m.run_id,
    RunStartedAt: m.started_at,
    RunScope: m.scope?.kind ?? '',
    CommitSha: m.repo?.commit ?? '',
    Tree: m.repo?.tree ?? '',
    StagedTree: staged.tree,
    DroppedFiles: staged.dropped.length,
    DroppedPaths: staged.dropped.join(';'),
    Stale: staged.stale.length > 0,
    StaleReason: staged.stale,
    BuildId: buildId(m),
    StagedBuildId: staged.buildId,
    Kind: r.kind,
    Name: r.name,
    Csproj: r.csproj ?? '',
    ProjectType: staged.projectType,
    Status: r.status,
    Errors: (r.errors ?? []).map((e) => e.code).join(';'),
    Warnings: (r.warnings ?? []).map((w) => w.code).join(';'),
    Filtered: !!r.filter,
    Filter: r.filter ?? '',
    NewerFailureRunId: failure ? failure.run.manifest.run_id : '',
    NewerFailure: failure ? (failure.result.errors ?? []).map((e) => e.code).join(';') || failure.result.status : '',
    TargetAssembly: t?.assembly ?? '',
    TargetProject: t?.project ?? '',
    TargetHasCode: !!t?.has_code,
    TargetLinesValid: t?.lines_valid ?? 0,
    TargetLinesCovered: t?.lines_covered ?? 0,
    TargetState: r.kind === 'example' ? 'example' : !t ? 'no-mirror-target' : !t.has_code ? 'target-has-no-code' : 'measured',
    ProfilerInitialized: r.collector?.profiler_initialized === true,
    EmptyReportAccepted: emptyAccepted(r),
    XmlFile: staged.xmlFile,
    XmlSha256: c?.sha256 ?? '',
    LinesValid: c?.lines_valid ?? 0,
    LinesCovered: c?.lines_covered ?? 0,
    BranchesValid: c?.branches_valid ?? 0,
    BranchesCovered: c?.branches_covered ?? 0,
    SourceDir: sourceDir(r),
    TestsPassed: passed,
    TestsFailed: failed,
    TestsNotRun: Math.max(0, results - passed - failed),
    NotRunReasons: Object.entries(r.tests?.not_passed_reasons ?? {})
      .map(([k, v]) => `${k} (x${v})`)
      .join(' | '),
    DurationS: r.duration_s ?? 0,
  };
}

function sourceDir(r) {
  const s = r.coverage?.sources_repo_relative ?? [];
  return s.length === 1 ? s[0] : s.join(';');
}

/** Whether the runner accepted this entry's empty report (its target has no code). */
function emptyAccepted(r) {
  return (r.warnings ?? []).some((w) => w.code === 'empty-report-accepted');
}

const startedMs = (run) => Date.parse(run.manifest.started_at);

function main() {
  const opts = parseArgs(process.argv.slice(2));

  // ── Which runs, and which entry each supplies ─────────────────────────────
  let mode;
  let candidates;
  let failures = new Map();
  let ignored = [];
  if (opts.run) {
    mode = 'single-run';
    const run = resolveRun(opts.run, opts.runRoot);
    const problems = runProblems(run.manifest);
    if (problems.length > 0) die(problems);
    candidates = new Map((run.manifest.results ?? []).map((result) => [entryKey(result), [{ run, result }]]));
  } else {
    mode = 'overlay';
    ({ candidates, failures, ignored } = overlaySelection(allRuns(opts.runRoot)));
    if (candidates.size === 0) {
      die(
        [`no finished run under ${relative(ROOT, opts.runRoot) || opts.runRoot} has a passing entry`]
          .concat(ignored.map((i) => `${i.RunId}: ${i.Reason}`))
      );
    }
  }

  // ── The staged tree ───────────────────────────────────────────────────────
  const stagedAt = new Date().toISOString();
  const stagedTree = snapshotTree(ROOT);
  const head = spawnSync('git', ['rev-parse', '--verify', '--quiet', 'HEAD'], { cwd: ROOT, encoding: 'utf8' }).stdout.trim();
  const headTree = head ? git(['rev-parse', `${head}^{tree}`]).trim() : '';
  const branch = spawnSync('git', ['rev-parse', '--abbrev-ref', 'HEAD'], { cwd: ROOT, encoding: 'utf8' }).stdout.trim();
  const tree = treeReader(stagedTree);

  // ── Projects, from the solution and the csproj files ─────────────────────
  const slnx = tree.read('Flowthru.slnx');
  if (!slnx) die(`Flowthru.slnx is missing from the working tree`);
  const slnxPaths = [...slnx.matchAll(/<Project\s+Path="([^"]+\.csproj)"/g)].map((x) => x[1].replaceAll('\\', '/'));
  const exampleCsprojs = tree.files.filter(
    (f) => f.startsWith('examples/') && f.endsWith('.csproj') && !/\/(bin|obj|item-templates)\//.test(f)
  );
  const csprojText = new Map();
  const readCsproj = (p) => {
    if (!csprojText.has(p)) csprojText.set(p, tree.read(p));
    return csprojText.get(p);
  };
  const isExe = (p) => /<OutputType>Exe<\/OutputType>/.test(readCsproj(p) ?? '');
  const csFiles = tree.files.filter((f) => f.endsWith('.cs') && !/\/(bin|obj)\//.test(f));
  const projects = projectManifest({
    slnxPaths,
    exampleExes: exampleCsprojs.filter(isExe),
    exampleOther: exampleCsprojs.filter((p) => !isExe(p)),
    readCsproj,
    hasCode: (dir) => csFiles.some((f) => f.startsWith(dir)),
  });
  const libraries = projects.filter((p) => p.ProjectType === 'Library');
  const typeOf = new Map(projects.map((p) => [p.AssemblyName, p.ProjectType]));

  // ── Each entry: verify its report, then judge it fresh or stale ──────────
  const stage = `${opts.dest}.tmp-${process.pid}`;
  rmSync(stage, { recursive: true, force: true });
  mkdirSync(join(stage, 'coverage'), { recursive: true });

  const changedByTree = new Map();
  const changedSince = (from) => {
    if (!from || !objectExists(ROOT, from)) return null;
    if (!changedByTree.has(from)) changedByTree.set(from, changedFiles(ROOT, from, stagedTree));
    return changedByTree.get(from);
  };
  const blobsByTree = new Map();
  const blobsOf = (t) => {
    if (!blobsByTree.has(t)) {
      const blobs = new Map();
      for (const line of git(['ls-tree', '-r', '-z', t]).split('\0')) {
        const m = line.match(/^\d+ blob (\w+)\t(.*)$/s);
        if (m) blobs.set(m[2], m[1]);
      }
      blobsByTree.set(t, blobs);
    }
    return blobsByTree.get(t);
  };

  // The projects a csproj references, as the staged tree has it.
  const refsByCsproj = new Map();
  const refsOf = (csproj) => {
    if (!refsByCsproj.has(csproj)) refsByCsproj.set(csproj, projectReferences(tree.read(csproj), csproj));
    return refsByCsproj.get(csproj);
  };

  // Judge a passing result against the staged tree: which of the files it
  // measured changed since its run (dropped from its facts), and whether a
  // change to its tests, settings or build invalidates it whole.
  const judge = ({ run, result: r }) => {
    const from = emptyAccepted(r) ? null : join(run.dir, r.coverage?.xml ?? '<no report>');
    const xml = from && existsSync(from) ? readFileSync(from, 'utf8') : null;
    const source = sourceDir(r).includes(';') ? '' : sourceDir(r);
    const lines = new Map([...(xml ? reportedLines(xml) : new Map())].map(([f, l]) => [source + f, l]));
    const covered = new Set(lines.keys());
    const buildDirs = [
      ...new Set(
        [...covered]
          .map((f) => ownerOf(f, libraries)?.ProjectDir)
          .concat(r.target?.project ? [r.target.project.slice(0, r.target.project.lastIndexOf('/') + 1)] : [])
          .filter(Boolean)
      ),
    ];
    const { whole, dropped } = judgeEntry(changedSince(run.manifest.repo?.tree), {
      covered,
      tests: testDirs(r, refsOf),
      buildDirs,
      settings: run.manifest.runsettings?.path ?? 'coverage.runsettings',
    });
    return { from, xml, lines, whole, dropped };
  };

  const chosen = [...candidates.values()]
    .map((list) => pickCandidate(list, judge))
    .sort((a, b) => (a.result.kind + a.result.name).localeCompare(b.result.kind + b.result.name));

  const problems = [];
  const judged = [];
  for (const j of chosen) {
    const { run, result: r, from, xml } = j;
    if (from) {
      if (!xml) {
        problems.push(`${r.name}: ${from} is missing`);
        continue;
      }
      const sha = sha256File(from);
      if (sha !== r.coverage.sha256) {
        problems.push(`${r.name}: ${from} changed after the run (sha256 ${sha}, manifest says ${r.coverage.sha256})`);
        continue;
      }
      const totals = reportTotals(xml);
      for (const k of ['lines_valid', 'lines_covered', 'branches_valid', 'branches_covered']) {
        if (totals[k] !== (r.coverage[k] ?? null))
          problems.push(`${r.name}: the report's ${k} is ${totals[k]}, the manifest says ${r.coverage[k]}`);
      }
    }
    judged.push({ ...j, r, sourceStale: staleReason(j.whole, run.manifest.repo?.tree) });
  }
  if (problems.length > 0) {
    rmSync(stage, { recursive: true, force: true });
    die(problems);
  }

  // The reference run: the newest run supplying an entry that is not wholly
  // stale by its source, else the newest supplying any. Its build
  // (configuration, tool and version, instrumentation, settings) is the staged
  // build; an entry measured with another is wholly stale too, so every
  // counted entry shares it.
  const byNewest = (a, b) => startedMs(b.run) - startedMs(a.run) || (a.run.manifest.run_id < b.run.manifest.run_id ? 1 : -1);
  const reference = ([...judged].filter((j) => !j.sourceStale).sort(byNewest)[0] ?? [...judged].sort(byNewest)[0]).run;
  const staged = { tree: stagedTree, buildId: buildId(reference.manifest) };
  for (const j of judged) j.stale = [j.sourceStale, buildMismatch(j.run.manifest, reference.manifest)].filter(Boolean).join('; ');

  const entries = [];
  const packages = [];
  const entryFiles = [];
  const reported = new Map(); // repo path -> highest instrumented line any counted fact has in it
  const stagedBlobs = blobsOf(stagedTree);
  for (const j of judged) {
    const { run, r } = j;
    const fresh = !j.stale;
    let xmlFile = '';
    if (fresh && j.from) {
      xmlFile = `${r.name}.xml`;
      copyFileSync(j.from, join(stage, 'coverage', xmlFile));
      const runBlobs = blobsOf(run.manifest.repo.tree);
      const dropped = new Set(j.dropped);
      for (const [repoPath, lines] of [...j.lines].sort(([a], [b]) => a.localeCompare(b))) {
        entryFiles.push({
          Entry: r.name,
          RunId: run.manifest.run_id,
          RepoPath: repoPath,
          EntryBlob: runBlobs.get(repoPath) ?? '',
          StagedBlob: stagedBlobs.get(repoPath) ?? '',
          Dropped: dropped.has(repoPath),
          InstrumentedLines: lines.size,
          LinesDigest: linesDigest(lines),
          ReferenceLinesDigest: '',
          started: startedMs(run),
        });
        if (!dropped.has(repoPath)) reported.set(repoPath, Math.max(reported.get(repoPath) ?? 0, ...lines));
      }
      for (const p of r.coverage.packages ?? []) {
        packages.push({
          RunId: run.manifest.run_id,
          Entry: r.name,
          Package: p.name,
          IsTarget: !!p.is_target,
          ZeroHit: !!p.zero_hit,
          LinesValid: p.lines_valid,
          LinesCovered: p.lines_covered,
          Files: p.files,
          Classes: p.classes,
        });
      }
    }
    entries.push(
      entryRow(run.manifest, r, {
        ...staged,
        dropped: j.stale ? [] : j.dropped,
        stale: j.stale,
        xmlFile,
        projectType: typeOf.get(r.name) ?? '',
        failure: failures.get(entryKey(r)),
      })
    );
  }

  // Each file's instrumented lines in the newest entry that counts it: one
  // build instruments a file one way, so every counted row must match.
  const referenceDigest = new Map();
  for (const f of [...entryFiles].filter((f) => !f.Dropped).sort((a, b) => b.started - a.started || a.Entry.localeCompare(b.Entry))) {
    if (!referenceDigest.has(f.RepoPath)) referenceDigest.set(f.RepoPath, f.LinesDigest);
  }
  for (const f of entryFiles) f.ReferenceLinesDigest = referenceDigest.get(f.RepoPath) ?? '';

  // ── Runs: every run that supplies an entry ────────────────────────────────
  const supplies = new Map();
  for (const { run } of chosen) supplies.set(run, (supplies.get(run) ?? 0) + 1);
  const runs = [...supplies.entries()]
    .sort(([a], [b]) => startedMs(b) - startedMs(a) || (a.manifest.run_id < b.manifest.run_id ? 1 : -1))
    .map(([run, n]) => runRecord(run.manifest, n, mode === 'single-run'));

  // ── Projects: what had to be measured, and was ────────────────────────────
  const skips = declaredSkips();
  const measuredKeys = new Set(chosen.map(({ result }) => entryKey(result)));
  const keyOf = (p) => `${p.ProjectType === 'Example' ? 'example' : 'project'}:${p.AssemblyName}`;
  const projectRows = projects.map((p) => {
    const expected =
      (p.InSolution && (p.ProjectType === 'LibraryTest' || p.ProjectType === 'IntegrationTest')) || p.ProjectType === 'Example';
    const measured = measuredKeys.has(keyOf(p));
    const skip = skips[p.AssemblyName] ?? '';
    let noData = '';
    if (mode === 'overlay' && expected && !measured && !skip) {
      const f = failures.get(keyOf(p));
      noData = f
        ? `no passing run: its latest attempt, run ${f.run.manifest.run_id}, failed (${(f.result.errors ?? []).map((e) => e.code).join(', ') || f.result.status})`
        : 'no run measured it';
    }
    return {
      ...p,
      CoverageExpected: expected,
      Measured: measured,
      DeclaredSkip: skip,
      StagedMode: mode,
      NoDataReason: noData,
    };
  });
  const dependents = libraryDependents(libraries, refsOf);
  for (const row of projectRows) row.LibraryDependents = dependents.get(row.AssemblyName) ?? 0;
  const unknownSkips = Object.keys(skips).filter((name) => !typeOf.has(name)).sort();

  // ── Source inventory of the staged tree ──────────────────────────────────
  const rs = reference.manifest.runsettings ?? {};
  const srcFiles = csFiles.filter((f) => f.startsWith('src/')).sort();
  let attributes;
  try {
    attributes = attributeNames(rs.attribute_exclude);
  } catch (e) {
    rmSync(stage, { recursive: true, force: true });
    die(e.message);
  }
  const scans = tree.scan(srcFiles, attributes);
  const patterns = sourcePatterns(rs.source_exclude);
  const inSource = new Set(srcFiles);
  const fileRow = (repoPath, scan) => {
    const owner = ownerOf(repoPath, libraries);
    return {
      AssemblyName: owner?.AssemblyName ?? '',
      RelativePath: owner ? repoPath.slice(owner.ProjectDir.length) : repoPath,
      TotalLines: scan?.lines ?? 0,
      RepoPath: repoPath,
      ExcludedByFile: excludedBy(join(ROOT, repoPath), patterns),
      ExcludeAttributes: scan?.attributes ?? '',
      InSource: !!scan,
      ReportedMaxLine: reported.get(repoPath) ?? 0,
    };
  };
  const inventory = [
    ...srcFiles.map((repoPath) => fileRow(repoPath, scans.get(repoPath))),
    ...[...reported.keys()].filter((p) => !inSource.has(p)).sort().map((p) => fileRow(p, null)),
  ];

  const singleRun = mode === 'single-run' ? reference.manifest : null;
  const record = {
    Schema: STAGED_SCHEMA,
    StagedAt: stagedAt,
    StagedId: stagedId({ mode, runId: singleRun?.run_id, stagedAt, tree: stagedTree }),
    Mode: mode,
    SingleRunScope: singleRun ? singleRun.scope?.kind ?? '' : '',
    StagedTree: stagedTree,
    CommitSha: head,
    Branch: branch,
    Dirty: stagedTree !== headTree,
    BuildId: staged.buildId,
    ReferenceRun: runRecord(reference.manifest, supplies.get(reference) ?? 0, mode === 'single-run'),
    ExamplesMeasured: entries.some((e) => e.Kind === 'example' && !e.Stale),
    EmptyReportsAccepted: entries.filter((e) => e.EmptyReportAccepted).map((e) => e.Name),
    RunSettings: {
      Path: rs.path ?? '',
      Sha256: rs.sha256 ?? '',
      ModuleInclude: rs.module_include ?? [],
      ModuleExclude: rs.module_exclude ?? [],
      AttributeExclude: rs.attribute_exclude ?? [],
      SourceExclude: rs.source_exclude ?? [],
      MergeDefaults: Object.entries(rs.merge_defaults ?? {})
        .map(([k, v]) => `${k}=${v}`)
        .join('; '),
      SkipAutoProperties: rs.skip_auto_properties === true,
      DynamicManagedInstrumentation: rs.dynamic_managed_instrumentation === true,
      StaticManagedInstrumentation: rs.static_managed_instrumentation !== false,
      CollectFromChildProcesses: rs.collect_from_child_processes !== false,
    },
    IgnoredRuns: ignored,
    UnknownDeclaredSkips: unknownSkips,
  };

  writeFileSync(join(stage, 'staged.json'), JSON.stringify(record, null, 2) + '\n');
  writeFileSync(join(stage, 'runs.json'), JSON.stringify(runs, null, 2) + '\n');
  writeFileSync(join(stage, 'entries.csv'), toCsv(entries));
  writeFileSync(join(stage, 'entry_files.csv'), toCsv(entryFiles, ENTRY_FILE_COLUMNS));
  writeFileSync(join(stage, 'packages.csv'), toCsv(packages, PACKAGE_COLUMNS));
  writeFileSync(join(stage, 'projects.csv'), toCsv(projectRows));
  writeFileSync(join(stage, 'src_inventory.csv'), toCsv(inventory));

  // ── Swap the staged directory in whole ───────────────────────────────────
  if (existsSync(opts.dest)) {
    const ours = existsSync(join(opts.dest, 'staged.json')) || readdirSync(opts.dest).length === 0;
    if (!ours || !statSync(opts.dest).isDirectory()) {
      rmSync(stage, { recursive: true, force: true });
      die(`${opts.dest} exists and is not a staged run (no staged.json); refusing to replace it`);
    }
    const old = `${opts.dest}.old-${process.pid}`;
    renameSync(opts.dest, old);
    renameSync(stage, opts.dest);
    rmSync(old, { recursive: true, force: true });
  } else {
    mkdirSync(dirname(opts.dest), { recursive: true });
    renameSync(stage, opts.dest);
  }

  const rel = (p) => (relative(ROOT, p).startsWith('..') ? p : relative(ROOT, p) || '.');
  const stale = entries.filter((e) => e.Stale);
  const partly = entries.filter((e) => e.DroppedFiles > 0);
  const droppedPaths = new Set(partly.flatMap((e) => e.DroppedPaths.split(';')));
  const noData = projectRows.filter((p) => p.NoDataReason);
  const newerFailed = entries.filter((e) => e.NewerFailureRunId);
  const filtered = entries.filter((e) => e.Filtered);
  process.stdout.write(
    [
      `staged ${rel(opts.dest)}`,
      `  mode          ${mode === 'overlay' ? `overlay of ${runs.length} run(s)` : `single run ${singleRun.run_id}`}`,
      `  staged tree   ${stagedTree}${record.Dirty ? ` (uncommitted changes on top of ${head.slice(0, 8)})` : ` (${head.slice(0, 8)})`}`,
      `  entries       ${entries.length} (${entries.length - stale.length - partly.length} fresh, ${partly.length} partly stale, ${stale.length} stale)`,
      ...(stale.length ? [`  stale         ${stale.map((e) => `${e.Name} (${e.StaleReason})`).join('; ')}`] : []),
      ...(partly.length
        ? [`  partly stale  ${partly.length} entries lost ${partly.reduce((n, e) => n + e.DroppedFiles, 0)} changed file(s): ${[...droppedPaths].sort().join(', ')}`]
        : []),
      ...(noData.length ? [`  no data       ${noData.map((p) => p.AssemblyName).join(', ')}`] : []),
      ...(newerFailed.length ? [`  newer failure ${newerFailed.map((e) => `${e.Name} (${e.NewerFailureRunId})`).join(', ')}`] : []),
      ...(filtered.length ? [`  filtered      ${filtered.map((e) => `${e.Name} (${e.Filter})`).join(', ')}`] : []),
      ...(ignored.length ? [`  ignored runs  ${ignored.length} (listed in staged.json)`] : []),
      `  projects      ${projects.length} (${libraries.length} libraries)`,
      `  src files     ${srcFiles.length}`,
      `  empty reports ${record.EmptyReportsAccepted.join(', ') || 'none'} (accepted: target has no code)`,
      '',
    ].join('\n')
  );
}

const ENTRY_FILE_COLUMNS = [
  'Entry', 'RunId', 'RepoPath', 'EntryBlob', 'StagedBlob', 'Dropped', 'InstrumentedLines', 'LinesDigest', 'ReferenceLinesDigest',
];
const PACKAGE_COLUMNS = ['RunId', 'Entry', 'Package', 'IsTarget', 'ZeroHit', 'LinesValid', 'LinesCovered', 'Files', 'Classes'];

main();
