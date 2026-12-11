#!/usr/bin/env node

/**
 * Stop hook: when this branch touched a file that some ADR names in its
 * `exemplars`, ask the agent to check the ADR still describes the code.
 *
 * Code never cites ADRs; an ADR reaches code only through its `exemplars`
 * frontmatter. Nothing else notices when an exemplar drifts away from the
 * decision it is supposed to show, so this hook does.
 *
 * - Changed files: the merge-base with `main` to the working tree, plus untracked.
 * - ADRs: every `NNNN-*.md` under `docs/adr/` or any `<context>/docs/adr/`.
 * - Blocks once per exemplar content: a state file in the git dir records the
 *   blob hash last reported for each path, and an exemplar is raised again only
 *   after it changes again.
 * - Silent when nothing new matches. Its own failures are reported as a notice
 *   and never block the stop.
 */

import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { frontmatter } from '../../../_test/_domain.mjs';
import stopHook from './_stop-hook.cjs';

const { readHookInput, emit, block, notice, git, lines, repoRoot, changedOnBranch } = stopHook;

const STATE_FILE = 'flowthru-adr-sweep.json';
const DELETED = 'deleted';
const ADR_FILE_RE = /(^|\/)docs\/adr\/\d{4}-[^/]+\.md$/;

/** Root-anchored paths in frontmatter → repo-relative, without any `#L…` anchor. */
const repoRelative = (p) => p.split('#')[0].replace(/^\/+/, '').replace(/\/+$/, '');

/**
 * The decision, free of IO.
 *
 * `adrs`: `{ file, exemplars }[]` with repo-relative paths. `touched`: changed path
 * → blob hash (or `'deleted'`). `state`: path → hash already reported.
 * Returns the block `reason` (`null` when nothing new) and the state to persist.
 */
export function sweep({ adrs, touched, state }) {
  const fresh = [...touched].filter(([path, hash]) => state[path] !== hash);
  const nextState = { ...state };
  const byAdr = [];

  for (const { file, exemplars } of adrs) {
    const hits = fresh
      .filter(([path]) => exemplars.some((ex) => path === ex || path.startsWith(`${ex}/`)))
      .map(([path, hash]) => `  - /${path}${hash === DELETED ? ' (deleted)' : ''}`);
    if (hits.length > 0) byAdr.push(`/${file}`, ...hits);
  }
  if (byAdr.length === 0) return { reason: null, state };

  for (const [path, hash] of fresh) nextState[path] = hash;
  const reason = [
    'This branch changed files that ADRs name as exemplars. For each ADR below, check that it still',
    'describes the code. If it no longer does, update the ADR or its `exemplars` frontmatter.',
    '',
    ...byAdr,
  ].join('\n');
  return { reason, state: nextState };
}

function discoverAdrs(root) {
  const files = lines(git(root, ['ls-files', '--cached', '--others', '--exclude-standard', '--', '*.md']));
  return files
    .filter((f) => ADR_FILE_RE.test(f))
    .map((file) => {
      let fm = null;
      try {
        fm = frontmatter(readFileSync(join(root, file), 'utf-8'));
      } catch (_) {
        // Malformed frontmatter is _test:adr-frontmatter's concern, not this hook's.
      }
      const exemplars = Array.isArray(fm?.exemplars) ? fm.exemplars.map(repoRelative).filter(Boolean) : [];
      return { file, exemplars };
    })
    .filter((a) => a.exemplars.length > 0);
}

function hashes(root, paths) {
  const present = paths.filter((p) => existsSync(join(root, p)));
  const out = present.length > 0 ? lines(git(root, ['hash-object', '--', ...present])) : [];
  if (out.length !== present.length) throw new Error('git hash-object returned an unexpected result');
  const byPath = new Map(present.map((p, i) => [p, out[i]]));
  return new Map(paths.map((p) => [p, byPath.get(p) ?? DELETED]));
}

function readState(path) {
  try {
    return JSON.parse(readFileSync(path, 'utf-8'));
  } catch (_) {
    return {};
  }
}

/** Run the hook against the checkout `input` resolves to (see `repoRoot`); returns the hook result or `null`. */
export function run(input) {
  const root = repoRoot(input);
  const adrs = discoverAdrs(root);
  if (adrs.length === 0) return null;

  const exemplars = adrs.flatMap((a) => a.exemplars);
  const changed = changedOnBranch(root).filter((p) => exemplars.some((ex) => p === ex || p.startsWith(`${ex}/`)));
  if (changed.length === 0) return null;

  const gitDir = git(root, ['rev-parse', '--absolute-git-dir']);
  if (!gitDir) throw new Error('could not locate the git dir for the state file');
  const statePath = join(gitDir, STATE_FILE);

  const result = sweep({ adrs, touched: hashes(root, changed), state: readState(statePath) });
  if (result.reason === null) return null;
  writeFileSync(statePath, `${JSON.stringify(result.state, null, 2)}\n`);
  return block(result.reason);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const input = readHookInput();
  if (input.stop_hook_active) emit(null);
  try {
    emit(run(input));
  } catch (err) {
    emit(notice(`adr-sweep: could not run (${err.message}). The stop was not blocked.`));
  }
}
