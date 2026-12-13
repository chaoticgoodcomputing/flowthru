#!/usr/bin/env node
/**
 * Stage ONE declared coverage run as FlowthruCoverage's raw inputs.
 *
 * Reads a run directory written by scripts/coverage-runner/run.mjs through its
 * manifest.json. It never globs for coverage XMLs, never picks by modification
 * time, and never falls back to older data: a run it can't use is refused with
 * the reasons, and nothing is staged.
 *
 * Usage (from anywhere in the repo):
 *   node examples/advanced/FlowthruCoverage/scripts/stage-coverage.mjs [options]
 *
 *   --run <id|dir>            the library run (default: dist/coverage/last-run)
 *   --examples-run <id|dir>   a separate examples run to pair with it, or "none".
 *                             By default the library run's own example entries
 *                             are staged (a run made with --examples all); if it
 *                             has none, no integration data is staged and the
 *                             staged record says so.
 *   --dest <dir>              where to stage (default: the example's
 *                             Data/_01_Raw/Staged). Replaced as a whole; nothing
 *                             outside it is touched.
 *
 * A run is refused unless it passed, finished, was not filtered, and (for the
 * library run) measured the complete library test set. An examples run is
 * refused unless it shares the library run's commit, working-tree state,
 * configuration, collector and coverage settings. The same rules are checked
 * again inside the flow, at pre-flight, on what was staged.
 *
 * What is staged (see the example's README):
 *   staged.json        the run record: run ids, commit, tree state, runsettings
 *   entries.csv        one row per measured test project or example
 *   packages.csv       one row per (entry, instrumented assembly)
 *   projects.csv       the solution's projects, from Flowthru.slnx and csproj files
 *   src_inventory.csv  every src/**.cs file at the measured commit, with its owner
 *   coverage/<Name>.xml  each entry's Cobertura report, byte-identical to the run's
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
import {
  STAGED_SCHEMA,
  attributeNames,
  attributeUses,
  countLines,
  excludedBy,
  globToRegExp,
  libraryRunProblems,
  ownerOf,
  pairingProblems,
  projectManifest,
  runProblems,
  toCsv,
  treeMode,
} from './stage-lib.mjs';

const HERE = dirname(fileURLToPath(import.meta.url));
const EXAMPLE_DIR = resolve(HERE, '..');
const ROOT = resolve(EXAMPLE_DIR, '../../..');
const DEFAULT_DEST = join(EXAMPLE_DIR, 'Data', '_01_Raw', 'Staged');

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
  const opts = { run: null, examplesRun: null, dest: DEFAULT_DEST };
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
      case '--examples-run': opts.examplesRun = take(); break;
      case '--dest': opts.dest = resolve(take()); break;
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

/** A run named by id (under dist/coverage/runs) or by directory. */
function resolveRun(arg) {
  const candidates = arg
    ? [isAbsolute(arg) ? arg : resolve(process.cwd(), arg), join(ROOT, 'dist', 'coverage', 'runs', arg)]
    : [join(ROOT, 'dist', 'coverage', 'last-run')];
  const dir = candidates.find((c) => existsSync(join(c, 'manifest.json')));
  if (!dir) die(`no coverage run at ${candidates.join(' or ')} (run: nx run tests:test:coverage)`);
  const real = realpathSync(dir);
  return { dir: real, manifest: JSON.parse(readFileSync(join(real, 'manifest.json'), 'utf8')) };
}

/** The same working-tree digest the coverage runner records as repo.diff_sha256. */
function currentDiffSha() {
  const porcelain = git(['status', '--porcelain=v1', '--untracked-files=all']);
  if (!porcelain.trim()) return null;
  const h = createHash('sha256');
  h.update(git(['diff', 'HEAD', '--binary'], { encoding: 'buffer' }));
  for (const f of git(['ls-files', '--others', '--exclude-standard', '-z']).split('\0').filter(Boolean).sort()) {
    h.update(`\0untracked\0${f}\0`);
    try {
      h.update(readFileSync(join(ROOT, f)));
    } catch {
      h.update('<unreadable>');
    }
  }
  return h.digest('hex');
}

/**
 * The measured source tree: the run's commit read from git, or the working
 * tree when the run measured uncommitted source (and only while the
 * working tree is still exactly what it measured).
 */
function measuredTree(manifest) {
  const mode = treeMode(manifest);
  const commit = manifest.repo.commit;
  if (mode === 'commit') {
    const files = git(['ls-tree', '-r', '--name-only', '-z', commit]).split('\0').filter(Boolean);
    return {
      mode,
      files,
      read: (path) => {
        const r = spawnSync('git', ['show', `${commit}:${path}`], { cwd: ROOT, encoding: 'utf8', maxBuffer: 1 << 28 });
        return r.status === 0 ? r.stdout : null;
      },
      scan: (paths, attributes) => catFileScan(commit, paths, attributes),
    };
  }
  const head = git(['rev-parse', 'HEAD']).trim();
  const diff = currentDiffSha();
  if (head !== commit || diff !== (manifest.repo.diff_sha256 ?? null)) {
    die(
      `run ${manifest.run_id} measured uncommitted changes to src/ or the solution, and ` +
        `the working tree no longer matches them (HEAD ${head.slice(0, 8)} vs ` +
        `${commit.slice(0, 8)}, diff ${diff ?? 'clean'} vs ${manifest.repo.diff_sha256}). Paths and line ` +
        `numbers can't be verified against source that is gone; re-run coverage.`
    );
  }
  const files = git(['ls-files', '--cached', '--others', '--exclude-standard', '-z'])
    .split('\0')
    .filter((f) => f && existsSync(join(ROOT, f)));
  return {
    mode,
    files,
    read: (path) => (existsSync(join(ROOT, path)) ? readFileSync(join(ROOT, path), 'utf8') : null),
    scan: (paths, attributes) =>
      new Map(paths.map((p) => [p, scanSource(readFileSync(join(ROOT, p)), attributes)])),
  };
}

/** A source file's line count and the exclusion attributes it applies. */
function scanSource(buf, attributes) {
  return { lines: countLines(buf), attributes: attributeUses(buf.toString('utf8'), attributes) };
}

/** {@link scanSource} of many blobs at one commit, in one git process. */
function catFileScan(commit, paths, attributes) {
  const out = git(['cat-file', '--batch'], { input: paths.map((p) => `${commit}:${p}`).join('\n') + '\n', encoding: 'buffer' });
  const counts = new Map();
  let pos = 0;
  for (const p of paths) {
    const nl = out.indexOf(10, pos);
    const header = out.subarray(pos, nl).toString('utf8');
    const m = header.match(/^\S+ blob (\d+)$/);
    if (!m) die(`git cat-file could not read ${commit}:${p} (${header})`);
    const size = Number(m[1]);
    counts.set(p, scanSource(out.subarray(nl + 1, nl + 1 + size), attributes));
    pos = nl + 1 + size + 1;
  }
  return counts;
}

function sha256File(path) {
  return createHash('sha256').update(readFileSync(path)).digest('hex');
}

function runRecord(m) {
  return {
    RunId: m.run_id,
    Status: m.status,
    StartedAt: m.started_at,
    FinishedAt: m.finished_at ?? '',
    CommitSha: m.repo.commit,
    Branch: m.repo.branch ?? '',
    Dirty: !!m.repo.dirty,
    DiffSha256: m.repo.diff_sha256 ?? '',
    Configuration: m.invocation?.configuration ?? '',
    Build: m.invocation?.build ?? '',
    CoverletCollector: [m.toolchain?.coverlet_collector ?? []].flat().join(','),
    DotnetSdk: m.toolchain?.dotnet_sdk ?? '',
    Filtered: !!m.invocation?.filtered,
    Filter: m.invocation?.filter ?? '',
    ProjectSelection: m.invocation?.selection?.projects ?? '',
    ExampleSelection: m.invocation?.selection?.examples ?? '',
    CompleteLibrarySet: !!m.scope?.complete_library_set,
    ExpectedLibraryProjects: m.scope?.expected_library_projects ?? [],
    UnselectedLibraryProjects: m.scope?.unselected_library_projects ?? [],
    SelectedExamples: m.scope?.selected_examples ?? [],
    RunSettingsSha256: m.runsettings?.sha256 ?? '',
    GatedTiers: Object.entries(m.environment?.gated_tiers ?? {}).map(([name, t]) => ({
      Name: name,
      Active: !!t.active,
    })),
  };
}

function entryRow(m, r, xmlFile) {
  const t = r.target;
  const c = r.coverage;
  const by = r.tests?.by_outcome ?? {};
  const failed = (by.Failed ?? 0) + (by.Error ?? 0) + (by.Timeout ?? 0) + (by.Aborted ?? 0);
  const passed = by.Passed ?? 0;
  const results = r.tests?.results ?? 0;
  return {
    RunId: m.run_id,
    CommitSha: m.repo.commit,
    Kind: r.kind,
    Name: r.name,
    Csproj: r.csproj ?? '',
    Status: r.status,
    Errors: (r.errors ?? []).map((e) => e.code).join(';'),
    Warnings: (r.warnings ?? []).map((w) => w.code).join(';'),
    Filtered: !!r.filter,
    TargetAssembly: t?.assembly ?? '',
    TargetProject: t?.project ?? '',
    TargetHasCode: !!t?.has_code,
    TargetLinesValid: t?.lines_valid ?? 0,
    TargetLinesCovered: t?.lines_covered ?? 0,
    TargetState: r.kind === 'example' ? 'example' : !t ? 'no-mirror-target' : !t.has_code ? 'target-has-no-code' : 'measured',
    XmlFile: xmlFile,
    XmlSha256: c?.sha256 ?? '',
    LinesValid: c?.lines_valid ?? 0,
    LinesCovered: c?.lines_covered ?? 0,
    BranchesValid: c?.branches_valid ?? 0,
    BranchesCovered: c?.branches_covered ?? 0,
    SourceDir: c?.sources_repo_relative?.length === 1 ? c.sources_repo_relative[0] : (c?.sources_repo_relative ?? []).join(';'),
    TestsPassed: passed,
    TestsFailed: failed,
    TestsNotRun: Math.max(0, results - passed - failed),
    NotRunReasons: Object.entries(r.tests?.not_passed_reasons ?? {})
      .map(([k, v]) => `${k} (x${v})`)
      .join(' | '),
    DurationS: r.duration_s ?? 0,
  };
}

function main() {
  const opts = parseArgs(process.argv.slice(2));
  const lib = resolveRun(opts.run);
  const problems = runProblems(lib.manifest, 'library run');
  if (problems.length === 0) problems.push(...libraryRunProblems(lib.manifest));

  // ── Examples: the library run's own, a paired run, or none ────────────────
  const libExamples = (lib.manifest.results ?? []).filter((r) => r.kind === 'example');
  let examples = { source: 'none', run: null, results: [] };
  if (opts.examplesRun === 'none') {
    examples = { source: 'none', run: null, results: [] };
  } else if (opts.examplesRun) {
    if (libExamples.length > 0) {
      problems.push(`library run ${lib.manifest.run_id} already contains examples; drop --examples-run or pass --examples-run none`);
    } else {
      const ex = resolveRun(opts.examplesRun);
      const exProblems = runProblems(ex.manifest, 'examples run');
      const exResults = (ex.manifest.results ?? []).filter((r) => r.kind === 'example');
      if (exResults.length === 0) exProblems.push(`examples run ${ex.manifest.run_id} has no example entries`);
      exProblems.push(...pairingProblems(lib.manifest, ex.manifest));
      problems.push(...exProblems);
      examples = { source: 'separate-run', run: ex, results: exResults };
    }
  } else if (libExamples.length > 0) {
    examples = { source: 'same-run', run: lib, results: libExamples };
  }
  if (problems.length > 0) die(problems);

  const m = lib.manifest;
  const tree = measuredTree(m);

  // ── Projects, from the solution and the csproj files ─────────────────────
  const slnx = tree.read('Flowthru.slnx');
  if (!slnx) die(`Flowthru.slnx is missing at ${m.repo.commit}`);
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

  // ── Source inventory at the measured tree ────────────────────────────────
  const srcFiles = csFiles.filter((f) => f.startsWith('src/')).sort();
  const scans = tree.scan(srcFiles, attributeNames(m.runsettings?.exclude_by_attribute));
  const globs = String(m.runsettings?.exclude_by_file ?? '')
    .split(',')
    .map((g) => g.trim())
    .filter(Boolean)
    .map((glob) => ({ glob, re: globToRegExp(glob) }));
  const inventory = srcFiles.map((repoPath) => {
    const owner = ownerOf(repoPath, libraries);
    return {
      AssemblyName: owner?.AssemblyName ?? '',
      RelativePath: owner ? repoPath.slice(owner.ProjectDir.length) : repoPath,
      TotalLines: scans.get(repoPath).lines,
      RepoPath: repoPath,
      ExcludedByFile: excludedBy(repoPath, globs),
      ExcludeAttributes: scans.get(repoPath).attributes,
    };
  });

  // ── Entries, packages and their XMLs ─────────────────────────────────────
  const stage = `${opts.dest}.tmp-${process.pid}`;
  rmSync(stage, { recursive: true, force: true });
  mkdirSync(join(stage, 'coverage'), { recursive: true });

  const chosen = [
    ...m.results.filter((r) => r.kind === 'project').map((r) => ({ run: lib, r })),
    ...examples.results.map((r) => ({ run: examples.run, r })),
  ];
  const entries = [];
  const packages = [];
  const copyProblems = [];
  for (const { run, r } of chosen) {
    const xmlFile = `${r.name}.xml`;
    const from = join(run.dir, r.coverage.xml);
    if (!existsSync(from)) {
      copyProblems.push(`${r.name}: ${from} is missing`);
      continue;
    }
    const sha = sha256File(from);
    if (sha !== r.coverage.sha256) {
      copyProblems.push(`${r.name}: ${from} changed after the run (sha256 ${sha}, manifest says ${r.coverage.sha256})`);
      continue;
    }
    copyFileSync(from, join(stage, 'coverage', xmlFile));
    entries.push(entryRow(run.manifest, r, xmlFile));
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
  if (copyProblems.length > 0) {
    rmSync(stage, { recursive: true, force: true });
    die(copyProblems);
  }

  const rs = m.runsettings ?? {};
  const record = {
    Schema: STAGED_SCHEMA,
    StagedAt: new Date().toISOString(),
    CommitSha: m.repo.commit,
    Dirty: !!m.repo.dirty,
    DiffSha256: m.repo.diff_sha256 ?? '',
    TreeMode: tree.mode,
    ExamplesSource: examples.source,
    LibraryRun: runRecord(m),
    ExamplesRun: examples.run ? runRecord(examples.run.manifest) : null,
    RunSettings: {
      Path: rs.path ?? '',
      Sha256: rs.sha256 ?? '',
      Include: rs.include ?? '',
      Exclude: rs.exclude ?? '',
      ExcludeByAttribute: rs.exclude_by_attribute ?? '',
      ExcludeByFile: rs.exclude_by_file ?? '',
      UseSourceLink: rs.use_source_link ?? '',
      SkipAutoProps: rs.skip_auto_props ?? '',
    },
  };

  writeFileSync(join(stage, 'staged.json'), JSON.stringify(record, null, 2) + '\n');
  writeFileSync(join(stage, 'entries.csv'), toCsv(entries));
  writeFileSync(join(stage, 'packages.csv'), toCsv(packages));
  writeFileSync(join(stage, 'projects.csv'), toCsv(projects));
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

  const rel = (p) => relative(ROOT, p) || '.';
  const ex = examples.results.length;
  process.stdout.write(
    [
      `staged ${rel(opts.dest)}`,
      `  library run   ${m.run_id} (${entries.length - ex} test projects)`,
      `  examples      ${examples.source === 'none' ? 'none: integration coverage is not measured' : `${examples.run.manifest.run_id} (${ex} examples, ${examples.source})`}`,
      `  commit        ${m.repo.commit}${m.repo.dirty ? ` + uncommitted changes (diff ${m.repo.diff_sha256.slice(0, 12)})` : ''}`,
      `  source tree   ${tree.mode === 'commit' ? 'read from the commit' : 'read from the working tree (matches the run)'}`,
      `  projects      ${projects.length} (${libraries.length} libraries)`,
      `  src files     ${inventory.length}`,
      '',
    ].join('\n')
  );
  if (m.repo.dirty) {
    process.stdout.write(`warning: the run measured a dirty tree; numbers describe uncommitted code\n`);
  }
}

main();
