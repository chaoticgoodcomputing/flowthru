import assert from 'node:assert/strict';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { makeRepo, runHook } from './_test-repo.mjs';
import { sweep } from './adr-sweep.mjs';

const HOOK = fileURLToPath(new URL('./adr-sweep.mjs', import.meta.url));

const adr = (exemplars) =>
  ['---', 'status: accepted', 'contexts:', '  - /src/core', 'exemplars:', ...exemplars.map((e) => `  - ${e}`), '---', '', '# Decision', ''].join('\n');

describe('sweep', () => {
  const adrs = [
    { file: 'src/core/docs/adr/0001-a.md', exemplars: ['src/core/A.cs', 'src/core/B.cs'] },
    { file: 'docs/adr/0002-b.md', exemplars: ['src/core/B.cs', 'scripts/dir'] },
  ];

  it('is silent when no changed file is an exemplar', () => {
    const result = sweep({ adrs, touched: new Map([['src/core/Other.cs', 'h1']]), state: {} });
    assert.equal(result.reason, null);
  });

  it('lists each ADR with the exemplar files the session touched', () => {
    const result = sweep({
      adrs,
      touched: new Map([['src/core/B.cs', 'h1'], ['scripts/dir/x.mjs', 'h2']]),
      state: {},
    });
    assert.match(result.reason, /src\/core\/docs\/adr\/0001-a\.md\n\s+- \/src\/core\/B\.cs/);
    assert.match(result.reason, /docs\/adr\/0002-b\.md\n\s+- \/src\/core\/B\.cs\n\s+- \/scripts\/dir\/x\.mjs/);
    assert.deepEqual(result.state, { 'src/core/B.cs': 'h1', 'scripts/dir/x.mjs': 'h2' });
  });

  it('is silent when every touched exemplar was already reported at the same content', () => {
    const result = sweep({ adrs, touched: new Map([['src/core/A.cs', 'h1']]), state: { 'src/core/A.cs': 'h1' } });
    assert.equal(result.reason, null);
  });

  it('re-raises only the exemplar whose content changed since it was reported', () => {
    const result = sweep({
      adrs,
      touched: new Map([['src/core/A.cs', 'h1'], ['src/core/B.cs', 'h3']]),
      state: { 'src/core/A.cs': 'h1', 'src/core/B.cs': 'h2' },
    });
    assert.doesNotMatch(result.reason, /A\.cs/);
    assert.match(result.reason, /B\.cs/);
  });
});

describe('adr-sweep hook', () => {
  let repo;
  beforeEach(() => {
    repo = makeRepo({
      'src/core/docs/adr/0001-a.md': adr(['/src/core/A.cs']),
      'src/core/A.cs': 'class A {}\n',
      'src/core/Other.cs': 'class Other {}\n',
    });
    repo.git('checkout', '-q', '-b', 'feature');
  });
  afterEach(() => repo.dispose());

  it('is silent when no exemplar was touched', () => {
    repo.write({ 'src/core/Other.cs': 'class Other { int x; }\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('blocks once, then stays silent for the same content, then blocks when it changes again', () => {
    repo.commit('touch exemplar', { 'src/core/A.cs': 'class A { int x; }\n' });

    const first = runHook(HOOK, { cwd: repo.root });
    assert.equal(first.status, 0);
    assert.equal(first.json.decision, 'block');
    assert.match(first.json.reason, /\/src\/core\/docs\/adr\/0001-a\.md/);
    assert.match(first.json.reason, /\/src\/core\/A\.cs/);

    const again = runHook(HOOK, { cwd: repo.root });
    assert.equal(again.status, 0);
    assert.equal(again.stdout, '');

    repo.write({ 'src/core/A.cs': 'class A { int y; }\n' }); // uncommitted counts too
    const changed = runHook(HOOK, { cwd: repo.root });
    assert.equal(changed.json.decision, 'block');
  });

  it('does not block while already continuing from a stop hook', () => {
    repo.write({ 'src/core/A.cs': 'class A { int x; }\n' });
    const r = runHook(HOOK, { cwd: repo.root, input: { stop_hook_active: true } });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('reports a deleted exemplar', () => {
    repo.git('rm', '-q', 'src/core/A.cs');
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /\/src\/core\/A\.cs \(deleted\)/);
  });

  it('reports its own failure without blocking the stop', () => {
    const r = runHook(HOOK, { cwd: '/' }); // not a git checkout
    assert.equal(r.status, 0);
    assert.equal(r.json.decision, undefined);
    assert.match(r.json.systemMessage, /adr-sweep: could not run/);
  });
});
