import assert from 'node:assert/strict';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { makeRepo, makeWorkspace, runHook } from './_test-repo.mjs';
import testAffected from './test-affected.js';
import stopHook from './_stop-hook.cjs';

const HOOK = fileURLToPath(new URL('./test-affected.js', import.meta.url));
const {
  buildResult,
  testRuns,
  dotnetProjects,
  affectedBase,
  listingArgs,
  parseSummary,
  parseRunnerLine,
  resultsFromManifest,
  coverageRunnerArgs,
  coverageJobs,
  LAST_STOP_REF,
  MAX_FILES,
} = testAffected;
const { mainlineBase } = stopHook;

describe('mainlineBase', () => {
  let repo;
  beforeEach(() => {
    repo = makeRepo({ 'a.txt': 'a\n' });
  });
  afterEach(() => repo.dispose());

  it('is the merge-base with main, so committed branch work counts as changed', () => {
    const fork = repo.git('rev-parse', 'HEAD');
    repo.git('checkout', '-q', '-b', 'feature');
    repo.commit('branch work', { 'b.txt': 'b\n' });
    assert.equal(mainlineBase(repo.root), fork);
  });

  it('is null when there is no main branch to compare against', () => {
    repo.git('branch', '-m', 'main', 'trunk');
    assert.equal(mainlineBase(repo.root), null);
  });
});

describe('affectedBase', () => {
  let repo;
  beforeEach(() => {
    repo = makeRepo({ 'a.txt': 'a\n' });
  });
  afterEach(() => repo.dispose());

  it("is HEAD's parent, so only the last commit and uncommitted work count", () => {
    repo.git('checkout', '-q', '-b', 'feature');
    repo.commit('earlier work', { 'b.txt': 'b\n' });
    const parent = repo.git('rev-parse', 'HEAD');
    repo.commit('last commit', { 'c.txt': 'c\n' });
    assert.equal(affectedBase(repo.root), parent);
  });

  it('is HEAD when HEAD is the first commit', () => {
    assert.equal(repo.git('rev-list', '--count', 'HEAD'), '1');
    assert.equal(affectedBase(repo.root), 'HEAD');
  });
});

describe('test-affected hook', () => {
  let repo;
  beforeEach(() => {
    repo = makeRepo({ 'a.txt': 'a\n' });
  });
  afterEach(() => repo.dispose());

  it('says the check could not run when nx cannot list projects', () => {
    const r = runHook(HOOK, { cwd: repo.root }); // no nx workspace here
    assert.equal(r.status, 0);
    assert.equal(r.json.decision, undefined);
    assert.match(r.json.systemMessage, /could not run/);
    assert.doesNotMatch(r.json.systemMessage, /no affected projects/);
  });

  it('does nothing while already continuing from a stop hook', () => {
    const r = runHook(HOOK, { cwd: repo.root, input: { stop_hook_active: true } });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });
});

describe('listingArgs', () => {
  const excludeOf = (args) => {
    const flag = args.find((a) => a.startsWith('--exclude='));
    return flag ? flag.slice('--exclude='.length).split(',') : [];
  };

  it('lists the affected projects with a test target since the base', () => {
    const args = listingArgs({ base: 'abc123' });
    assert.deepEqual(args.slice(0, 4), ['nx', 'show', 'projects', '--affected']);
    assert.ok(args.includes('--base=abc123'));
    assert.ok(args.includes('--withTarget=test'));
    assert.ok(args.includes('--json'));
  });

  it('lists the projects affected by changed files as one comma-separated --files, without a base', () => {
    const args = listingArgs({ files: ['src/a.cs', 'gone/b.cs'] });
    assert.ok(args.includes('--affected'));
    assert.ok(args.includes('--files=src/a.cs,gone/b.cs'));
    assert.ok(!args.some((a) => a.startsWith('--base')));
  });

  it('lists every project with a test target when given no scope', () => {
    const args = listingArgs({});
    assert.ok(!args.includes('--affected'));
    assert.ok(args.includes('--withTarget=test'));
  });

  it('leaves out the examples, by tag and by directory', () => {
    // The FUnit example projects carry no tag; only their directory gives them away.
    const exclude = excludeOf(listingArgs({ base: 'HEAD' }));
    assert.ok(exclude.includes('tag:scope:examples'));
    assert.ok(exclude.includes('examples/**'));
  });

  it('leaves out the packaging suite and any project tagged hook:skip', () => {
    const exclude = excludeOf(listingArgs({ files: ['a'] }));
    assert.ok(exclude.includes('tag:scope:packaging'));
    assert.ok(exclude.includes('tag:hook:skip'));
  });
});

describe('testRuns', () => {
  const LOGGER = '--logger=console;verbosity=minimal';
  const NO_DOCKER = '--filter=TestCategory!=RequiresDocker';
  const hasLogger = (args) => args.includes(LOGGER);
  const projectsOf = (args) => args.find((a) => a.startsWith('--projects=')).slice('--projects='.length).split(',');

  it('passes the dotnet test arguments only to .NET test targets', () => {
    // vitest (flowthru-vscode) rejects `--logger` with "Unknown option".
    const runs = testRuns(['Foo.Tests', 'flowthru-vscode', 'Bar.Tests', 'agent-hooks'], new Set(['Foo.Tests', 'Bar.Tests']));
    assert.equal(runs.length, 2);
    const [dotnet, other] = runs;
    assert.deepEqual(projectsOf(dotnet), ['Foo.Tests', 'Bar.Tests']);
    assert.ok(hasLogger(dotnet));
    assert.ok(dotnet.includes(NO_DOCKER));
    assert.deepEqual(projectsOf(other), ['flowthru-vscode', 'agent-hooks']);
    assert.ok(!other.some((a) => a.startsWith('--logger') || a.startsWith('--filter')));
  });

  it('gives each dotnet test argument as one --key=value, so nx quotes the value', () => {
    // As `--logger`, `console;verbosity=minimal`, nx leaves the value bare and the
    // shell ends the command at the `;`.
    const [dotnet] = testRuns(['Foo.Tests'], new Set(['Foo.Tests']));
    for (const arg of dotnet.filter((a) => a.startsWith('--logger') || a.startsWith('--filter'))) {
      assert.match(arg, /^--[a-z]+=\S/);
    }
    assert.ok(!dotnet.includes('--logger'));
    assert.ok(!dotnet.includes('--filter'));
  });

  it('runs every target in stream mode, so the summary parser sees each line', () => {
    for (const args of testRuns(['Foo.Tests', 'flowthru-vscode'], new Set(['Foo.Tests']))) {
      assert.ok(args.includes('--output-style=stream'));
      assert.deepEqual(args.slice(0, 4), ['nx', 'run-many', '-t', 'test']);
    }
  });

  it('skips a run with no projects', () => {
    assert.equal(testRuns(['flowthru-vscode'], new Set(['Foo.Tests'])).length, 1);
    assert.equal(testRuns(['Foo.Tests'], new Set(['Foo.Tests'])).length, 1);
    assert.ok(hasLogger(testRuns(['Foo.Tests'], new Set(['Foo.Tests']))[0]));
  });
});

describe('parseSummary', () => {
  const counts = { status: 'passed', failed: 0, passed: 123, skipped: 0, total: 123 };

  it('reads a cached summary, naming the project after its dll', () => {
    const line = 'Passed!  - Failed:     0, Passed:   123, Skipped:     0, Total:   123, Duration: 574 ms - Foo.Tests.dll (net10.0)';
    assert.deepEqual(parseSummary(line), { project: 'Foo.Tests', ...counts });
  });

  it('reads a live summary, which nx prefixes and dotnet wraps before the dll name', () => {
    const line = 'Foo.Tests: Passed!  - Failed:     0, Passed:   123, Skipped:     0, Total:   123, Duration: 10 s';
    assert.deepEqual(parseSummary(line), { project: 'Foo.Tests', ...counts });
    assert.equal(parseSummary('Foo.Tests:  - Foo.Tests.dll (net10.0)'), null);
  });

  it('reads a failure', () => {
    const line = 'Foo.Tests: Failed!  - Failed:     3, Passed:   120, Skipped:     0, Total:   123, Duration: 621 ms';
    assert.deepEqual(parseSummary(line), { project: 'Foo.Tests', status: 'failed', failed: 3, passed: 120, skipped: 0, total: 123 });
  });

  it('ignores other lines', () => {
    assert.equal(parseSummary('Foo.Tests:   Failed Some_Test [14 ms]'), null);
    assert.equal(parseSummary('> nx run Foo.Tests:test'), null);
  });
});

describe('dotnetProjects', () => {
  let repo;
  afterEach(() => repo.dispose());

  it('names each project after its tracked .csproj, as the nx dotnet plugin does', () => {
    repo = makeRepo({
      'src/Foo/Foo.csproj': '<Project />\n',
      'tests/Foo.Tests/Foo.Tests.csproj': '<Project />\n',
      'src/tools/vscode/package.json': '{}\n',
    });
    assert.deepEqual([...dotnetProjects(repo.root)].sort(), ['Foo', 'Foo.Tests']);
  });
});

describe('buildResult', () => {
  const base = {
    projects: ['Foo.Tests'],
    projectsStarted: new Set(['Foo.Tests']),
    projectsCompleted: new Map(),
    failures: [],
    elapsedSec: 3,
    budgetMs: 60_000,
  };

  it('blocks with top-level decision JSON when tests fail', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      projectsCompleted: new Map([['Foo.Tests', { status: 'failed', failed: 1, passed: 0, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.decision, 'block');
    assert.match(out.reason, /FAILED/);
    assert.equal(out.hookSpecificOutput, undefined);
  });

  it('blocks when a project never finished, though nothing failed', () => {
    const out = buildResult({ ...base, timedOut: false });
    assert.equal(out.decision, 'block');
    assert.match(out.reason, /did not finish/);
  });

  it('blocks when a step failed in a way no project accounts for', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      stepFailed: true,
      projectsCompleted: new Map([['Foo.Tests', { status: 'passed', failed: 0, passed: 1, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.decision, 'block');
  });

  it('blocks with top-level decision JSON on timeout', () => {
    const out = buildResult({ ...base, timedOut: true });
    assert.equal(out.decision, 'block');
    assert.match(out.reason, /TIMED OUT/);
  });

  it('reports a pass without blocking', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      projectsCompleted: new Map([['Foo.Tests', { status: 'passed', failed: 0, passed: 1, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.decision, undefined);
    assert.match(out.systemMessage, /passed/);
  });

  it('keeps a pass to one line, without the per-project table', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      notes: ['Coverage run: dist/coverage/runs/x.'],
      projectsCompleted: new Map([['Foo.Tests', { status: 'passed', failed: 0, passed: 1, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.systemMessage.split('\n').length, 1);
    assert.doesNotMatch(out.systemMessage, /Project Status|Foo\.Tests/);
  });
});

describe('test-affected hook, between stops', () => {
  let ws;
  afterEach(() => ws.dispose());

  const listings = () => ws.calls().filter((c) => c.tool === 'nx' && c.argv[0] === 'show');
  const runnerCalls = () => ws.calls().filter((c) => c.tool === 'runner');
  const projectsOf = (argv) => argv[argv.indexOf('--projects') + 1].split(',');
  const lastTested = () => {
    try {
      return ws.git('rev-parse', '--verify', '--quiet', `${LAST_STOP_REF}^{tree}`);
    } catch {
      return null;
    }
  };
  const statePath = () => join(ws.root, '.git', 'flowthru', 'stop-hook.json');
  const pending = () => (existsSync(statePath()) ? JSON.parse(readFileSync(statePath(), 'utf-8')).pending : null);
  const stop = () => runHook(HOOK, { cwd: ws.root });

  it('on the first stop, lists against HEAD\'s parent and records the tree it tested', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'] });
    ws.commit('second', { 'src/Foo/Foo.cs': 'class Foo { int x; }\n' });
    const r = stop();
    const [listing] = listings();
    assert.ok(listing.argv.some((a) => a.startsWith('--base=')), 'first stop uses a base');
    assert.ok(!listing.argv.some((a) => a.startsWith('--files')));
    assert.equal(r.json.decision, undefined);
    assert.match(r.json.systemMessage, /passed \(1 project\(s\) since HEAD's parent \(first stop/);
    assert.equal(lastTested(), ws.git('rev-parse', 'HEAD^{tree}'));
    assert.deepEqual(pending(), []);
  });

  it('then tests only the files changed since the last stop, as --files, never --base', () => {
    ws = makeWorkspace({ base: ['Foo.Tests', 'Bar.Tests'], affected: { 'src/Bar/Bar.cs': ['Bar.Tests'] } });
    stop();
    ws.clearCalls();
    ws.write({ 'src/Bar/Bar.cs': 'class Bar { int y; }\n' }); // uncommitted
    const r = stop();
    const [listing] = listings();
    assert.ok(listing.argv.includes('--files=src/Bar/Bar.cs'));
    assert.ok(!listing.argv.some((a) => a.startsWith('--base')));
    assert.deepEqual(projectsOf(runnerCalls()[0].argv), ['Bar.Tests']);
    assert.match(r.json.systemMessage, /changed since the last stop/);
  });

  it('does not test .NET projects for a Markdown change, but tests the others it affects', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'], affected: { 'src/Foo/skill/SKILL.md': ['Foo.Tests', 'docs'] } });
    stop();
    ws.clearCalls();
    ws.write({ 'src/Foo/skill/SKILL.md': '# Skill\n' });
    const r = stop();
    assert.deepEqual(runnerCalls(), []);
    assert.ok(ws.calls().some((c) => c.argv.includes('--projects=docs')));
    assert.match(r.json.systemMessage, /passed \(1 project\(s\)/);
  });

  it('tests the .NET projects that code changed beside Markdown affects', () => {
    ws = makeWorkspace({
      base: ['Foo.Tests', 'Bar.Tests'],
      affected: { 'src/Foo/README.md': ['Foo.Tests', 'docs'], 'src/Bar/Bar.cs': ['Bar.Tests'] },
    });
    stop();
    ws.clearCalls();
    ws.write({ 'src/Foo/README.md': '# Foo\n', 'src/Bar/Bar.cs': 'class Bar { int y; }\n' });
    stop();
    assert.deepEqual(projectsOf(runnerCalls()[0].argv), ['Bar.Tests']);
    assert.ok(ws.calls().some((c) => c.argv.includes('--projects=docs')));
  });

  it('skips without listing anything when nothing changed since the last stop', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'] });
    stop();
    ws.clearCalls();
    const r = stop();
    assert.deepEqual(ws.calls(), []);
    assert.match(r.json.systemMessage, /skipped/);
  });

  it('runs the .NET library test projects through the coverage runner, after one solution build', () => {
    ws = makeWorkspace({ base: ['Foo.Tests', 'lint'] });
    const r = stop();
    const calls = ws.calls().filter((c) => !(c.tool === 'nx' && c.argv[0] === 'show'));
    assert.deepEqual(calls[0], { tool: 'nx', argv: ['run', 'flowthru:build-solution', '--output-style=stream'] });
    assert.equal(calls[1].tool, 'runner');
    assert.deepEqual(projectsOf(calls[1].argv), ['Foo.Tests']);
    assert.ok(calls[1].argv.includes('--no-build'));
    assert.equal(calls[2].tool, 'nx');
    assert.ok(calls[2].argv.includes('--projects=lint'));
    assert.match(r.json.systemMessage, /Coverage run: dist\/coverage\/runs\/run-/);
  });

  it('reads results from the manifest: a failure blocks with the failing test from its console.log', () => {
    ws = makeWorkspace({ base: ['Foo.Tests', 'Bar.Tests'], results: { 'Bar.Tests': 'fail' } });
    const r = stop();
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /✗ Bar\.Tests\s+failed \(2\/3\)/);
    assert.match(r.json.reason, /✓ Foo\.Tests\s+passed \(3\/3\)/);
    assert.match(r.json.reason, /Failed Bar\.Tests\.Broken/);
    assert.match(r.json.reason, /Expected: 1/);
  });

  it('carries a failed project forward and clears it once it passes', () => {
    ws = makeWorkspace({
      base: ['Bar.Tests'],
      all: ['Foo.Tests', 'Bar.Tests'],
      affected: { 'src/Foo/Foo.cs': ['Foo.Tests'] },
      results: { 'Bar.Tests': 'fail' },
    });
    assert.equal(stop().json.decision, 'block');
    assert.deepEqual(pending(), ['Bar.Tests']);

    // An unrelated edit: Bar.Tests runs again from pending, and still fails.
    ws.clearCalls();
    ws.write({ 'src/Foo/Foo.cs': 'class Foo { int z; }\n' });
    const again = stop();
    assert.deepEqual(projectsOf(runnerCalls()[0].argv), ['Foo.Tests', 'Bar.Tests']);
    assert.equal(again.json.decision, 'block');
    assert.match(again.json.reason, /2 project\(s\) changed since the last stop or pending from the last stop/);
    assert.deepEqual(pending(), ['Bar.Tests']);

    // No change at all, now fixed: pending alone triggers the run, and clears.
    ws.configure({ all: ['Foo.Tests', 'Bar.Tests'] });
    ws.clearCalls();
    const fixed = stop();
    assert.deepEqual(projectsOf(runnerCalls()[0].argv), ['Bar.Tests']);
    assert.equal(fixed.json.decision, undefined);
    assert.match(fixed.json.systemMessage, /1 project\(s\) pending from the last stop/);
    assert.deepEqual(pending(), []);
  });

  it('reads nx\'s closing task lists: failed, not run, and passed by elimination', () => {
    ws = makeWorkspace({ base: ['lint', 'docs', 'barrel'], results: { lint: 'fail', docs: 'blocked' } });
    const r = stop();
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /✗ lint\s+failed/);
    assert.match(r.json.reason, /- docs\s+not started/);
    assert.match(r.json.reason, /✓ barrel\s+passed/);
    assert.deepEqual(pending(), ['docs', 'lint']);
  });

  it('drops a pending project that no longer exists', () => {
    ws = makeWorkspace({ base: ['Bar.Tests'], all: ['Foo.Tests', 'Bar.Tests'], results: { 'Bar.Tests': 'fail' } });
    stop();
    ws.configure({ all: ['Foo.Tests'] });
    ws.clearCalls();
    const r = stop();
    assert.deepEqual(runnerCalls(), []);
    assert.match(r.json.systemMessage, /skipped/);
    assert.deepEqual(pending(), []);
  });

  it('changes no state when listing fails', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'], results: { 'Foo.Tests': 'fail' } });
    stop();
    const tested = lastTested();
    const state = readFileSync(statePath(), 'utf-8');
    ws.write({ 'src/Foo/Foo.cs': 'class Foo { int w; }\n' });
    ws.configure({ failListing: true });
    const r = stop();
    assert.match(r.json.systemMessage, /could not run/);
    assert.equal(lastTested(), tested);
    assert.equal(readFileSync(statePath(), 'utf-8'), state);
  });

  it('records nothing on the first stop when listing fails', () => {
    ws = makeWorkspace({ failListing: true });
    stop();
    assert.equal(lastTested(), null);
    assert.equal(pending(), null);
  });

  it('falls back to nx without coverage when the runner lock is held, and says so', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'], lockHeld: true });
    const r = stop();
    const runMany = ws.calls().find((c) => c.tool === 'nx' && c.argv[0] === 'run-many');
    assert.ok(runMany.argv.includes('--projects=Foo.Tests'));
    assert.match(r.json.systemMessage, /No coverage was recorded/);
  });

  it('falls back to HEAD\'s parent when too many files changed to pass as --files', () => {
    ws = makeWorkspace({ base: ['Foo.Tests'] });
    stop();
    ws.clearCalls();
    const many = {};
    for (let i = 0; i <= MAX_FILES; i++) many[`gen/f${i}.txt`] = `${i}\n`;
    ws.write(many);
    const r = stop();
    const [listing] = listings();
    assert.ok(listing.argv.some((a) => a.startsWith('--base=')));
    assert.match(r.json.systemMessage, /too many to list/);
  });
});

describe('parseRunnerLine', () => {
  it('reads the run id, directory, and each entry starting and finishing', () => {
    assert.deepEqual(parseRunnerLine('[coverage 12:00:01] run 20261214T1-abc-1'), { runId: '20261214T1-abc-1' });
    assert.deepEqual(parseRunnerLine('[coverage 12:00:01] dir dist/coverage/runs/x'), { runDir: 'dist/coverage/runs/x' });
    assert.deepEqual(parseRunnerLine('[coverage 12:00:01] → Foo.Tests'), { started: 'Foo.Tests' });
    assert.deepEqual(parseRunnerLine('[coverage 12:00:01] ✗ Foo.Tests  tests {"Passed":2,"Failed":1}  lines 3/4  ERRORS: tests-failed'), {
      completed: 'Foo.Tests',
      ok: false,
      byOutcome: { Passed: 2, Failed: 1 },
    });
  });

  it('ignores other lines', () => {
    assert.equal(parseRunnerLine('[coverage 12:00:01] build Flowthru.slnx'), null);
    assert.equal(parseRunnerLine('coverage: something broke'), null);
  });
});

describe('resultsFromManifest', () => {
  let repo;
  afterEach(() => repo.dispose());

  it('fails a project only for test errors; a coverage-only error passes it with a note', () => {
    repo = makeRepo({});
    writeFileSync(join(repo.root, 'console.log'), '  Failed A.Tests.T [1 ms]\n  Error Message: boom\nFailed!  - Failed: 1, Passed: 0, Skipped: 0, Total: 1\n');
    const manifest = {
      results: [
        { kind: 'project', name: 'A.Tests', errors: [{ code: 'tests-failed' }], tests: { by_outcome: { Failed: 1 } }, console_log: 'console.log' },
        { kind: 'project', name: 'B.Tests', errors: [{ code: 'target-zero-hits' }], tests: { by_outcome: { Passed: 4, NotExecuted: 1 } } },
      ],
    };
    const { completed, failures, coverageOnly } = resultsFromManifest(manifest, repo.root, repo.root);
    assert.deepEqual(completed.get('A.Tests'), { status: 'failed', passed: 0, failed: 1, skipped: 0, total: 1 });
    assert.deepEqual(completed.get('B.Tests'), { status: 'passed', passed: 4, failed: 0, skipped: 1, total: 5 });
    assert.match(failures[0], /^A\.Tests \(console\.log\):\n\s*Failed A\.Tests\.T/);
    assert.deepEqual(coverageOnly, ['B.Tests (target-zero-hits)']);
  });
});

describe('coverageRunnerArgs', () => {
  it('measures only the named projects, no examples, without Docker tests, from the existing build, never waiting on the lock', () => {
    const args = coverageRunnerArgs(['A.Tests', 'B.Tests'], 6);
    const value = (flag) => args[args.indexOf(flag) + 1];
    assert.equal(value('--projects'), 'A.Tests,B.Tests');
    assert.equal(value('--examples'), 'none');
    assert.equal(value('--filter'), 'TestCategory!=RequiresDocker');
    assert.equal(value('--jobs'), '6');
    assert.ok(args.includes('--no-build'));
    assert.ok(args.includes('--no-wait'));
  });

  it('runs about half the cores at once, between 1 and 6', () => {
    assert.equal(coverageJobs(1), 1);
    assert.equal(coverageJobs(4), 2);
    assert.equal(coverageJobs(16), 6);
  });
});
