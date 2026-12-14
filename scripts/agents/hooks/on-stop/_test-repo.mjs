/**
 * Test fixture for the Stop hooks: a throwaway git repo on `main`, plus a runner
 * that pipes hook input JSON to a hook script the way Claude Code does.
 *
 * Stop hooks fire only for the main session, so an agent can't watch one run from
 * its own stop. These tests are how the hooks get exercised.
 */

import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';

/** Git flags that keep the user's global config (signing, hooks) out of fixtures. */
const GIT_ISOLATION = ['-c', 'commit.gpgsign=false', '-c', 'core.hooksPath=/dev/null'];

export function makeRepo(files = {}) {
  const root = mkdtempSync(join(tmpdir(), 'flowthru-stop-hook-'));
  const repo = {
    root,
    git(...args) {
      const r = spawnSync('git', [...GIT_ISOLATION, ...args], { cwd: root, encoding: 'utf-8' });
      if (r.status !== 0) throw new Error(`git ${args.join(' ')} failed: ${r.stderr}`);
      return r.stdout.trim();
    },
    write(files) {
      for (const [path, content] of Object.entries(files)) {
        const abs = join(root, path);
        mkdirSync(dirname(abs), { recursive: true });
        writeFileSync(abs, content);
      }
    },
    commit(message, files = {}) {
      repo.write(files);
      repo.git('add', '-A');
      repo.git('commit', '-q', '--allow-empty', '-m', message);
    },
    dispose() {
      rmSync(root, { recursive: true, force: true });
    },
  };
  repo.git('init', '-q', '-b', 'main');
  repo.git('config', 'user.email', 'test@example.invalid');
  repo.git('config', 'user.name', 'Test');
  repo.commit('initial', files);
  return repo;
}

/**
 * Run a hook script with `input` on stdin. Returns the exit code, the raw streams,
 * and stdout parsed as JSON (`null` when stdout is empty).
 *
 * Mirrors how Claude Code launches a hook: the process runs in `cwd` (the
 * session's current directory, which can be anywhere), the input's `cwd` field
 * follows Claude (default: the same `cwd`), and `CLAUDE_PROJECT_DIR` is the
 * directory the session started in. `projectDir` is unset unless given, so the
 * caller's own Claude Code environment can't leak into a fixture.
 */
export function runHook(script, { cwd, input = {}, env = {}, projectDir }) {
  const childEnv = { ...process.env, ...env };
  delete childEnv.CLAUDE_PROJECT_DIR;
  if (projectDir) childEnv.CLAUDE_PROJECT_DIR = projectDir;
  const r = spawnSync(process.execPath, [script], {
    cwd,
    input: JSON.stringify({ hook_event_name: 'Stop', stop_hook_active: false, cwd, ...input }),
    encoding: 'utf-8',
    env: childEnv,
    timeout: 30_000,
  });
  const stdout = r.stdout.trim();
  return { status: r.status, stdout, stderr: r.stderr, json: stdout ? JSON.parse(stdout) : null };
}

/**
 * A repo shaped like this workspace for test-affected.js, with stand-ins for nx
 * (node_modules/nx/bin/nx.js) and the coverage runner
 * (scripts/coverage-runner/run.mjs). Both read `.fake/config.json` and append
 * each call's argv to `.fake/calls.jsonl`:
 *
 *   affected:  { file: [project, ...] }  what `show projects --files=` lists per file
 *   base:      [project, ...]            what `show projects --base=` lists
 *   all:       [project, ...]            what `show projects` lists without --affected
 *   failListing: true                    every `show projects` exits 1
 *   results:   { project: 'ok' | 'fail' | 'blocked' } a test outcome, default ok;
 *              blocked: nx did not run it because a dependency failed
 *   lockHeld:  true                      the runner exits 75, as --no-wait does
 *
 * Foo.Tests and Bar.Tests are .NET library test projects the runner measures;
 * any other name is a non-.NET project that runs through `nx run-many`.
 */
export function makeWorkspace(config = {}) {
  const repo = makeRepo({
    '.gitignore': 'node_modules/\ndist/\n.fake/\n',
    'Flowthru.slnx':
      '<Solution>\n  <Project Path="tests/core/Bar.Tests/Bar.Tests.csproj" />\n  <Project Path="tests/core/Foo.Tests/Foo.Tests.csproj" />\n</Solution>\n',
    'tests/core/Foo.Tests/Foo.Tests.csproj': '<Project />\n',
    'tests/core/Bar.Tests/Bar.Tests.csproj': '<Project />\n',
    'src/Foo/Foo.cs': 'class Foo {}\n',
    'src/Bar/Bar.cs': 'class Bar {}\n',
    'scripts/coverage-runner/run.mjs': FAKE_RUNNER,
  });
  repo.write({ 'node_modules/nx/bin/nx.js': FAKE_NX });
  repo.configure = (next) => repo.write({ '.fake/config.json': JSON.stringify(next) });
  repo.configure(config);
  /** Every recorded call, as { tool: 'nx' | 'runner', argv }. */
  repo.calls = () => {
    try {
      return readFileSync(join(repo.root, '.fake/calls.jsonl'), 'utf-8').trim().split('\n').filter(Boolean).map((l) => JSON.parse(l));
    } catch {
      return [];
    }
  };
  repo.clearCalls = () => rmSync(join(repo.root, '.fake/calls.jsonl'), { force: true });
  return repo;
}

const FAKE_PRELUDE = `
const fs = require('fs');
const path = require('path');
const root = process.cwd();
const cfg = JSON.parse(fs.readFileSync(path.join(root, '.fake/config.json'), 'utf8'));
const argv = process.argv.slice(2);
const opt = (name) => {
  const i = argv.findIndex((a) => a === '--' + name || a.startsWith('--' + name + '='));
  if (i < 0) return null;
  return argv[i].includes('=') ? argv[i].slice(argv[i].indexOf('=') + 1) : argv[i + 1];
};
const outcome = (p) => (cfg.results && cfg.results[p]) || 'ok';
`;

const FAKE_NX = `${FAKE_PRELUDE}
fs.appendFileSync(path.join(root, '.fake/calls.jsonl'), JSON.stringify({ tool: 'nx', argv }) + '\\n');
if (argv[0] === 'show') {
  if (cfg.failListing) { console.error('nx: cannot compute the project graph'); process.exit(1); }
  let out;
  if (opt('files') !== null) out = [...new Set(opt('files').split(',').flatMap((f) => (cfg.affected && cfg.affected[f]) || []))];
  else if (opt('base') !== null) out = cfg.base || [];
  else out = cfg.all || [];
  console.log(JSON.stringify(out));
  process.exit(0);
}
if (argv[0] === 'run') process.exit(0);
if (argv[0] === 'run-many') {
  const projects = opt('projects').split(',');
  const failed = projects.filter((p) => outcome(p) === 'fail');
  const blocked = projects.filter((p) => outcome(p) === 'blocked');
  for (const p of projects) if (outcome(p) !== 'blocked') console.log('> nx run ' + p + ':test');
  if (blocked.length) { console.log(''); console.log('Tasks not run because their dependencies failed or --nx-bail=true:'); console.log(''); for (const p of blocked) console.log('- ' + p + ':test'); }
  if (failed.length || blocked.length) { console.log(''); console.log('Failed tasks:'); console.log(''); for (const p of failed) console.log('- ' + p + ':_test:check'); for (const p of blocked) console.log('- deps:build'); }
  process.exit(failed.length || blocked.length ? 1 : 0);
}
process.exit(2);
`;

const FAKE_RUNNER = `import { createRequire } from 'node:module';
const require = createRequire(import.meta.url);
${FAKE_PRELUDE}
fs.appendFileSync(path.join(root, '.fake/calls.jsonl'), JSON.stringify({ tool: 'runner', argv }) + '\\n');
if (cfg.lockHeld) { console.error('coverage: dist/coverage/.run.lock is held'); process.exit(75); }
const log = (m) => console.log('[coverage 00:00:00] ' + m);
const runId = 'run-' + Date.now() + '-' + process.pid;
const runDir = path.join(root, 'dist/coverage/runs', runId);
fs.mkdirSync(runDir, { recursive: true });
log('run ' + runId);
log('dir ' + path.relative(root, runDir));
const results = opt('projects').split(',').map((name) => {
  log('→ ' + name);
  const ok = outcome(name) === 'ok';
  const byOutcome = ok ? { Passed: 3 } : { Passed: 2, Failed: 1 };
  const dir = path.join(runDir, 'projects', name);
  fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(path.join(dir, 'console.log'), ok
    ? 'Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3 - ' + name + '.dll (net10.0)\\n'
    : '  Failed ' + name + '.Broken [3 ms]\\n  Error Message:\\n   Expected: 1\\n   But was:  2\\n\\nFailed!  - Failed:     1, Passed:     2, Skipped:     0, Total:     3 - ' + name + '.dll (net10.0)\\n');
  log((ok ? '✓ ' : '✗ ') + name + '  tests ' + JSON.stringify(byOutcome) + '  lines 1/2');
  return {
    kind: 'project', name, status: ok ? 'ok' : 'error',
    errors: ok ? [] : [{ code: 'tests-failed', message: '1 test(s) failed' }],
    tests: { by_outcome: byOutcome, not_passed: [] },
    console_log: 'projects/' + name + '/console.log',
  };
});
const manifest = {
  schema: 'flowthru.coverage-run/v3', run_id: runId, status: results.every((r) => r.status === 'ok') ? 'passed' : 'failed',
  started_at: new Date().toISOString(), finished_at: new Date().toISOString(),
  scope: { kind: 'partial' }, results,
};
fs.writeFileSync(path.join(runDir, 'manifest.json'), JSON.stringify(manifest));
process.exit(manifest.status === 'passed' ? 0 : 1);
`;
