/**
 * Shared plumbing for the Stop hooks in this directory.
 *
 * Claude Code's Stop contract (https://code.claude.com/docs/en/hooks, "Stop
 * decision control"), checked 2026-12-11:
 *   - Block the stop by printing top-level `{"decision":"block","reason":"…"}` on
 *     stdout and exiting 0. `reason` is what Claude is told to act on. A
 *     `decision` nested under `hookSpecificOutput` is not read, so it never blocks.
 *   - `{"systemMessage":"…"}` with exit 0 shows the user a notice and lets the stop go ahead.
 *   - stdin carries `stop_hook_active: true` when Claude is already continuing
 *     because a Stop hook blocked. A hook that blocks must allow the stop then, or
 *     it can block forever on a condition that never clears.
 */

const { spawnSync } = require('child_process');
const fs = require('fs');

/** Parse the hook input from stdin; `{}` when there is none or it isn't JSON. */
function readHookInput() {
  try {
    const raw = fs.readFileSync(0, 'utf-8').trim();
    return raw ? JSON.parse(raw) : {};
  } catch (_) {
    return {};
  }
}

/** Print a hook result and exit 0. Every outcome, blocking or not, exits 0. */
function emit(result) {
  if (result) process.stdout.write(JSON.stringify(result));
  process.exit(0);
}

const block = (reason) => ({ decision: 'block', reason });
const notice = (systemMessage) => ({ systemMessage });

/** Run git in `cwd`; returns trimmed stdout, or `null` when git fails. */
function git(cwd, args) {
  const r = spawnSync('git', args, { cwd, encoding: 'utf-8', timeout: 15000, maxBuffer: 64 * 1024 * 1024 });
  return r.status === 0 ? r.stdout.trim() : null;
}

const lines = (out) => (out ? out.split('\n').map((l) => l.trim()).filter(Boolean) : []);

/** The repo root containing `cwd`; throws when `cwd` isn't in a git checkout. */
function repoRoot(cwd) {
  const root = git(cwd, ['rev-parse', '--show-toplevel']);
  if (!root) throw new Error(`${cwd} is not inside a git checkout`);
  return root;
}

/**
 * Where this branch left `main`: the merge-base with `main` (or `origin/main`).
 * Comparing against it, rather than `HEAD`, keeps committed branch work in view.
 * `null` when neither ref exists.
 */
function mainlineBase(root) {
  for (const ref of ['main', 'origin/main']) {
    const base = git(root, ['merge-base', 'HEAD', ref]);
    if (base) return base;
  }
  return null;
}

/**
 * Repo-relative paths changed on this branch: everything differing between the
 * mainline merge-base (or `HEAD` when there is none) and the working tree, plus
 * untracked files. Deleted files are included.
 */
function changedOnBranch(root) {
  const base = mainlineBase(root) || 'HEAD';
  const tracked = lines(git(root, ['diff', '--name-only', '--no-renames', base]));
  const untracked = lines(git(root, ['ls-files', '--others', '--exclude-standard']));
  return [...new Set([...tracked, ...untracked])].sort();
}

module.exports = { readHookInput, emit, block, notice, git, lines, repoRoot, mainlineBase, changedOnBranch };
