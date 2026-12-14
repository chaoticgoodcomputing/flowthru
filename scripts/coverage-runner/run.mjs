#!/usr/bin/env node
/**
 * The coverage runner: the one way this repo collects coverage.
 *
 * Produces a declared, self-describing run under dist/coverage/runs/<run-id>/:
 *
 *   manifest.json             what ran, from which tree, with which settings, and
 *                             whether each result can be trusted (status per entry)
 *   build.log                 the build this run performed (unless --no-build)
 *   projects/<TestProject>/   one per library test project
 *     <TestProject>.trx       vstest TRX log
 *     coverage.cobertura.xml  the collector's report in the pipeline's shape
 *                             (scripts/coverage-runner/mscc.mjs)
 *     coverage.mscc.xml       the collector's report as written
 *     console.log             dotnet test stdout+stderr
 *   examples/<Example>/       one per example shard of Flowthru.Tests.Examples
 *     <Example>.trx, coverage.cobertura.xml, coverage.mscc.xml, console.log
 *
 * Coverage is Microsoft Code Coverage (the "Code Coverage" data collector of
 * the Microsoft.CodeCoverage package) with coverage.runsettings, in dynamic
 * mode only: the profiler instruments each assembly in memory as the test
 * process loads it, and nothing on disk is rewritten. So every test project
 * runs straight from its dist/ build output. One lock
 * (dist/coverage/.run.lock) is held from the build to the last test, so two
 * runners in one checkout never rebuild dist/ under each other; each entry
 * also hashes its test and target assemblies before and after it runs.
 *
 * Exit code is non-zero when any entry is not "ok" (tests failed, no XML,
 * lines-valid=0, the profiler never attached, zero hits on the project's own
 * target assembly, unresolvable source paths, ...). The manifest is written at
 * start with status "running" and rewritten at the end, so a killed run is
 * recognisable as unfinished.
 *
 * Usage:
 *   node scripts/coverage-runner/run.mjs [options]
 *
 *   --projects <sel>   default | affected | none | Name[,Name...]
 *                      default = every *.Tests project in Flowthru.slnx under
 *                      tests/core, tests/extensions, tests/misc.
 *                      affected = the default set intersected with
 *                      $NX_AFFECTED_PROJECTS (required).
 *   --examples <sel>   none (default) | all | affected | Name[,Name...]
 *   --filter <expr>    forwarded to every test project's dotnet test; the run is
 *                      marked filtered. Not with --examples: vstest refuses a
 *                      filter beside the named test each example runs
 *   --jobs <n>         concurrent dotnet test processes (default 4,
 *                      or $FLOWTHRU_COVERAGE_JOBS)
 *   --no-build         use existing outputs instead of building first
 *   --timeout-min <n>  per-project timeout (default 45)
 *   --run-root <dir>   default dist/coverage/runs
 *   --keep-days <n>    keep runs started in the last n days (default 7); older
 *                      runs are pruned unless one still supplies an entry's
 *                      newest passing result (overlay.mjs runsToKeep)
 *   --no-wait          exit 75 at once instead of waiting when another run
 *                      holds the lock
 *
 * Each run snapshots the working tree it measures as a git tree
 * (manifest repo.tree) and pins it under refs/worktree/flowthru/coverage/<run-id>,
 * so a report can name the exact source a run saw. Pruning drops the ref with
 * the run directory.
 */

import { spawn, execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import {
  closeSync,
  existsSync,
  mkdirSync,
  openSync,
  readdirSync,
  readFileSync,
  renameSync,
  rmSync,
  symlinkSync,
  unlinkSync,
  writeFileSync,
  writeSync,
} from 'node:fs';
import { cpus, hostname, platform, release } from 'node:os';
import { basename, dirname, join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import {
  exampleEntries,
  exampleExecutables,
  judge,
  optionProblem,
  libraryTestProjects,
  parseCobertura,
  parseTrx,
  resolveSourcePaths,
  slnxProjects,
} from './lib.mjs';
import { collectorMessages, normalizeMsccCobertura, readSettings, settingsProblems } from './mscc.mjs';
import { MANIFEST_SCHEMA, runsToKeep } from './overlay.mjs';
import { coverageRunRef, dropRef, keepTree, snapshotTree } from './snapshot.mjs';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const RUNSETTINGS = join(ROOT, 'coverage.runsettings');
const DEFAULT_RUN_ROOT = join(ROOT, 'dist', 'coverage', 'runs');
/** Exit code when --no-wait finds the run lock held. */
const EXIT_LOCK_HELD = 75;
const EXAMPLES_CSPROJ = 'tests/integration/Flowthru.Tests.Examples/Flowthru.Tests.Examples.csproj';

/** The coverage tool: Microsoft Code Coverage, resolved from each project's restore graph. */
const TOOL = {
  name: 'Microsoft Code Coverage',
  package: 'Microsoft.CodeCoverage',
  collectorDll: 'Microsoft.VisualStudio.TraceDataCollector.dll',
  collectArgs: ['--collect', 'Code Coverage'],
  isReport: (name) => name.endsWith('.cobertura.xml'),
};

/**
 * Gated test tiers: which environment a test needs before it runs instead of
 * reporting Inconclusive. Only presence is recorded, never values.
 */
const GATED_TIERS = {
  postgres: { requires: ['FLOWTHRU_PG_TEST_CONNSTRING'] },
  s3_live: {
    requires: ['FLOWTHRU_S3_TEST_BUCKET'],
    optional: ['FLOWTHRU_S3_TEST_SERVICE_URL', 'FLOWTHRU_S3_TEST_REGION'],
    credentials: [['AWS_ACCESS_KEY_ID', 'AWS_SECRET_ACCESS_KEY'], ['AWS_PROFILE']],
  },
  spark: { requires: ['SPARK_HOME'] },
};

// ── arguments ────────────────────────────────────────────────────────────────

function parseArgs(argv) {
  const opts = {
    projects: 'default',
    examples: 'none',
    filter: null,
    jobs: Number(process.env.FLOWTHRU_COVERAGE_JOBS ?? 4),
    build: true,
    timeoutMin: 45,
    runRoot: DEFAULT_RUN_ROOT,
    keepDays: 7,
    wait: true,
    configuration: 'Debug',
  };
  // Accept `--opt=value` (how nx forwards arguments) as well as `--opt value`.
  argv = argv.flatMap((a) => {
    const m = a.match(/^(--[a-z-]+)=(.*)$/s);
    return m ? [m[1], m[2]] : [a];
  });
  const take = (i) => {
    if (i + 1 >= argv.length) die(`missing value for ${argv[i]}`);
    return argv[i + 1];
  };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    switch (a) {
      case '--projects': opts.projects = take(i); i++; break;
      case '--examples': opts.examples = take(i); i++; break;
      case '--filter': opts.filter = take(i); i++; break;
      case '--jobs': opts.jobs = Number(take(i)); i++; break;
      case '--no-build': opts.build = false; break;
      case '--timeout-min': opts.timeoutMin = Number(take(i)); i++; break;
      case '--run-root': opts.runRoot = resolve(take(i)); i++; break;
      case '--keep-days': opts.keepDays = Number(take(i)); i++; break;
      case '--no-wait': opts.wait = false; break;
      case '-h':
      case '--help':
        process.stdout.write(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('*/')[0] + '*/\n');
        process.exit(0);
      default:
        die(`unknown argument ${a} (see --help)`);
    }
  }
  if (!Number.isInteger(opts.jobs) || opts.jobs < 1) die('--jobs must be a positive integer');
  if (!(opts.keepDays >= 0)) die('--keep-days must be a non-negative number');
  const problem = optionProblem(opts);
  if (problem) die(problem);
  // The examples' publish output lives under the run directory, and the
  // example tests find the repository by walking up from their own output
  // directory.
  if (relative(ROOT, opts.runRoot).startsWith('..')) die('--run-root must be inside the repository');
  return opts;
}

function die(msg) {
  process.stderr.write(`coverage: ${msg}\n`);
  process.exit(2);
}

// ── small utilities ──────────────────────────────────────────────────────────

const sha256 = (buf) => createHash('sha256').update(buf).digest('hex');
const now = () => new Date().toISOString();
const rel = (p) => relative(ROOT, p).split('\\').join('/');

function git(...args) {
  return execFileSync('git', args, { cwd: ROOT, encoding: 'utf8', maxBuffer: 1 << 30 });
}

function tryExec(cmd, args) {
  try {
    return execFileSync(cmd, args, { cwd: ROOT, encoding: 'utf8' }).trim();
  } catch {
    return null;
  }
}

function writeJsonAtomic(path, value) {
  const tmp = `${path}.tmp-${process.pid}`;
  writeFileSync(tmp, JSON.stringify(value, null, 2) + '\n');
  renameSync(tmp, path);
}

function onPath(cmd) {
  return (process.env.PATH ?? '').split(':').some((d) => d && existsSync(join(d, cmd)));
}

function run(cmd, args, { cwd = ROOT, logFile, timeoutMs } = {}) {
  return new Promise((resolvePromise) => {
    const fd = logFile ? openSync(logFile, 'a') : 'inherit';
    const child = spawn(cmd, args, {
      cwd,
      stdio: ['ignore', fd, fd],
      // Own process group, so a timeout or Ctrl-C kills vstest.console, the
      // testhost and the data collector too, not just the dotnet launcher.
      detached: true,
      env: { ...process.env, DOTNET_CLI_TELEMETRY_OPTOUT: '1', DOTNET_NOLOGO: '1' },
    });
    children.add(child);
    let timedOut = false;
    const timer = timeoutMs
      ? setTimeout(() => {
          timedOut = true;
          killTree(child);
        }, timeoutMs)
      : null;
    child.on('close', (code, signal) => {
      if (timer) clearTimeout(timer);
      children.delete(child);
      if (typeof fd === 'number') closeSync(fd);
      resolvePromise({ code: code ?? (signal ? 128 : 1), signal, timedOut });
    });
  });
}

const children = new Set();

function killTree(child) {
  try {
    process.kill(-child.pid, 'SIGKILL');
  } catch {
    child.kill('SIGKILL');
  }
}

// ── repo state ───────────────────────────────────────────────────────────────

function repoState() {
  const commit = git('rev-parse', 'HEAD').trim();
  const branch = tryExec('git', ['rev-parse', '--abbrev-ref', 'HEAD']);
  const porcelain = git('status', '--porcelain=v1', '--untracked-files=all');
  const dirtyFiles = porcelain.split('\n').filter(Boolean).map((l) => l.slice(3));
  let diffSha = null;
  if (dirtyFiles.length > 0) {
    const h = createHash('sha256');
    h.update(git('diff', 'HEAD', '--binary'));
    for (const f of git('ls-files', '--others', '--exclude-standard', '-z').split('\0').filter(Boolean).sort()) {
      h.update(`\0untracked\0${f}\0`);
      try {
        h.update(readFileSync(join(ROOT, f)));
      } catch {
        h.update('<unreadable>');
      }
    }
    diffSha = h.digest('hex');
  }
  return {
    root: ROOT,
    commit,
    branch,
    dirty: dirtyFiles.length > 0,
    diff_sha256: diffSha,
    dirty_files: dirtyFiles.slice(0, 200),
    dirty_files_truncated: dirtyFiles.length > 200,
  };
}

function gatedTiers() {
  const has = (v) => !!(process.env[v] && process.env[v].trim());
  const out = {};
  for (const [name, t] of Object.entries(GATED_TIERS)) {
    const env = {};
    for (const v of [...t.requires, ...(t.optional ?? [])]) env[v] = has(v);
    let credentials = null;
    if (t.credentials) {
      credentials = t.credentials.some((group) => group.every(has));
      for (const v of t.credentials.flat()) env[v] = has(v);
    }
    out[name] = {
      active: t.requires.every(has) && (credentials ?? true),
      env_present: env,
      ...(t.credentials ? { credentials_present: credentials } : {}),
    };
  }
  // Testcontainers-backed tiers gate on the docker CLI being on PATH (the
  // TestCapabilities.Docker probe); the CLI being present says nothing about
  // whether a daemon answers, so record both facts.
  const dockerCli = onPath('docker');
  out.docker = {
    active: dockerCli,
    env_present: { DOCKER_HOST: has('DOCKER_HOST') },
    docker_cli_on_path: dockerCli,
    note: 'tests gate on the docker CLI being on PATH; a CLI without a reachable daemon makes Testcontainers tiers fail or go inconclusive',
  };
  return out;
}

// ── project discovery ────────────────────────────────────────────────────────

function discoverTestProjects() {
  return libraryTestProjects(readFileSync(join(ROOT, 'Flowthru.slnx'), 'utf8'));
}

function discoverExamples() {
  return exampleExecutables(ROOT);
}

function affectedSet() {
  const v = process.env.NX_AFFECTED_PROJECTS;
  if (v === undefined) die('"affected" selection needs $NX_AFFECTED_PROJECTS (space-separated nx project names)');
  return new Set(v.split(/\s+/).filter(Boolean));
}

function select(kind, sel, universe) {
  if (sel === 'none') return [];
  if (sel === 'default' || sel === 'all') return universe;
  if (sel === 'affected') {
    const a = affectedSet();
    return universe.filter((p) => a.has(p.name));
  }
  const names = sel.split(',').map((s) => s.trim()).filter(Boolean);
  const byName = new Map(universe.map((p) => [p.name, p]));
  return names.map((n) => {
    if (byName.has(n)) return byName.get(n);
    if (kind === 'project') {
      // Explicitly named projects outside the default set (e.g. Packaging).
      const extra = slnxProjects(readFileSync(join(ROOT, 'Flowthru.slnx'), 'utf8')).find(
        (p) => basename(p, '.csproj') === n
      );
      if (extra && extra !== EXAMPLES_CSPROJ) return { name: n, csproj: extra };
    }
    die(`unknown ${kind} "${n}"`);
  });
}

/** `tests/<domain>/<Lib>.Tests` mirrors `src/<domain>/<Lib>`. */
function mirrorTarget(csproj) {
  const m = csproj.match(/^tests\/([^/]+)\/(.+)\.Tests\/[^/]+\.csproj$/);
  if (!m) return null;
  const [, domain, lib] = m;
  const dir = `src/${domain}/${lib}`;
  if (!existsSync(join(ROOT, dir, `${lib}.csproj`))) return null;
  return { assembly: lib, project: `${dir}/${lib}.csproj`, hasCode: hasCsSources(join(ROOT, dir)) };
}

function hasCsSources(dir) {
  for (const e of readdirSync(dir, { withFileTypes: true })) {
    if (e.name === 'bin' || e.name === 'obj' || e.name.startsWith('.')) continue;
    const p = join(dir, e.name);
    if (e.isDirectory() ? hasCsSources(p) : e.name.endsWith('.cs')) return true;
  }
  return false;
}

function outputDir(csproj, configuration) {
  const projDir = dirname(csproj);
  const base = join(ROOT, 'dist', projDir, configuration);
  const name = basename(csproj, '.csproj');
  if (!existsSync(base)) return null;
  const tfms = readdirSync(base).filter((t) => existsSync(join(base, t, `${name}.dll`)));
  if (tfms.length !== 1) return null;
  return join(base, tfms[0]);
}

/** The collector's adapter directory and version, from the project's restore graph. */
function collectorFor(csproj) {
  const assets = join(ROOT, 'dist', 'intermediates', dirname(csproj), 'obj', 'project.assets.json');
  if (!existsSync(assets)) return null;
  const j = JSON.parse(readFileSync(assets, 'utf8'));
  const key = Object.keys(j.libraries ?? {}).find((k) => k.toLowerCase().startsWith(`${TOOL.package.toLowerCase()}/`));
  if (!key) return null;
  const version = key.split('/')[1];
  for (const folder of Object.keys(j.packageFolders ?? {})) {
    const buildDir = join(folder, j.libraries[key].path, 'build');
    if (!existsSync(buildDir)) continue;
    for (const tfm of readdirSync(buildDir)) {
      if (existsSync(join(buildDir, tfm, TOOL.collectorDll))) {
        return { version, adapterPath: join(buildDir, tfm) };
      }
    }
  }
  return null;
}

// ── run lock (one runner at a time per checkout, from build to last test) ───

/**
 * Hold dist/coverage/.run.lock while fn runs. Tests run in place from dist/,
 * so the lock covers the build AND every test: a second runner waits rather
 * than rebuilding assemblies another runner is measuring (or, with `wait`
 * false, exits EXIT_LOCK_HELD at once). Returns fn's result and how long the
 * lock took to get. A lock whose holder is dead is taken over.
 */
async function withRunLock(fn, { wait = true } = {}) {
  const lockDir = join(ROOT, 'dist', 'coverage');
  mkdirSync(lockDir, { recursive: true });
  const lock = join(lockDir, '.run.lock');
  const started = Date.now();
  let announced = false;
  for (;;) {
    try {
      const fd = openSync(lock, 'wx');
      writeSync(fd, String(process.pid));
      closeSync(fd);
      break;
    } catch (e) {
      if (e.code !== 'EEXIST') throw e;
      let holder = NaN;
      try {
        holder = Number(readFileSync(lock, 'utf8'));
      } catch {}
      let alive = false;
      try {
        process.kill(holder, 0);
        alive = true;
      } catch {}
      if (!alive) {
        try {
          unlinkSync(lock);
        } catch {}
        continue;
      }
      if (!wait) {
        process.stderr.write(`coverage: ${rel(lock)} is held by coverage run pid ${holder}; not waiting (--no-wait)\n`);
        process.exit(EXIT_LOCK_HELD);
      }
      if (Date.now() - started > 3 * 60 * 60 * 1000) die(`gave up waiting for ${rel(lock)} (held by pid ${holder})`);
      if (!announced) log(`waiting for ${rel(lock)}, held by coverage run pid ${holder}...`);
      announced = true;
      await new Promise((r) => setTimeout(r, 2000));
    }
  }
  const waitedS = Math.round((Date.now() - started) / 1000);
  log(`run lock acquired${waitedS ? ` after ${waitedS} s` : ''}`);
  // The run ends with process.exit (and a signal ends it from a handler), which
  // skips finally blocks; release the lock on any exit of this process.
  const release = () => {
    try {
      if (readFileSync(lock, 'utf8') === String(process.pid)) unlinkSync(lock);
    } catch {}
  };
  process.on('exit', release);
  try {
    return await fn(waitedS);
  } finally {
    release();
  }
}

// ── one dotnet test ──────────────────────────────────────────────────────────

function findCoverageXmls(dir) {
  const out = [];
  const walk = (d) => {
    for (const e of readdirSync(d, { withFileTypes: true })) {
      const p = join(d, e.name);
      if (e.isDirectory()) walk(p);
      else if (TOOL.isReport(e.name)) out.push(p);
    }
  };
  if (existsSync(dir)) walk(dir);
  return out;
}

async function runOne(entry, ctx) {
  const t0 = Date.now();
  const { runDir, opts } = ctx;
  const outDir = join(runDir, entry.kind === 'example' ? 'examples' : 'projects', entry.name);
  mkdirSync(outDir, { recursive: true });
  const consoleLog = join(outDir, 'console.log');
  const rawDir = join(outDir, 'raw');
  const trxName = `${entry.name}.trx`;

  const args = [
    'test',
    join(entry.binDir, entry.dll),
    '--settings', RUNSETTINGS,
    ...TOOL.collectArgs,
    '--test-adapter-path', entry.collector.adapterPath,
    '--logger', `trx;LogFileName=${trxName}`,
    '--results-directory', rawDir,
  ];
  if (entry.kind === 'example') args.push(`--Tests:Example_ExecutesSuccessfully(${entry.name})`);
  if (opts.filter) args.push('--filter', opts.filter);

  writeFileSync(consoleLog, `$ dotnet ${args.join(' ')}\n\n`);
  log(`→ ${entry.name}`);
  const before = hashBinaries(entry);
  const res = await run('dotnet', args, {
    cwd: ROOT,
    logFile: consoleLog,
    timeoutMs: opts.timeoutMin * 60 * 1000,
  });

  const after = hashBinaries(entry);
  const binariesChanged = Object.keys(before).filter((f) => before[f] !== after[f]);
  const collector = collectorMessages(readFileSync(consoleLog, 'utf8'));

  // vstest copies each attachment under <results>/<host>_<date>/In/ for the TRX;
  // that is the same file, not a second report. Keep distinct contents only.
  const xmls = findCoverageXmls(rawDir);
  const distinct = new Map();
  for (const x of xmls) distinct.set(sha256(readFileSync(x)), x);
  let coverage = null;
  let xmlRel = null;
  let xmlSha = null;
  let rawRel = null;
  let rawSha = null;
  let unresolved = [];
  let repoPaths = [];
  if (distinct.size === 1) {
    const [[sha, src]] = [...distinct];
    const raw = join(outDir, 'coverage.mscc.xml');
    const dest = join(outDir, 'coverage.cobertura.xml');
    renameSync(src, raw);
    writeFileSync(dest, normalizeMsccCobertura(readFileSync(raw, 'utf8')));
    rawRel = relative(runDir, raw);
    rawSha = sha;
    xmlRel = relative(runDir, dest);
    xmlSha = sha256(readFileSync(dest));
    coverage = parseCobertura(readFileSync(dest, 'utf8'));
    if (coverage) {
      ({ resolved: repoPaths, unresolved } = resolveSourcePaths(coverage.filenames, coverage.sources, ROOT));
    }
  }
  let trx = null;
  const trxSrc = join(rawDir, trxName);
  let trxRel = null;
  if (existsSync(trxSrc)) {
    const dest = join(outDir, trxName);
    renameSync(trxSrc, dest);
    trxRel = relative(runDir, dest);
    trx = parseTrx(readFileSync(dest, 'utf8'));
  }
  rmSync(rawDir, { recursive: true, force: true });

  const verdict = judge({
    kind: entry.kind,
    exampleName: entry.kind === 'example' ? entry.name : null,
    exitCode: res.code,
    timedOut: res.timedOut,
    trx,
    coverage,
    coverageFiles: distinct.size,
    filter: opts.filter,
    target: entry.target,
    unresolved,
    profilerFailure: collector.profilerFailure,
    binariesChanged,
  });

  const result = {
    kind: entry.kind,
    name: entry.name,
    csproj: entry.csproj,
    status: verdict.status,
    errors: verdict.errors,
    warnings: verdict.warnings,
    filter: opts.filter,
    target: entry.target
      ? {
          assembly: entry.target.assembly,
          project: entry.target.project,
          has_code: entry.target.hasCode,
          ...packageStats(coverage, entry.target.assembly),
        }
      : null,
    tests: {
      exit_code: res.code,
      timed_out: res.timedOut,
      trx: trxRel,
      outcome: trx?.outcome ?? null,
      counters: trx?.counters ?? null,
      results: trx?.results ?? 0,
      by_outcome: trx?.byOutcome ?? {},
      not_passed_reasons: trx?.notPassedReasons ?? {},
      not_passed: trx?.notPassed ?? [],
      not_passed_truncated: trx?.notPassedTruncated ?? false,
    },
    coverage: coverage
      ? {
          xml: xmlRel,
          sha256: xmlSha,
          raw_xml: rawRel,
          raw_sha256: rawSha,
          lines_valid: coverage.linesValid,
          lines_covered: coverage.linesCovered,
          branches_valid: coverage.branchesValid,
          branches_covered: coverage.branchesCovered,
          sources: coverage.sources,
          // <source> is the common directory of THIS report's files, so it
          // differs between reports (src/, src/core/, src/core/Flowthru.Core/);
          // a class filename is only meaningful joined to it.
          sources_repo_relative: coverage.sources.map((s) => rel(s).replace(/\/?$/, '/')),
          files: coverage.filenames.length,
          repo_relative_prefixes: [...new Set(repoPaths.map((p) => p.split('/').slice(0, 1).join('/') + '/'))].sort(),
          unresolved_files: unresolved.slice(0, 20),
          unresolved_count: unresolved.length,
          packages: coverage.packages.map((p) => ({
            name: p.name,
            is_target: !!entry.target && p.name === entry.target.assembly,
            classes: p.classes,
            files: p.files,
            lines_valid: p.linesValid,
            lines_covered: p.linesCovered,
            zero_hit: p.linesCovered === 0,
          })),
        }
      : { xml: null, xml_count: distinct.size },
    binaries: {
      // Tests run in place: this is the build output itself, not a copy.
      dir: rel(entry.binDir),
      test_assembly_sha256: before[entry.dll] ?? null,
      target_assembly_sha256: entry.target ? (before[`${entry.target.assembly}.dll`] ?? null) : null,
      unchanged_during_run: binariesChanged.length === 0,
    },
    collector: {
      version: entry.collector.version,
      messages: collector.messages,
      profiler_initialized: !collector.profilerFailure,
    },
    console_log: relative(runDir, consoleLog),
    duration_s: Math.round((Date.now() - t0) / 1000),
  };
  const mark = result.status === 'ok' ? '✓' : '✗';
  log(
    `${mark} ${entry.name}  tests ${JSON.stringify(result.tests.by_outcome)}  ` +
      `lines ${result.coverage.lines_covered ?? '-'}/${result.coverage.lines_valid ?? '-'}` +
      (result.errors.length ? `  ERRORS: ${result.errors.map((e) => e.code).join(', ')}` : '')
  );
  return result;
}

/** sha256 of the test assembly and the target assembly (when it is in the output), by file name. */
function hashBinaries(entry) {
  const out = {};
  const files = [entry.dll, ...(entry.target ? [`${entry.target.assembly}.dll`] : [])];
  for (const f of files) {
    const p = join(entry.binDir, f);
    out[f] = existsSync(p) ? sha256(readFileSync(p)) : null;
  }
  return out;
}

function packageStats(coverage, assembly) {
  const p = coverage?.packages.find((x) => x.name === assembly);
  return p
    ? { package_found: true, lines_valid: p.linesValid, lines_covered: p.linesCovered }
    : { package_found: false, lines_valid: null, lines_covered: null };
}

async function pool(items, n, fn) {
  const results = new Array(items.length);
  let next = 0;
  await Promise.all(
    Array.from({ length: Math.min(n, items.length) }, async () => {
      while (next < items.length) {
        const i = next++;
        results[i] = await fn(items[i]);
      }
    })
  );
  return results;
}

function log(msg) {
  process.stdout.write(`[coverage ${new Date().toISOString().slice(11, 19)}] ${msg}\n`);
}

// ── main ─────────────────────────────────────────────────────────────────────

/**
 * What SIGINT/SIGTERM does. Until a manifest exists it just exits, which runs
 * the 'exit' hooks (the lock release); measure() then replaces it with one
 * that finishes the manifest as interrupted. Without a handler a signal would
 * end the process without running 'exit' hooks at all.
 */
let onInterrupt = () => process.exit(130);
for (const sig of ['SIGINT', 'SIGTERM']) process.on(sig, () => onInterrupt(sig));

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  const universe = discoverTestProjects();
  const exampleUniverse = discoverExamples();
  const projects = select('project', opts.projects, universe);
  const examples = select('example', opts.examples, exampleUniverse);
  if (projects.length + examples.length === 0) {
    if (opts.projects === 'affected' || opts.examples === 'affected') {
      // Nothing affected is a legitimate outcome in CI; no run is created, so
      // nothing can be uploaded by mistake.
      log('no affected test projects or examples; no run created');
      process.exit(0);
    }
    die('nothing selected');
  }

  // The settings decide what every number means; refuse a file that leaves a
  // pinned setting implicit before anything is built or run.
  const runsettingsText = readFileSync(RUNSETTINGS);
  const settings = readSettings(runsettingsText.toString());
  const problems = settingsProblems(settings);
  if (problems.length > 0) {
    process.stderr.write(`coverage: ${rel(RUNSETTINGS)} cannot be used for a measurement:\n${problems.map((p) => `  - ${p}\n`).join('')}`);
    process.exit(2);
  }

  await withRunLock(
    (lockWaitS) => measure({ opts, universe, exampleUniverse, projects, examples, runsettingsText, settings, lockWaitS }),
    { wait: opts.wait }
  );
}

/** A full run measures every library test project and every example, unfiltered; any other run is partial. */
function completeness(scope) {
  return { ...scope, kind: scope.complete_library_set && scope.complete_example_set ? 'full' : 'partial' };
}

// ── pruning ──────────────────────────────────────────────────────────────────

/** `<UTC stamp>-<commit8>[-dirty]-<pid>`, as measure() names a run. */
const RUN_ID_RE = /^\d{8}T\d{6}Z-[0-9a-f]{8}(-dirty)?-\d+$/;

function readManifest(dir) {
  try {
    return JSON.parse(readFileSync(join(dir, 'manifest.json'), 'utf8'));
  } catch {
    return null;
  }
}

/**
 * Deletes the runs under `runRoot` that runsToKeep() does not keep, with the
 * refs pinning their trees, plus any coverage ref whose run directory is gone.
 * A run with no readable manifest, or one of another schema, is deleted.
 * Only directories named like a run id are touched, so a --run-root that
 * holds anything else loses nothing.
 * Runs under the lock, so no other runner in this checkout is writing: a
 * manifest still "running" belongs to a process that was killed outright,
 * and is first closed as interrupted so its age decides whether it stays.
 */
function pruneRuns(runRoot, keepDays) {
  const runs = [];
  const doomed = [];
  const dirs = existsSync(runRoot)
    ? readdirSync(runRoot, { withFileTypes: true }).filter((e) => e.isDirectory() && RUN_ID_RE.test(e.name)).map((e) => e.name)
    : [];
  for (const name of dirs) {
    const dir = join(runRoot, name);
    const manifest = readManifest(dir);
    if (!manifest || manifest.schema !== MANIFEST_SCHEMA || manifest.run_id !== name) {
      doomed.push(name);
      continue;
    }
    if (manifest.status === 'running') {
      manifest.status = 'interrupted';
      manifest.finished_at = now();
      manifest.errors = [{ code: 'interrupted', message: 'the run was killed before it could finish its manifest' }];
      writeJsonAtomic(join(dir, 'manifest.json'), manifest);
    }
    runs.push({ manifest, dir });
  }
  const keep = runsToKeep(runs, { keepDays });
  doomed.push(...runs.filter((r) => !keep.has(r.manifest.run_id)).map((r) => r.manifest.run_id));
  for (const name of doomed) {
    rmSync(join(runRoot, name), { recursive: true, force: true });
    dropRef(ROOT, coverageRunRef(name));
  }
  // A ref is an orphan when no run root this checkout uses still has its run.
  const prefix = coverageRunRef('');
  const refs = (tryExec('git', ['for-each-ref', '--format=%(refname)', prefix]) ?? '').split('\n').filter(Boolean);
  const orphans = refs
    .map((ref) => ref.slice(prefix.length))
    .filter((id) => ![runRoot, DEFAULT_RUN_ROOT].some((root) => existsSync(join(root, id))));
  for (const id of orphans) dropRef(ROOT, coverageRunRef(id));
  if (doomed.length || orphans.length) {
    log(`pruned ${doomed.length} run(s)${orphans.length ? ` and ${orphans.length} orphaned ref(s)` : ''} (keeping ${keep.size}, --keep-days ${keepDays})`);
    for (const name of doomed) log(`  pruned ${rel(join(runRoot, name))}`);
  }
}

// ── measuring ────────────────────────────────────────────────────────────────

async function measure({ opts, universe, exampleUniverse, projects, examples, runsettingsText, settings, lockWaitS }) {
  // Everything below runs under the run lock, so the tree recorded here is the
  // tree that gets built and measured.
  pruneRuns(opts.runRoot, opts.keepDays);
  const repo = repoState();
  repo.tree = snapshotTree(ROOT);
  const startedAt = now();
  const stamp = startedAt.replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const runId = `${stamp}-${repo.commit.slice(0, 8)}${repo.dirty ? '-dirty' : ''}-${process.pid}`;
  mkdirSync(opts.runRoot, { recursive: true });
  const runDir = join(opts.runRoot, runId);
  mkdirSync(runDir); // fails if it exists: a run directory is never reused
  const manifestPath = join(runDir, 'manifest.json');
  try {
    keepTree(ROOT, coverageRunRef(runId), repo.tree, `coverage run ${runId}`);
  } catch (e) {
    // The run is still valid; only git gc may now collect its tree.
    log(`warning: could not pin tree ${repo.tree} under ${coverageRunRef(runId)}: ${e.message}`);
  }

  const expected = universe.map((p) => p.name);
  const manifest = {
    schema: MANIFEST_SCHEMA,
    run_id: runId,
    status: 'running',
    started_at: startedAt,
    finished_at: null,
    duration_s: null,
    repo,
    invocation: {
      argv: process.argv.slice(2),
      configuration: opts.configuration,
      build: opts.build ? 'performed' : 'skipped (--no-build)',
      jobs: opts.jobs,
      timeout_min: opts.timeoutMin,
      filter: opts.filter,
      filtered: !!opts.filter,
      selection: { projects: opts.projects, examples: opts.examples },
      lock_wait_s: lockWaitS,
    },
    toolchain: {
      dotnet_sdk: tryExec('dotnet', ['--version']),
      node: process.version,
      // Filled in at the end from every entry's restore graph (an array if
      // projects disagree).
      coverage_tool: { name: TOOL.name, package: TOOL.package, version: null, instrumentation: 'dynamic' },
    },
    runsettings: {
      path: rel(RUNSETTINGS),
      sha256: sha256(runsettingsText),
      ...settings,
    },
    environment: {
      gated_tiers: gatedTiers(),
      ci: !!process.env.CI,
      host: hostname(),
      os: `${platform()} ${release()}`,
      cpus: cpus().length,
    },
    scope: completeness({
      expected_library_projects: expected,
      selected_projects: projects.map((p) => p.name),
      unselected_library_projects: expected.filter((n) => !projects.some((p) => p.name === n)),
      complete_library_set: expected.every((n) => projects.some((p) => p.name === n)) && !opts.filter,
      selected_examples: examples.map((e) => e.name),
      complete_example_set: exampleUniverse.every((e) => examples.some((x) => x.name === e.name)) && !opts.filter,
    }),
    results: [],
    summary: null,
  };
  writeJsonAtomic(manifestPath, manifest);
  log(`run ${runId}`);
  log(`dir ${rel(runDir)}`);

  let interrupted = false;
  const finish = (status) => {
    manifest.status = status;
    manifest.finished_at = now();
    manifest.duration_s = Math.round((Date.parse(manifest.finished_at) - Date.parse(startedAt)) / 1000);
    const by = (s) => manifest.results.filter((r) => r.status === s).map((r) => r.name);
    const warned = (code) => manifest.results.filter((r) => r.warnings?.some((w) => w.code === code)).map((r) => r.name);
    manifest.summary = {
      ok: by('ok').length,
      error: by('error').length,
      errored: by('error'),
      tests_failed: manifest.results.filter((r) => r.errors.some((e) => e.code === 'tests-failed')).map((r) => r.name),
      // The one accepted kind of empty report (a target with no code), named
      // so a reader never has to find it in the per-entry warnings.
      empty_reports_accepted: warned('empty-report-accepted'),
    };
    const versions = [...new Set(manifest.results.map((r) => r.collector?.version).filter(Boolean))];
    manifest.toolchain.coverage_tool.version = versions.length === 1 ? versions[0] : versions;
    writeJsonAtomic(manifestPath, manifest);
    rmSync(join(runDir, 'bin'), { recursive: true, force: true });
    const pointer = join(dirname(opts.runRoot), 'last-run');
    try {
      rmSync(pointer, { force: true });
      symlinkSync(relative(dirname(pointer), runDir), pointer);
    } catch {}
  };
  onInterrupt = (sig) => {
    if (interrupted) return;
    interrupted = true;
    for (const c of children) killTree(c);
    manifest.errors = [{ code: 'interrupted', message: `received ${sig}` }];
    finish('interrupted');
    process.exit(130);
  };

  // Anything that throws from here on would otherwise leave the manifest
  // "running" and the detached test processes alive: stop them and close the
  // run as failed, as an interrupt does.
  const crashed = (e) => {
    for (const c of children) killTree(c);
    manifest.errors = [...(manifest.errors ?? []), { code: 'runner-crashed', message: String(e?.stack ?? e) }];
    finish('failed');
    process.stderr.write(`coverage: runner-crashed: ${e?.stack ?? e}\n`);
    process.exit(1);
  };

  const entries = [];
  const setupErrors = [];
  try {
    await (async () => {
      if (opts.build) {
        const buildLog = join(runDir, 'build.log');
        const full = projects.length === universe.length || projects.length > 8;
        const targets = full ? ['Flowthru.slnx'] : projects.map((p) => p.csproj);
        for (const t of targets) {
          log(`build ${t}`);
          const r = await run('dotnet', ['build', t, '-c', opts.configuration, '-nologo'], { logFile: buildLog });
          if (r.code !== 0) {
            setupErrors.push({ code: 'build-failed', message: `dotnet build ${t} exited ${r.code}; see build.log` });
            return;
          }
        }
      }
      if (examples.length > 0) {
        const publishDir = join(runDir, 'bin', '_examples-publish');
        log('publish Flowthru.Tests.Examples');
        const r = await run(
          'dotnet',
          [
            'publish', EXAMPLES_CSPROJ, '-c', opts.configuration,
            ...(opts.build ? [] : ['--no-build']),
            '-p:UseAppHost=false', '-p:ErrorOnDuplicatePublishOutputFiles=false',
            '-o', publishDir, '-nologo',
          ],
          { logFile: join(runDir, 'build.log') }
        );
        if (r.code !== 0) {
          setupErrors.push({ code: 'examples-publish-failed', message: `dotnet publish exited ${r.code}; see build.log` });
          return;
        }
      }

      for (const p of projects) {
        const binDir = outputDir(p.csproj, opts.configuration);
        const collector = collectorFor(p.csproj);
        if (!binDir || !collector) {
          manifest.results.push({
            kind: 'project', name: p.name, csproj: p.csproj, status: 'error',
            errors: [!binDir
              ? { code: 'output-missing', message: `no single build output with ${p.name}.dll under dist/${dirname(p.csproj)}/${opts.configuration}` }
              : { code: 'collector-missing', message: `${TOOL.package} is not in the project's restore graph` }],
            warnings: [],
          });
          continue;
        }
        entries.push({ kind: 'project', ...p, binDir, dll: `${p.name}.dll`, collector, target: mirrorTarget(p.csproj) });
      }
      if (examples.length > 0) {
        const publishDir = join(runDir, 'bin', '_examples-publish');
        const built = exampleEntries(examples, {
          collector: collectorFor(EXAMPLES_CSPROJ),
          binDir: publishDir,
          dll: 'Flowthru.Tests.Examples.dll',
          toolPackage: TOOL.package,
        });
        manifest.results.push(...built.results);
        entries.push(...built.entries);
      }
    })();

    if (setupErrors.length > 0) {
      manifest.errors = setupErrors;
      finish('failed');
      for (const e of setupErrors) process.stderr.write(`coverage: ${e.code}: ${e.message}\n`);
      process.exit(1);
    }

    log(`running ${entries.length} test run(s), ${opts.jobs} at a time`);
    const results = await pool(entries, opts.jobs, (e) => runOne(e, { runDir, opts }));
    manifest.results.push(...results);
  } catch (e) {
    crashed(e);
  }
  manifest.results.sort((a, b) => (a.kind + a.name).localeCompare(b.kind + b.name));

  const failed = manifest.results.filter((r) => r.status !== 'ok');
  finish(failed.length ? 'failed' : 'passed');

  log(`status ${manifest.status}: ${manifest.summary.ok} ok, ${manifest.summary.error} error`);
  for (const r of failed) log(`  ✗ ${r.name}: ${r.errors.map((e) => `${e.code} (${e.message})`).join('; ')}`);
  if (manifest.summary.empty_reports_accepted.length) {
    log(`  empty report accepted (target has no code): ${manifest.summary.empty_reports_accepted.join(', ')}`);
  }
  log(`manifest ${rel(manifestPath)}`);
  // process.exit skips withRunLock's finally; the 'exit' hook releases the lock.
  process.exit(failed.length ? 1 : 0);
}

main().catch((e) => {
  process.stderr.write(`coverage: ${e.stack ?? e}\n`);
  process.exit(1);
});
