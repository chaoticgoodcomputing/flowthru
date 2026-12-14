import { test } from 'node:test';
import assert from 'node:assert/strict';
import { MANIFEST_SCHEMA, newerFailures, newestOkResults, runsToKeep } from './overlay.mjs';

const DAY = 24 * 3600 * 1000;
const NOW = Date.parse('2026-12-14T12:00:00Z');

function run(id, daysAgo, results, extra = {}) {
  const started = new Date(NOW - daysAgo * DAY).toISOString();
  return {
    dir: `/runs/${id}`,
    manifest: {
      schema: MANIFEST_SCHEMA,
      run_id: id,
      status: 'passed',
      started_at: started,
      finished_at: started,
      results: Object.entries(results).map(([name, status]) => ({ kind: name.startsWith('Ex') ? 'example' : 'project', name, status })),
      ...extra,
    },
  };
}

const picks = (map) => Object.fromEntries([...map].map(([k, v]) => [k, v.run.manifest.run_id]));

test('each entry comes from the newest run in which it passed', () => {
  const runs = [
    run('full', 3, { A: 'ok', B: 'ok', ExX: 'ok' }),
    run('hook1', 2, { A: 'ok' }),
    run('hook2', 1, { A: 'error', B: 'ok' }),
  ];
  assert.deepEqual(picks(newestOkResults(runs)), { 'project:A': 'hook1', 'project:B': 'hook2', 'example:ExX': 'full' });
});

test('input order does not matter, and ties break by run id', () => {
  const runs = [run('b', 1, { A: 'ok' }), run('a', 1, { A: 'ok' }), run('c', 2, { A: 'ok' })];
  assert.deepEqual(picks(newestOkResults(runs)), { 'project:A': 'b' });
  assert.deepEqual(picks(newestOkResults([...runs].reverse())), { 'project:A': 'b' });
});

test('unfinished runs and other schemas are ignored', () => {
  const runs = [
    run('old', 3, { A: 'ok' }),
    run('running', 1, { A: 'ok' }, { status: 'running', finished_at: null }),
    run('v2', 0, { A: 'ok' }, { schema: 'flowthru.coverage-run/v2' }),
  ];
  assert.deepEqual(picks(newestOkResults(runs)), { 'project:A': 'old' });
});

test('a failure newer than the newest pass is reported; an older one is not', () => {
  const runs = [run('r1', 3, { A: 'ok', B: 'error' }), run('r2', 2, { B: 'ok' }), run('r3', 1, { A: 'error' }), run('r4', 0, { C: 'error' })];
  assert.deepEqual(picks(newerFailures(runs)), { 'project:A': 'r3', 'project:C': 'r4' });
});

test('keeps recent runs, unfinished runs and every run that supplies an entry', () => {
  const runs = [
    run('ancient-full', 30, { A: 'ok', B: 'ok' }),
    run('old-superseded', 20, { A: 'ok' }),
    run('old-hook', 10, { A: 'ok' }),
    run('recent-failed', 2, { A: 'error' }),
    run('stuck', 12, { A: 'ok' }, { status: 'running', finished_at: null }),
    run('v2', 1, { A: 'ok' }, { schema: 'flowthru.coverage-run/v2' }),
  ];
  const keep = runsToKeep(runs, { now: NOW, keepDays: 7 });
  assert.deepEqual([...keep].sort(), ['ancient-full', 'old-hook', 'recent-failed', 'stuck']);
});
