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
 *     coverage.cobertura.xml  coverlet output, untouched
 *     console.log             dotnet test stdout+stderr
 *   examples/<Example>/       one per example shard of Flowthru.Tests.Examples
 *     <Example>.trx, coverage.cobertura.xml, console.log
 *
 * Each test project runs against a PRIVATE copy of its build output (a btrfs/XFS
 * reflink when the filesystem supports it), so coverlet's in-place
 * instrumentation never touches the shared dist/ output and no other
 * `dotnet test` can race it. Leftover Flowthru*.dll files that the project's
 * .deps.json doesn't list are deleted from the copy before instrumentation.
 *
 * Exit code is non-zero when any entry is not "ok" (tests failed, no XML,
 * lines-valid=0, zero hits on the project's own target assembly, unresolvable
 * source paths, ...). The manifest is written at start with status "running"
 * and rewritten at the end, so a killed run is recognisable as unfinished.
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
 *   --filter <expr>    forwarded to every dotnet test; the run is marked filtered
 *   --jobs <n>         concurrent dotnet test processes (default 4,
 *                      or $FLOWTHRU_COVERAGE_JOBS)
 *   --no-build         use existing outputs instead of building first
 *   --keep-bin         keep the instrumented copies under <run>/bin
 *   --timeout-min <n>  per-project timeout (default 45)
 *   --run-root <dir>   default dist/coverage/runs
 */

import { spawn, execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import {
  closeSync,
  cpSync,
  constants as fsc,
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
  depsRuntimeAssemblies,
  judge,
  parseCobertura,
  parseTrx,
  resolveSourcePaths,
  slnxProjects,
} from './lib.mjs';

const ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..');
const RUNSETTINGS = join(ROOT, 'coverlet.runsettings');
const EXAMPLES_CSPROJ = 'tests/integration/Flowthru.Tests.Examples/Flowthru.Tests.Examples.csproj';
const DEFAULT_PROJECT_DIRS = ['tests/core/', 'tests/extensions/', 'tests/misc/'];
const INSTRUMENTED_MARKER = Buffer.from('Coverlet.Core.Instrumentation.Tracker');
const MANIFEST_SCHEMA = 'flowthru.coverage-run/v1';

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
    keepBin: false,
    timeoutMin: 45,
    runRoot: join(ROOT, 'dist', 'coverage', 'runs'),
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
      case '--keep-bin': opts.keepBin = true; break;
      case '--timeout-min': opts.timeoutMin = Number(take(i)); i++; break;
      case '--run-root': opts.runRoot = resolve(take(i)); i++; break;
      case '-h':
      case '--help':
        process.stdout.write(readFileSync(fileURLToPath(import.meta.url), 'utf8').split('*/')[0] + '*/\n');
        process.exit(0);
      default:
        die(`unknown argument ${a} (see --help)`);
    }
  }
  if (!Number.isInteger(opts.jobs) || opts.jobs < 1) die('--jobs must be a positive integer');
  // The private output copies live under the run directory, and several test
  // projects (architecture tests, the umbrella tests, example discovery) find
  // the repository by walking up from their own output directory.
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
  const all = slnxProjects(readFileSync(join(ROOT, 'Flowthru.slnx'), 'utf8'));
  return all
    .filter((p) => DEFAULT_PROJECT_DIRS.some((d) => p.startsWith(d)) && p.endsWith('.Tests.csproj'))
    .map((csproj) => ({ name: basename(csproj, '.csproj'), csproj }))
    .sort((a, b) => a.name.localeCompare(b.name));
}

function discoverExamples() {
  const out = [];
  const walk = (dir) => {
    for (const e of readdirSync(dir, { withFileTypes: true })) {
      if (e.name.startsWith('.') || e.name === 'bin' || e.name === 'obj' || e.name === 'item-templates') continue;
      const p = join(dir, e.name);
      if (e.isDirectory()) walk(p);
      else if (e.name.endsWith('.csproj') && /<OutputType>Exe<\/OutputType>/.test(readFileSync(p, 'utf8'))) {
        out.push({ name: basename(p, '.csproj'), csproj: rel(p) });
      }
    }
  };
  walk(join(ROOT, 'examples'));
  return out.sort((a, b) => a.name.localeCompare(b.name));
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

/** coverlet.collector's adapter directory and version, from the project's restore graph. */
function collectorFor(csproj) {
  const assets = join(ROOT, 'dist', 'intermediates', dirname(csproj), 'obj', 'project.assets.json');
  if (!existsSync(assets)) return null;
  const j = JSON.parse(readFileSync(assets, 'utf8'));
  const key = Object.keys(j.libraries ?? {}).find((k) => k.toLowerCase().startsWith('coverlet.collector/'));
  if (!key) return null;
  const version = key.split('/')[1];
  for (const folder of Object.keys(j.packageFolders ?? {})) {
    const buildDir = join(folder, j.libraries[key].path, 'build');
    if (!existsSync(buildDir)) continue;
    for (const tfm of readdirSync(buildDir)) {
      if (existsSync(join(buildDir, tfm, 'coverlet.collector.dll'))) {
        return { version, adapterPath: join(buildDir, tfm) };
      }
    }
  }
  return null;
}

// ── build lock (serialises build + snapshot between concurrent runners) ──────

async function withBuildLock(fn) {
  const lockDir = join(ROOT, 'dist', 'coverage');
  mkdirSync(lockDir, { recursive: true });
  const lock = join(lockDir, '.build.lock');
  const started = Date.now();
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
      if (Date.now() - started > 60 * 60 * 1000) die(`gave up waiting for ${rel(lock)} (held by pid ${holder})`);
      if (Date.now() - started < 2500) log(`waiting for build lock held by pid ${holder}...`);
      await new Promise((r) => setTimeout(r, 2000));
    }
  }
  try {
    return await fn();
  } finally {
    try {
      unlinkSync(lock);
    } catch {}
  }
}

// ── snapshot ─────────────────────────────────────────────────────────────────

function snapshot(srcDir, destDir, depsFile) {
  mkdirSync(dirname(destDir), { recursive: true });
  // COPYFILE_FICLONE: reflink where the filesystem supports it (copy-on-write,
  // so neither side's later writes reach the other), plain copy otherwise.
  cpSync(srcDir, destDir, { recursive: true, mode: fsc.COPYFILE_FICLONE, verbatimSymlinks: true });

  const pruned = [];
  const deps = existsSync(join(destDir, depsFile))
    ? depsRuntimeAssemblies(JSON.parse(readFileSync(join(destDir, depsFile), 'utf8')))
    : null;
  if (!deps) return { pruned, instrumented: [], depsMissing: true };
  for (const f of readdirSync(destDir)) {
    if (!/^Flowthru.*\.dll$/i.test(f) || deps.has(f.toLowerCase())) continue;
    const stem = f.slice(0, -4);
    for (const ext of ['.dll', '.pdb', '.xml']) rmSync(join(destDir, stem + ext), { force: true });
    pruned.push(f);
  }
  const instrumented = readdirSync(destDir).filter(
    (f) => /^Flowthru.*\.dll$/i.test(f) && readFileSync(join(destDir, f)).includes(INSTRUMENTED_MARKER)
  );
  return { pruned, instrumented, depsMissing: false };
}

// ── one dotnet test ──────────────────────────────────────────────────────────

function findCoverageXmls(dir) {
  const out = [];
  const walk = (d) => {
    for (const e of readdirSync(d, { withFileTypes: true })) {
      const p = join(d, e.name);
      if (e.isDirectory()) walk(p);
      else if (e.name === 'coverage.cobertura.xml') out.push(p);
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
    '--test-adapter-path', entry.collector.adapterPath,
    '--logger', `trx;LogFileName=${trxName}`,
    '--results-directory', rawDir,
  ];
  if (entry.kind === 'example') args.push(`--Tests:Example_ExecutesSuccessfully(${entry.name})`);
  if (opts.filter) args.push('--filter', opts.filter);

  writeFileSync(consoleLog, `$ dotnet ${args.join(' ')}\n\n`);
  log(`→ ${entry.name}`);
  const res = await run('dotnet', args, {
    cwd: ROOT,
    logFile: consoleLog,
    timeoutMs: opts.timeoutMin * 60 * 1000,
  });

  // vstest copies each attachment under <results>/<host>_<date>/In/ for the TRX;
  // that is the same file, not a second report. Keep distinct contents only.
  const xmls = findCoverageXmls(rawDir);
  const distinct = new Map();
  for (const x of xmls) distinct.set(sha256(readFileSync(x)), x);
  let coverage = null;
  let xmlRel = null;
  let xmlSha = null;
  let unresolved = [];
  let repoPaths = [];
  if (distinct.size === 1) {
    const [[sha, src]] = [...distinct];
    const dest = join(outDir, 'coverage.cobertura.xml');
    renameSync(src, dest);
    xmlRel = relative(runDir, dest);
    xmlSha = sha;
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
    snapshotInstrumented: entry.snapshot.instrumented,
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
    snapshot: {
      source: rel(entry.srcDir),
      pruned_stale_assemblies: entry.snapshot.pruned,
      instrumented_on_copy: entry.snapshot.instrumented,
      test_assembly_sha256: entry.testSha,
      target_assembly_sha256: entry.targetSha,
    },
    collector: { version: entry.collector.version },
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

async function main() {
  const opts = parseArgs(process.argv.slice(2));
  const universe = discoverTestProjects();
  const projects = select('project', opts.projects, universe);
  const examples = select('example', opts.examples, discoverExamples());
  if (projects.length + examples.length === 0) {
    if (opts.projects === 'affected' || opts.examples === 'affected') {
      // Nothing affected is a legitimate outcome in CI; no run is created, so
      // nothing can be uploaded by mistake.
      log('no affected test projects or examples; no run created');
      process.exit(0);
    }
    die('nothing selected');
  }

  const repo = repoState();
  const startedAt = now();
  const stamp = startedAt.replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z');
  const runId = `${stamp}-${repo.commit.slice(0, 8)}${repo.dirty ? '-dirty' : ''}-${process.pid}`;
  mkdirSync(opts.runRoot, { recursive: true });
  const runDir = join(opts.runRoot, runId);
  mkdirSync(runDir); // fails if it exists: a run directory is never reused
  const manifestPath = join(runDir, 'manifest.json');

  const runsettingsText = readFileSync(RUNSETTINGS);
  const rsField = (tag) => runsettingsText.toString().match(new RegExp(`<${tag}>([^<]*)</${tag}>`))?.[1] ?? null;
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
    },
    toolchain: {
      dotnet_sdk: tryExec('dotnet', ['--version']),
      node: process.version,
      coverlet_collector: null,
    },
    runsettings: {
      path: rel(RUNSETTINGS),
      sha256: sha256(runsettingsText),
      include: rsField('Include'),
      exclude: rsField('Exclude'),
      exclude_by_attribute: rsField('ExcludeByAttribute'),
      exclude_by_file: rsField('ExcludeByFile'),
      use_source_link: rsField('UseSourceLink'),
      skip_auto_props: rsField('SkipAutoProps'),
    },
    environment: {
      gated_tiers: gatedTiers(),
      ci: !!process.env.CI,
      host: hostname(),
      os: `${platform()} ${release()}`,
      cpus: cpus().length,
    },
    scope: {
      expected_library_projects: expected,
      selected_projects: projects.map((p) => p.name),
      unselected_library_projects: expected.filter((n) => !projects.some((p) => p.name === n)),
      complete_library_set: expected.every((n) => projects.some((p) => p.name === n)) && !opts.filter,
      selected_examples: examples.map((e) => e.name),
    },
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
    manifest.summary = {
      ok: by('ok').length,
      error: by('error').length,
      errored: by('error'),
      tests_failed: manifest.results.filter((r) => r.errors.some((e) => e.code === 'tests-failed')).map((r) => r.name),
    };
    const collectors = [...new Set(manifest.results.map((r) => r.collector?.version).filter(Boolean))];
    manifest.toolchain.coverlet_collector = collectors.length === 1 ? collectors[0] : collectors;
    writeJsonAtomic(manifestPath, manifest);
    if (!opts.keepBin) rmSync(join(runDir, 'bin'), { recursive: true, force: true });
    const pointer = join(dirname(opts.runRoot), 'last-run');
    try {
      rmSync(pointer, { force: true });
      symlinkSync(relative(dirname(pointer), runDir), pointer);
    } catch {}
  };
  const onSignal = (sig) => {
    if (interrupted) return;
    interrupted = true;
    for (const c of children) killTree(c);
    manifest.errors = [{ code: 'interrupted', message: `received ${sig}` }];
    finish('interrupted');
    process.exit(130);
  };
  process.on('SIGINT', onSignal);
  process.on('SIGTERM', onSignal);

  // Build and snapshot under a lock so two runners in one checkout don't race
  // each other's build or copy a half-written output.
  const entries = [];
  const setupErrors = [];
  await withBuildLock(async () => {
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
      const srcDir = outputDir(p.csproj, opts.configuration);
      const collector = collectorFor(p.csproj);
      if (!srcDir || !collector) {
        manifest.results.push({
          kind: 'project', name: p.name, csproj: p.csproj, status: 'error',
          errors: [!srcDir
            ? { code: 'output-missing', message: `no single build output with ${p.name}.dll under dist/${dirname(p.csproj)}/${opts.configuration}` }
            : { code: 'collector-missing', message: 'coverlet.collector is not in the project\'s restore graph' }],
          warnings: [],
        });
        continue;
      }
      const binDir = join(runDir, 'bin', p.name);
      const snap = snapshot(srcDir, binDir, `${p.name}.deps.json`);
      const target = mirrorTarget(p.csproj);
      const tDll = target && join(binDir, `${target.assembly}.dll`);
      entries.push({
        kind: 'project', ...p, srcDir, binDir, dll: `${p.name}.dll`, collector, target, snapshot: snap,
        testSha: sha256(readFileSync(join(binDir, `${p.name}.dll`))),
        targetSha: tDll && existsSync(tDll) ? sha256(readFileSync(tDll)) : null,
      });
    }
    if (examples.length > 0) {
      const publishDir = join(runDir, 'bin', '_examples-publish');
      const collector = collectorFor(EXAMPLES_CSPROJ);
      for (const e of examples) {
        const binDir = join(runDir, 'bin', 'examples', e.name);
        const snap = snapshot(publishDir, binDir, 'Flowthru.Tests.Examples.deps.json');
        entries.push({
          kind: 'example', ...e, srcDir: publishDir, binDir, dll: 'Flowthru.Tests.Examples.dll', collector,
          target: null, snapshot: snap,
          testSha: sha256(readFileSync(join(binDir, 'Flowthru.Tests.Examples.dll'))), targetSha: null,
        });
      }
    }
  });

  if (setupErrors.length > 0) {
    manifest.errors = setupErrors;
    finish('failed');
    for (const e of setupErrors) process.stderr.write(`coverage: ${e.code}: ${e.message}\n`);
    process.exit(1);
  }

  log(`running ${entries.length} test run(s), ${opts.jobs} at a time`);
  const results = await pool(entries, opts.jobs, (e) => runOne(e, { runDir, opts }));
  manifest.results.push(...results);
  manifest.results.sort((a, b) => (a.kind + a.name).localeCompare(b.kind + b.name));

  const failed = manifest.results.filter((r) => r.status !== 'ok');
  finish(failed.length ? 'failed' : 'passed');

  log(`status ${manifest.status}: ${manifest.summary.ok} ok, ${manifest.summary.error} error`);
  for (const r of failed) log(`  ✗ ${r.name}: ${r.errors.map((e) => `${e.code} (${e.message})`).join('; ')}`);
  log(`manifest ${rel(manifestPath)}`);
  process.exit(failed.length ? 1 : 0);
}

main().catch((e) => {
  process.stderr.write(`coverage: ${e.stack ?? e}\n`);
  process.exit(1);
});
