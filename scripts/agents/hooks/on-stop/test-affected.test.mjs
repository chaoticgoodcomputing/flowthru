import assert from 'node:assert/strict';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { makeRepo, runHook } from './_test-repo.mjs';
import testAffected from './test-affected.js';
import stopHook from './_stop-hook.cjs';

const HOOK = fileURLToPath(new URL('./test-affected.js', import.meta.url));
const { buildResult, testRuns, dotnetProjects, affectedBase, listingArgs, parseSummary } = testAffected;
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
    const args = listingArgs('abc123');
    assert.deepEqual(args.slice(0, 4), ['nx', 'show', 'projects', '--affected']);
    assert.ok(args.includes('--base=abc123'));
    assert.ok(args.includes('--withTarget=test'));
    assert.ok(args.includes('--json'));
  });

  it('leaves out the examples, by tag and by directory', () => {
    // The FUnit example projects carry no tag; only their directory gives them away.
    const exclude = excludeOf(listingArgs('HEAD'));
    assert.ok(exclude.includes('tag:scope:examples'));
    assert.ok(exclude.includes('examples/**'));
  });

  it('leaves out the packaging suite and any project tagged hook:skip', () => {
    const exclude = excludeOf(listingArgs('HEAD'));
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
    affectedProjects: ['Foo.Tests'],
    projectsStarted: new Set(['Foo.Tests']),
    projectsCompleted: new Map(),
    outputLines: [],
    elapsedSec: 3,
    budgetMs: 60_000,
  };

  it('blocks with top-level decision JSON when tests fail', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      exitCode: 1,
      projectsCompleted: new Map([['Foo.Tests', { status: 'failed', failed: 1, passed: 0, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.decision, 'block');
    assert.match(out.reason, /FAILED/);
    assert.equal(out.hookSpecificOutput, undefined);
  });

  it('blocks with top-level decision JSON on timeout', () => {
    const out = buildResult({ ...base, timedOut: true, exitCode: null });
    assert.equal(out.decision, 'block');
    assert.match(out.reason, /TIMED OUT/);
  });

  it('reports a pass without blocking', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      exitCode: 0,
      projectsCompleted: new Map([['Foo.Tests', { status: 'passed', failed: 0, passed: 1, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.decision, undefined);
    assert.match(out.systemMessage, /passed/);
  });

  it('keeps a pass to one line, without the per-project table', () => {
    const out = buildResult({
      ...base,
      timedOut: false,
      exitCode: 0,
      projectsCompleted: new Map([['Foo.Tests', { status: 'passed', failed: 0, passed: 1, skipped: 0, total: 1 }]]),
    });
    assert.equal(out.systemMessage.split('\n').length, 1);
    assert.doesNotMatch(out.systemMessage, /Project Status|Foo\.Tests/);
  });
});
