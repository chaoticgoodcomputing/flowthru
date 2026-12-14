/**
 * Working-tree snapshots: the source a coverage run measured, or the state the
 * on-stop hook last tested, as a git tree object.
 *
 * A snapshot holds every tracked file and every untracked file git does not
 * ignore, as they are on disk. It is written through a private index, so the
 * real index, the stash and HEAD are untouched. The private index starts as a
 * copy of the real one, so files unchanged since the last `git add` are not
 * hashed again.
 *
 * A tree object nothing points at is garbage to `git gc`, which prunes it
 * after two weeks. keepTree() pins one under a ref; dropRef() releases it.
 * Refs under refs/worktree/ belong to one worktree, like the dist/ directory
 * the coverage runs live in.
 */

import { spawnSync } from 'node:child_process';
import { copyFileSync, existsSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';

function git(root, args, env) {
  const r = spawnSync('git', args, { cwd: root, encoding: 'utf-8', env: env ?? process.env, maxBuffer: 256 * 1024 * 1024 });
  if (r.error) throw r.error;
  if (r.status !== 0) throw new Error(`git ${args.join(' ')} exited ${r.status}: ${(r.stderr || '').trim()}`);
  return r.stdout;
}

/** The id of a tree object holding the working tree of the repo at `root`. */
export function snapshotTree(root) {
  const dir = mkdtempSync(join(tmpdir(), 'flowthru-snapshot-'));
  const env = { ...process.env, GIT_INDEX_FILE: join(dir, 'index') };
  try {
    const realIndex = resolve(root, git(root, ['rev-parse', '--git-path', 'index']).trim());
    if (existsSync(realIndex)) copyFileSync(realIndex, env.GIT_INDEX_FILE);
    git(root, ['add', '--all', '--', ':/'], env);
    return git(root, ['write-tree'], env).trim();
  } finally {
    rmSync(dir, { recursive: true, force: true });
  }
}

/** Paths that differ between two trees (or commits), repo-relative; deletions included. */
export function changedFiles(root, from, to) {
  return git(root, ['diff', '--name-only', '--no-renames', '-z', from, to]).split('\0').filter(Boolean);
}

/** Whether `id` names an object in the repo. */
export function objectExists(root, id) {
  return spawnSync('git', ['cat-file', '-e', id], { cwd: root }).status === 0;
}

/**
 * Pins `tree` under `ref` (a commit whose tree it is, parented on HEAD when
 * there is one), so git gc keeps it. Returns the commit id.
 */
export function keepTree(root, ref, tree, message) {
  const head = spawnSync('git', ['rev-parse', '--verify', '--quiet', 'HEAD'], { cwd: root, encoding: 'utf-8' });
  const parent = head.status === 0 ? ['-p', head.stdout.trim()] : [];
  // The pin is bookkeeping, not anyone's work: name it so, which also lets it
  // be written where no git identity is configured.
  const who = { GIT_AUTHOR_NAME: 'flowthru', GIT_AUTHOR_EMAIL: 'flowthru@localhost' };
  const env = { ...process.env, ...who, GIT_COMMITTER_NAME: who.GIT_AUTHOR_NAME, GIT_COMMITTER_EMAIL: who.GIT_AUTHOR_EMAIL };
  const commit = git(root, ['commit-tree', '--no-gpg-sign', tree, ...parent, '-m', message], env).trim();
  git(root, ['update-ref', ref, commit]);
  return commit;
}

/** The tree a ref pinned with keepTree() holds, or null when the ref is missing. */
export function treeAt(root, ref) {
  const r = spawnSync('git', ['rev-parse', '--verify', '--quiet', `${ref}^{tree}`], { cwd: root, encoding: 'utf-8' });
  return r.status === 0 ? r.stdout.trim() : null;
}

/** Deletes `ref`; a missing ref is not an error. */
export function dropRef(root, ref) {
  spawnSync('git', ['update-ref', '-d', ref], { cwd: root });
}

/** The ref that pins a coverage run's measured tree. */
export const coverageRunRef = (runId) => `refs/worktree/flowthru/coverage/${runId}`;
