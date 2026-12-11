/**
 * Test fixture for the Stop hooks: a throwaway git repo on `main`, plus a runner
 * that pipes hook input JSON to a hook script the way Claude Code does.
 *
 * Stop hooks fire only for the main session, so an agent can't watch one run from
 * its own stop. These tests are how the hooks get exercised.
 */

import { spawnSync } from 'node:child_process';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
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
 * Run a hook script in `cwd` with `input` on stdin. Returns the exit code, the raw
 * streams, and stdout parsed as JSON (`null` when stdout is empty).
 */
export function runHook(script, { cwd, input = {}, env = {} }) {
  const r = spawnSync(process.execPath, [script], {
    cwd,
    input: JSON.stringify({ hook_event_name: 'Stop', stop_hook_active: false, cwd, ...input }),
    encoding: 'utf-8',
    env: { ...process.env, ...env },
    timeout: 30_000,
  });
  const stdout = r.stdout.trim();
  return { status: r.status, stdout, stderr: r.stderr, json: stdout ? JSON.parse(stdout) : null };
}
