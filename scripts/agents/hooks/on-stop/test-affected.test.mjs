import assert from 'node:assert/strict';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { makeRepo, runHook } from './_test-repo.mjs';
import testAffected from './test-affected.js';
import stopHook from './_stop-hook.cjs';

const HOOK = fileURLToPath(new URL('./test-affected.js', import.meta.url));
const { buildResult } = testAffected;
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
});
