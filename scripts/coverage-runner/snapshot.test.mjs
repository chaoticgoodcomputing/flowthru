import { test } from 'node:test';
import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, readFileSync, rmSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { changedFiles, coverageRunRef, dropRef, keepTree, objectExists, snapshotTree, treeAt } from './snapshot.mjs';

function repo() {
  const root = mkdtempSync(join(tmpdir(), 'snapshot-test-'));
  const git = (...args) => {
    const r = spawnSync('git', args, { cwd: root, encoding: 'utf-8' });
    assert.equal(r.status, 0, r.stderr);
    return r.stdout.trim();
  };
  git('init', '-q', '-b', 'main');
  git('config', 'user.email', 'test@example.invalid');
  git('config', 'user.name', 'test');
  writeFileSync(join(root, '.gitignore'), 'ignored/\n');
  writeFileSync(join(root, 'a.txt'), 'a\n');
  writeFileSync(join(root, 'b.txt'), 'b\n');
  git('add', '.');
  git('commit', '-q', '-m', 'init');
  return { root, git, done: () => rmSync(root, { recursive: true, force: true }) };
}

test('a clean tree snapshots to HEAD\'s tree', () => {
  const r = repo();
  try {
    assert.equal(snapshotTree(r.root), r.git('rev-parse', 'HEAD^{tree}'));
  } finally {
    r.done();
  }
});

test('the snapshot has edits, deletions and untracked files, not ignored ones, and leaves the index alone', () => {
  const r = repo();
  try {
    const before = snapshotTree(r.root);
    writeFileSync(join(r.root, 'a.txt'), 'changed\n');
    unlinkSync(join(r.root, 'b.txt'));
    writeFileSync(join(r.root, 'new.txt'), 'new\n');
    spawnSync('mkdir', ['-p', join(r.root, 'ignored')]);
    writeFileSync(join(r.root, 'ignored', 'x.txt'), 'x\n');
    const indexBefore = readFileSync(join(r.root, '.git', 'index'));
    const after = snapshotTree(r.root);
    assert.deepEqual(readFileSync(join(r.root, '.git', 'index')), indexBefore);
    assert.equal(r.git('status', '--porcelain'), ' M a.txt\n D b.txt\n?? new.txt'.trim());
    assert.deepEqual(changedFiles(r.root, before, after).sort(), ['a.txt', 'b.txt', 'new.txt']);
    assert.equal(snapshotTree(r.root), after, 'same working tree, same snapshot');
  } finally {
    r.done();
  }
});

test('keepTree pins a snapshot under a ref, and dropRef releases it', () => {
  const r = repo();
  try {
    writeFileSync(join(r.root, 'a.txt'), 'pinned\n');
    const tree = snapshotTree(r.root);
    const ref = coverageRunRef('run-1');
    keepTree(r.root, ref, tree, 'coverage run run-1');
    assert.equal(treeAt(r.root, ref), tree);
    assert.ok(objectExists(r.root, tree));
    dropRef(r.root, ref);
    assert.equal(treeAt(r.root, ref), null);
    dropRef(r.root, ref);
  } finally {
    r.done();
  }
});
