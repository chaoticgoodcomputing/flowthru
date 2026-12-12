import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { adrHome } from './_domain.mjs';

// Contexts as `contexts()` returns them: the root, a code context, a test
// context, and `docs`, which may not own ADRs.
const context = (id) => ({
  id,
  dir: id === '/' ? '.' : id,
  adrDir: id === '/' ? 'docs/adr' : `${id}/docs/adr`,
  ownsAdrs: id !== 'docs',
});
const ALL = ['/', 'docs', 'src/core', 'src/extensions', 'tests/core'].map(context);

describe('adrHome', () => {
  it('places an ADR with one context in that context\'s docs/adr', () => {
    assert.equal(adrHome(['/src/core'], ALL), 'src/core/docs/adr');
  });

  it('places an ADR with several contexts in the root docs/adr', () => {
    assert.equal(adrHome(['/src/core', '/src/extensions'], ALL), 'docs/adr');
  });

  it('places an ADR whose one context is the root in the root docs/adr', () => {
    assert.equal(adrHome(['/'], ALL), 'docs/adr');
  });

  it('counts a context named twice, in either spelling, once', () => {
    assert.equal(adrHome(['/src/core', 'src/core'], ALL), 'src/core/docs/adr');
  });

  it('places an ADR decided by docs alone in the root, since docs owns no ADRs', () => {
    assert.equal(adrHome(['/docs'], ALL), 'docs/adr');
  });

  it('has no answer while a context is unknown or none is named', () => {
    assert.equal(adrHome(['/src/nowhere'], ALL), null);
    assert.equal(adrHome([], ALL), null);
  });
});
