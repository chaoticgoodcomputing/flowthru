#!/usr/bin/env node

/**
 * Stop hook: tests what changed since the last stop, plus whatever failed or
 * never finished last time, records coverage while it does, and blocks on
 * failures.
 *
 * Scope
 * - The working tree is snapshotted as a git tree when the hook starts. The
 *   tree last tested is pinned at refs/worktree/flowthru/last-stop, and the
 *   projects still owed a passing run (failed, timed out, never finished) are
 *   in `$(git rev-parse --git-path flowthru/stop-hook.json)`. Both belong to
 *   the worktree.
 * - The projects to test are those nx finds affected by the files that differ
 *   between the two trees (`--files`, not `--base`: with a base, nx also counts
 *   every file uncommitted against HEAD), plus the pending ones that still
 *   exist and aren't excluded.
 * - A changed Markdown file doesn't select .NET projects. nx counts it as a
 *   change to the project whose directory holds it, so a skill doc in
 *   Flowthru.Core would select nearly every test project, and no .NET test
 *   reads one. It still selects the other projects (docs, tests).
 * - The first stop in a worktree, or one after a change too large to list as
 *   files, uses HEAD's parent as the base instead: the last commit plus
 *   uncommitted and untracked work.
 * - After a run, the ref moves to the tree snapshotted at the start, so edits
 *   made during the run are tested next time, and the pending list becomes the
 *   projects that did not pass. When the projects could not be listed, or the
 *   tests could not be started, nothing is recorded.
 * - Leaves out what CI already covers and the loop can't afford: the examples
 *   (tag `scope:examples` and every project under examples/), the packaging
 *   suite (tag `scope:packaging`: it packs first, which forces a Release build
 *   of the whole solution), and any project tagged `hook:skip`. Add `hook:skip`
 *   to a project.json's `tags` to take that project out of the hook.
 *
 * Running
 * - The library test projects the coverage runner measures (the *.Tests
 *   projects under tests/core, tests/extensions and tests/misc in
 *   Flowthru.slnx) run through scripts/coverage-runner/run.mjs after one
 *   solution build, without tests in the `RequiresDocker` category. Each stop
 *   so leaves a partial coverage run in dist/coverage/runs, which a coverage
 *   report stacks with earlier runs. Results come from the run's manifest.json
 *   and failure details from each entry's console.log.
 * - When another coverage run in this worktree holds the runner's lock, or the
 *   runner can't start, those projects run through `nx run-many -t test`
 *   instead, without coverage, and the notice says so.
 * - Every other project runs through `nx run-many -t test`: .NET projects with
 *   a minimal console logger (which the summary parsing below relies on) and
 *   the `RequiresDocker` filter; other targets (vitest, node:test) without
 *   either, since they reject `--logger`.
 * - nx can't list projects: says the check could not run, without blocking.
 * - Nothing to test: skips with a notice.
 * - All tests pass: a one-line systemMessage with the totals.
 * - Any test failures: blocks the stop with top-level `decision: "block"`, so the
 *   agent addresses failures before concluding.
 * - Timeout: SIGTERMs the running step's process group (the coverage runner
 *   then closes its manifest as interrupted), SIGKILLs it a few seconds later,
 *   and blocks with a partial-progress report so the agent knows tests did not
 *   complete.
 *
 * Reads stdin to check stop_hook_active and avoid infinite loops.
 * Self-manages a deadline from HOOK_TIMEOUT_SEC so a partial report is always
 * returned before the host kills the process.
 */

const { spawnSync, spawn } = require('child_process');
const fs = require('fs');
const os = require('os');
const path = require('path');
const readline = require('readline');
const { pathToFileURL } = require('url');
const { readHookInput, emit, block, notice, git, repoRoot: findRepoRoot } = require('./_stop-hook.cjs');

const COVERAGE_RUNNER_DIR = path.resolve(__dirname, '..', '..', '..', 'coverage-runner');

/** The tree last tested in this worktree. */
const LAST_STOP_REF = 'refs/worktree/flowthru/last-stop';

/**
 * Past this many changed files (or this many characters of them joined), the
 * scope falls back to HEAD's parent rather than one `--files` argument: such a
 * change (a branch switch, a rebase) touches nearly every project anyway, and
 * Linux caps one argument at 128 KiB.
 */
const MAX_FILES = 500;
const MAX_FILES_CHARS = 64 * 1024;

/** Exit code of the coverage runner when --no-wait finds its lock held. */
const RUNNER_LOCK_HELD = 75;

/** After SIGTERM at the deadline, how long a step gets before SIGKILL. */
const KILL_GRACE_MS = 5_000;

// ---------------------------------------------------------------------------
// Helpers
// ---------------------------------------------------------------------------

/**
 * Format aggregated test counts for display.
 */
function formatTestCounts(counts) {
  return [
    `Passed:       ${counts.passed}`,
    `Failed:       ${counts.failed}`,
    `Skipped:      ${counts.skipped}`,
    `Inconclusive: ${counts.inconclusive}`,
    `Total:        ${counts.total}`,
  ].join('\n');
}

/**
 * Extract full failure blocks from collected output lines.
 * NX stream mode prefixes lines with "ProjectName: " — strip that before matching.
 * A block starts with an indented "Failed <TestName>" line and continues until
 * the next dotnet summary line.
 */
function extractFailureBlocks(lines) {
  const resultLines = [];
  let capturing = false;

  for (const line of lines) {
    // Strip the "ProjectName: " prefix that NX adds in stream mode.
    const stripped = line.replace(/^[\w.-]+:\s+/, '');

    if (/^\s+Failed\s+\S/.test(stripped)) {
      if (resultLines.length > 0) resultLines.push('');
      capturing = true;
      resultLines.push(stripped);
    } else if (capturing) {
      if (/^(Failed!|Passed!)\s+-\s+Failed:/.test(stripped.trim())) {
        capturing = false;
      } else {
        resultLines.push(stripped);
      }
    }
  }

  return resultLines.join('\n').trim();
}

function buildProjectStatusTable({ projects, projectsStarted, projectsCompleted, timedOut }) {
  return projects
    .map((proj) => {
      if (projectsCompleted.has(proj)) {
        const r = projectsCompleted.get(proj);
        const icon = r.status === 'passed' ? '✓' : '✗';
        return `  ${icon} ${proj.padEnd(48)} ${r.status} (${r.passed}/${r.total})`;
      }
      if (projectsStarted.has(proj)) {
        return timedOut
          ? `  ○ ${proj.padEnd(48)} running (interrupted)`
          : `  ✗ ${proj.padEnd(48)} did not finish`;
      }
      return `  - ${proj.padEnd(48)} not started`;
    })
    .join('\n');
}

function aggregateCounts(projectsCompleted) {
  const counts = { passed: 0, failed: 0, skipped: 0, total: 0, inconclusive: 0 };
  for (const r of projectsCompleted.values()) {
    counts.passed += r.passed;
    counts.failed += r.failed;
    counts.skipped += r.skipped;
    counts.total += r.total;
  }
  counts.inconclusive = counts.total - counts.passed - counts.failed - counts.skipped;
  return counts;
}

// ---------------------------------------------------------------------------
// Result building
// ---------------------------------------------------------------------------

/** The projects of a run that still owe a passing result: failed, interrupted or never run. */
function pendingAfter({ projects, projectsCompleted }) {
  return projects.filter((p) => projectsCompleted.get(p)?.status !== 'passed');
}

/**
 * The hook result for a finished (or timed-out) test run: a top-level block on
 * failure or timeout, a systemMessage on success.
 *
 * run: { projects, projectsStarted, projectsCompleted (project → { status:
 * 'passed' | 'failed', passed, failed, skipped, total }), failures (failure
 * detail text), stepFailed (a step failed in a way no project accounts for),
 * scopeNote, notes, elapsedSec, budgetMs, timedOut }.
 */
function buildResult(run) {
  const { projects, projectsCompleted, failures = [], elapsedSec, budgetMs, timedOut } = run;
  const counts = aggregateCounts(projectsCompleted);
  const countsDisplay = formatTestCounts(counts);
  const totalCount = projects.length;
  const statusTable = buildProjectStatusTable(run);
  const scope = run.scopeNote ? ` ${run.scopeNote}` : '';
  const notes = (run.notes ?? []).filter(Boolean);
  const noteLines = notes.length ? ['', ...notes] : [];

  if (timedOut) {
    return block([
      `affected tests TIMED OUT after ${elapsedSec}s (budget: ${Math.round(budgetMs / 1000)}s).`,
      `Completed ${[...projectsCompleted.keys()].filter((p) => projects.includes(p)).length}/${totalCount} test project(s) before deadline; the rest run again at the next stop.`,
      '',
      'Project Status:',
      statusTable,
      '',
      'Partial Test Summary (completed projects only):',
      countsDisplay,
      ...noteLines,
    ].join('\n'));
  }

  if (pendingAfter(run).length > 0 || run.stepFailed) {
    return block([
      `affected tests FAILED (${totalCount} project(s)${scope}: ${projects.join(', ')}) — address these failures before concluding.`,
      '',
      'Project Status:',
      statusTable,
      '',
      'Test Summary:',
      countsDisplay,
      ...noteLines,
      '',
      failures.join('\n\n').trim(),
    ].join('\n').trimEnd());
  }

  return notice(
    [
      `affected tests: passed (${totalCount} project(s)${scope}, ${counts.passed} test(s) passed, ${counts.skipped} skipped).`,
      ...notes,
    ].join(' '),
  );
}

// ---------------------------------------------------------------------------
// nx
// ---------------------------------------------------------------------------

/**
 * nx project patterns the hook never tests. CI tests all of them.
 */
const EXCLUDED_PROJECTS = ['tag:scope:examples', 'examples/**', 'tag:scope:packaging', 'tag:hook:skip'];

/**
 * The nx arguments that list the projects to test: those affected by `files`
 * (repo-relative paths, deletions included), or since the commit `base`, or,
 * with neither, every project with a test target.
 */
function listingArgs({ base, files } = {}) {
  const scope = files ? [`--affected`, `--files=${files.join(',')}`] : base ? ['--affected', `--base=${base}`] : [];
  return [
    'nx', 'show', 'projects', ...scope, '--withTarget=test',
    `--exclude=${EXCLUDED_PROJECTS.join(',')}`, '--json',
  ];
}

/**
 * How to run nx in `repoRoot`: node on the workspace's own nx, which is what
 * `pnpm nx` runs, without pnpm's half-second start-up. The daemon is off so a
 * hook never waits on, or leaves behind, a background server.
 */
function nxCommand(repoRoot, args) {
  return {
    cmd: process.execPath,
    args: [path.join(repoRoot, 'node_modules', 'nx', 'bin', 'nx.js'), ...args.slice(args[0] === 'nx' ? 1 : 0)],
    env: { ...process.env, NX_DAEMON: 'false', NX_TUI: 'false' },
  };
}

/**
 * Projects nx lists for `scope` (see listingArgs). Returns `{ projects }`, or
 * `{ error }` when nx could not answer: a failed listing is not an empty one.
 */
function listProjects(repoRoot, scope) {
  const { cmd, args, env } = nxCommand(repoRoot, listingArgs(scope));
  const r = spawnSync(cmd, args, { cwd: repoRoot, encoding: 'utf-8', timeout: 30000, env, maxBuffer: 16 * 1024 * 1024 });
  const tail = (text) => (text || '').trim().split('\n').slice(-10).join('\n');
  if (r.error) return { error: r.error.message };
  if (r.status !== 0) return { error: `\`nx show projects\` exited ${r.status}\n${tail(r.stderr || r.stdout)}` };
  try {
    const projects = JSON.parse(r.stdout || '[]');
    if (Array.isArray(projects)) return { projects };
  } catch (_) {
    // fall through to the error below
  }
  return { error: `\`nx show projects\` printed something other than a JSON list\n${tail(r.stdout)}` };
}

/**
 * Names of the repo's .NET projects. The nx dotnet plugin names a project after
 * its `.csproj`, and the projects that wrap a `.csproj` in a `project.json` keep
 * that name and forward their arguments to `dotnet test`.
 */
function dotnetProjects(repoRoot) {
  const r = spawnSync('git', ['ls-files', '-z', '--', '*.csproj'], { cwd: repoRoot, encoding: 'utf-8' });
  if (r.status !== 0) return new Set();
  return new Set(
    r.stdout
      .split('\0')
      .filter((p) => p !== '')
      .map((p) => p.slice(p.lastIndexOf('/') + 1).replace(/\.csproj$/, '')),
  );
}

/**
 * Passed through nx to `dotnet test`. nx joins forwarded arguments into one
 * shell command; it quotes a `--key=value` whose value holds shell
 * metacharacters, but not a bare value, so `--logger console;verbosity=minimal`
 * as two arguments ends the command at the `;`. Hence the `=` form.
 */
const DOTNET_TEST_ARGS = ['--logger=console;verbosity=minimal', '--filter=TestCategory!=RequiresDocker'];

/** The test filter the coverage runner forwards to every `dotnet test`. */
const COVERAGE_FILTER = 'TestCategory!=RequiresDocker';

/**
 * The nx invocations that test `projects`: .NET projects with the `dotnet test`
 * arguments, every other project without them.
 */
function testRuns(projects, dotnet) {
  const run = (subset, extra) =>
    subset.length === 0
      ? []
      : [['nx', 'run-many', '-t', 'test', `--projects=${subset.join(',')}`, '--output-style=stream', ...extra]];
  return [
    ...run(projects.filter((p) => dotnet.has(p)), DOTNET_TEST_ARGS),
    ...run(projects.filter((p) => !dotnet.has(p)), []),
  ];
}

// "> nx run ProjectName:test [--logger=... --filter=...] [[existing outputs match the cache]]"
// Matches all :test task lines regardless of trailing flags or cache marker.
const TASK_START_RE = /^>\s+nx run ([\w.-]+):test/;

// The dotnet test summary comes in two shapes:
//   cached: "Passed!  - Failed: 0, Passed: 30, Skipped: 0, Total: 30, Duration: 39 ms - Foo.Tests.dll (net10.0)"
//   live:   "Foo.Tests: Passed!  - Failed: 0, Passed: 30, Skipped: 0, Total: 30, Duration: 39 ms"
//           "Foo.Tests:  - Foo.Tests.dll (net10.0)"
// nx prefixes live lines with the project name and the summary wraps before the
// dll name, so the project is the dll name when it's on the line, else the prefix.
const SUMMARY_RE =
  /^(Passed!|Failed!)\s+-\s+Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)(?:.*-\s+([\w.-]+)\.dll\b)?/;
const PROJECT_PREFIX_RE = /^([\w.-]+):\s+/;

/**
 * The project and counts in a dotnet test summary line, or `null` for any other
 * line.
 */
function parseSummary(line) {
  const prefix = PROJECT_PREFIX_RE.exec(line);
  const summary = SUMMARY_RE.exec(prefix ? line.slice(prefix[0].length) : line);
  if (!summary) return null;
  const [, verdict, failed, passed, skipped, total, dllName] = summary;
  const project = dllName || prefix?.[1];
  if (!project) return null;
  return {
    project,
    status: verdict === 'Passed!' ? 'passed' : 'failed',
    failed: parseInt(failed, 10),
    passed: parseInt(passed, 10),
    skipped: parseInt(skipped, 10),
    total: parseInt(total, 10),
  };
}

/**
 * "- Foo.Tests:test" or "- docs:_test:link-audit", listed under nx's closing
 * "Failed tasks:" and "Tasks not run because their dependencies failed"
 * headings.
 */
const TASK_LIST_ITEM_RE = /^\s*-\s+([\w.@/-]+):[\w:".-]+\s*$/;

// ---------------------------------------------------------------------------
// Coverage runner
// ---------------------------------------------------------------------------

/** The library test projects the coverage runner measures by default, by name. */
async function coverageUniverse(repoRoot) {
  try {
    const { libraryTestProjects } = await import(pathToFileURL(path.join(COVERAGE_RUNNER_DIR, 'lib.mjs')).href);
    return new Set(libraryTestProjects(fs.readFileSync(path.join(repoRoot, 'Flowthru.slnx'), 'utf8')).map((p) => p.name));
  } catch (_) {
    return new Set();
  }
}

/** Concurrent test processes: about half the cores, at most 6, past which a stop run got no faster. */
function coverageJobs(cpuCount = os.cpus().length) {
  return Math.max(1, Math.min(6, Math.floor(cpuCount / 2)));
}

/** The coverage runner's arguments for `projects`; the build happens before it. */
function coverageRunnerArgs(projects, jobs = coverageJobs()) {
  return [
    '--projects', projects.join(','),
    '--examples', 'none',
    '--filter', COVERAGE_FILTER,
    '--jobs', String(jobs),
    '--no-build',
    '--no-wait',
  ];
}

/** Whether another live process holds the coverage runner's lock in `repoRoot`. */
function coverageLockHeld(repoRoot) {
  let pid;
  try {
    pid = Number(fs.readFileSync(path.join(repoRoot, 'dist', 'coverage', '.run.lock'), 'utf8'));
  } catch (_) {
    return false;
  }
  if (!Number.isInteger(pid) || pid <= 0) return false;
  try {
    process.kill(pid, 0);
    return true;
  } catch (err) {
    return err.code === 'EPERM';
  }
}

// "[coverage 12:00:00] run <id>", "dir <path>", "→ Name", "✓ Name  tests {...}  lines ..."
const RUNNER_LINE_RE = /^\[coverage [\d:]+\] (.*)$/;

/** What one line of the runner's stdout says: { runId } | { runDir } | { started } | { completed, ok, byOutcome } | null. */
function parseRunnerLine(line) {
  const m = RUNNER_LINE_RE.exec(line);
  if (!m) return null;
  const msg = m[1];
  let x;
  if ((x = /^run (\S+)$/.exec(msg))) return { runId: x[1] };
  if ((x = /^dir (\S+)$/.exec(msg))) return { runDir: x[1] };
  if ((x = /^→ (\S+)$/.exec(msg))) return { started: x[1] };
  if ((x = /^([✓✗]) (\S+)\s+tests (\{[^}]*\})/.exec(msg))) {
    let byOutcome = {};
    try {
      byOutcome = JSON.parse(x[3]);
    } catch (_) {
      // counts unknown
    }
    return { completed: x[2], ok: x[1] === '✓', byOutcome };
  }
  return null;
}

/** Test counts from a TRX outcome tally. */
function countsFromOutcomes(byOutcome = {}) {
  const total = Object.values(byOutcome).reduce((a, b) => a + b, 0);
  const passed = byOutcome.Passed ?? 0;
  const failed = (byOutcome.Failed ?? 0) + (byOutcome.Error ?? 0) + (byOutcome.Timeout ?? 0) + (byOutcome.Aborted ?? 0);
  return { passed, failed, skipped: total - passed - failed, total };
}

/**
 * Runner error codes that mean the tests failed or could not be checked. The
 * rest (an empty or untrustworthy report, a test project with nothing left
 * after the filter, ...) concern the coverage measurement only: the tests
 * passed, but the entry adds nothing to the coverage report.
 */
const TEST_ERROR_CODES = new Set(['tests-failed', 'timeout', 'trx-missing', 'dotnet-test-exit', 'output-missing', 'collector-missing']);

/**
 * The hook's view of a finished coverage run's manifest: per-project results,
 * failure details (from each failed entry's console.log, else its TRX
 * summary), and the entries whose coverage was not usable although their
 * tests passed.
 */
function resultsFromManifest(manifest, runDir, root = process.cwd()) {
  const completed = new Map();
  const failures = [];
  const coverageOnly = [];
  for (const r of manifest.results ?? []) {
    if (r.kind !== 'project') continue;
    const codes = (r.errors ?? []).map((e) => e.code);
    const testsFailed = codes.some((c) => TEST_ERROR_CODES.has(c));
    completed.set(r.name, { status: testsFailed ? 'failed' : 'passed', ...countsFromOutcomes(r.tests?.by_outcome) });
    if (!testsFailed) {
      if (codes.length) coverageOnly.push(`${r.name} (${codes.join(', ')})`);
      continue;
    }
    let detail = '';
    if (r.console_log) {
      try {
        detail = extractFailureBlocks(fs.readFileSync(path.join(runDir, r.console_log), 'utf8').split('\n'));
      } catch (_) {
        // no console log
      }
    }
    if (!detail) {
      const tests = (r.tests?.not_passed ?? []).filter((t) => t.outcome !== 'NotExecuted' && t.outcome !== 'Inconclusive');
      detail = [
        ...(r.errors ?? []).map((e) => `  ${e.code}: ${e.message}`),
        ...tests.slice(0, 20).map((t) => `  Failed ${t.name}${t.message ? `\n    ${t.message}` : ''}`),
      ].join('\n');
    }
    const log = r.console_log ? ` (${path.relative(root, path.join(runDir, r.console_log))})` : '';
    failures.push(`${r.name}${log}:\n${detail}`);
  }
  return { completed, failures, coverageOnly };
}

// ---------------------------------------------------------------------------
// State: the tree last tested and the projects still pending
// ---------------------------------------------------------------------------

function statePath(repoRoot) {
  const p = git(repoRoot, ['rev-parse', '--path-format=absolute', '--git-path', 'flowthru/stop-hook.json']);
  return p ? path.resolve(repoRoot, p) : null;
}

/** The pending projects recorded at the last stop (empty when there is no state). */
function readPending(repoRoot) {
  try {
    const state = JSON.parse(fs.readFileSync(statePath(repoRoot), 'utf8'));
    return Array.isArray(state.pending) ? state.pending.filter((p) => typeof p === 'string') : [];
  } catch (_) {
    return [];
  }
}

/** Records `tree` as tested and `pending` as still owed a passing run. */
function writeState(repoRoot, snap, tree, pending) {
  snap.keepTree(repoRoot, LAST_STOP_REF, tree, 'flowthru stop hook: last tested tree');
  const file = statePath(repoRoot);
  fs.mkdirSync(path.dirname(file), { recursive: true });
  const tmp = `${file}.tmp-${process.pid}`;
  fs.writeFileSync(tmp, JSON.stringify({ tree, pending: [...new Set(pending)].sort(), updated_at: new Date().toISOString() }, null, 2) + '\n');
  fs.renameSync(tmp, file);
}

/**
 * The commit nx compares the working tree against when there is no last stop:
 * HEAD's parent, so the HEAD commit and uncommitted work count, or HEAD itself
 * when it is the first commit.
 */
function affectedBase(root) {
  return git(root, ['rev-parse', '--verify', '--quiet', 'HEAD~1']) || 'HEAD';
}

/**
 * The projects `scope` affects (see listProjects), without the .NET projects
 * that only its Markdown files select.
 */
function affectedProjects(repoRoot, scope) {
  const listing = listProjects(repoRoot, scope);
  if (listing.error || !scope.files) return listing;
  const code = scope.files.filter((f) => !f.endsWith('.md'));
  const dotnet = dotnetProjects(repoRoot);
  if (code.length === scope.files.length || !listing.projects.some((p) => dotnet.has(p))) return listing;
  const fromCode = code.length > 0 ? listProjects(repoRoot, { files: code }) : { projects: [] };
  if (fromCode.error) return fromCode;
  return { projects: listing.projects.filter((p) => !dotnet.has(p) || fromCode.projects.includes(p)) };
}

/**
 * What to list: `{ files }` changed since the last tested tree, or `{ base }`
 * on the first stop in this worktree or after a change too large to pass as
 * files. `note` describes the scope for the messages.
 */
function chooseScope(root, snap, lastTree, tree) {
  const base = () => affectedBase(root);
  const baseNote = (b) => (b === 'HEAD' ? 'HEAD' : "HEAD's parent");
  if (!lastTree) {
    const b = base();
    return { base: b, note: `since ${baseNote(b)} (first stop in this worktree)` };
  }
  const files = snap.changedFiles(root, lastTree, tree);
  if (files.length > MAX_FILES || files.join(',').length > MAX_FILES_CHARS || files.some((f) => f.includes(','))) {
    const b = base();
    return { base: b, note: `since ${baseNote(b)} (${files.length} files changed since the last stop, too many to list)` };
  }
  return { files, note: 'changed since the last stop' };
}

// ---------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------

async function main() {
  const input = readHookInput();
  if (input.stop_hook_active) emit(null);

  const couldNotRun = (why) => emit(notice(`affected tests: could not run (${why}).`));

  let repoRoot;
  try {
    repoRoot = findRepoRoot(input);
  } catch (err) {
    couldNotRun(err.message);
  }

  // Budget = hook timeout minus a safety buffer so we always return before the
  // host hard-kills the process. Each tool's hook config (Copilot's hooks.json,
  // Claude's settings.json) passes HOOK_TIMEOUT_SEC inline; falls back to 5min
  // if absent.
  const TIMEOUT_BUFFER_MS = 20_000;
  const hookTimeoutSec = Number(process.env.HOOK_TIMEOUT_SEC) || null;
  const budgetMs = hookTimeoutSec != null ? hookTimeoutSec * 1000 - TIMEOUT_BUFFER_MS : 5 * 60 * 1000;
  const startTime = Date.now();

  let snap;
  let tree;
  let lastTree;
  try {
    snap = await import(pathToFileURL(path.join(COVERAGE_RUNNER_DIR, 'snapshot.mjs')).href);
    tree = snap.snapshotTree(repoRoot);
    lastTree = snap.treeAt(repoRoot, LAST_STOP_REF);
  } catch (err) {
    couldNotRun(`snapshotting the working tree failed: ${err.message}`);
  }
  const record = (pending) => {
    try {
      writeState(repoRoot, snap, tree, pending);
      return null;
    } catch (err) {
      return `The stop hook could not record what it tested (${err.message}), so the next stop tests the same changes again.`;
    }
  };

  const scope = chooseScope(repoRoot, snap, lastTree, tree);
  let affected = [];
  if (!scope.files || scope.files.length > 0) {
    const listing = affectedProjects(repoRoot, scope);
    if (listing.error) {
      emit(notice(`affected tests: could not run — listing the affected projects failed, so no tests were checked.\n${listing.error}`));
    }
    affected = listing.projects;
  }
  let pending = readPending(repoRoot).filter((p) => !affected.includes(p));
  if (pending.length > 0) {
    const all = listProjects(repoRoot, {});
    if (all.error) {
      emit(notice(`affected tests: could not run — listing the projects failed, so no tests were checked.\n${all.error}`));
    }
    pending = pending.filter((p) => all.projects.includes(p));
  }
  const projects = [...affected, ...pending];
  const scopeNote = !pending.length
    ? scope.note
    : affected.length
      ? `${scope.note} or pending from the last stop`
      : 'pending from the last stop';

  if (projects.length === 0) {
    const failedToRecord = record([]);
    emit(notice([`affected tests: skipped (no projects with test targets ${scope.note}).`, failedToRecord].filter(Boolean).join(' ')));
  }

  const run = {
    projects,
    scopeNote,
    projectsStarted: new Set(),
    projectsCompleted: new Map(),
    failures: [],
    notes: [],
    budgetMs,
    timedOut: false,
  };

  // Which step runs which projects.
  const dotnet = dotnetProjects(repoRoot);
  const universe = await coverageUniverse(repoRoot);
  const runnerScript = path.join(repoRoot, 'scripts', 'coverage-runner', 'run.mjs');
  let measured = projects.filter((p) => universe.has(p) && dotnet.has(p));
  let viaNx = projects.filter((p) => !measured.includes(p));
  if (measured.length > 0 && !fs.existsSync(runnerScript)) {
    run.notes.push('No coverage was recorded: this checkout has no coverage runner.');
    viaNx = projects;
    measured = [];
  } else if (measured.length > 0 && coverageLockHeld(repoRoot)) {
    run.notes.push('No coverage was recorded: another coverage run in this worktree holds dist/coverage/.run.lock, so the tests ran through nx.');
    viaNx = projects;
    measured = [];
  }

  // One step at a time; they share the deadline.
  let current = null; // { child, onDeadline }
  let finished = false;
  const finish = () => {
    if (finished) return;
    finished = true;
    clearTimeout(deadlineTimer);
    const elapsedSec = Math.round((Date.now() - startTime) / 1000);
    const failedToRecord = record(pendingAfter(run));
    if (failedToRecord) run.notes.push(failedToRecord);
    emit(buildResult({ ...run, elapsedSec }));
  };

  // At the deadline: SIGTERM the step's process group (the coverage runner
  // closes its manifest on SIGTERM), SIGKILL it if it is still there a few
  // seconds later, then report. Each step has its own process group: killing
  // the direct child alone would leave nx and its test hosts running with the
  // output pipes open.
  const deadlineTimer = setTimeout(() => {
    run.timedOut = true;
    if (!current) return finish();
    const { child, onDeadline } = current;
    const signal = (sig) => {
      try {
        process.kill(-child.pid, sig);
      } catch (_) {
        // already gone
      }
    };
    signal('SIGTERM');
    const killTimer = setTimeout(() => {
      signal('SIGKILL');
      finish();
    }, KILL_GRACE_MS);
    child.on('close', () => {
      clearTimeout(killTimer);
      if (onDeadline) onDeadline();
      finish();
    });
  }, budgetMs);

  /** Spawns one step in its own process group; resolves with its exit code once it closes (never after the deadline). */
  const step = (cmd, args, { env, onLine, onDeadline } = {}) =>
    new Promise((resolve) => {
      const child = spawn(cmd, args, { cwd: repoRoot, detached: true, env: env ?? process.env });
      current = { child, onDeadline };
      readline.createInterface({ input: child.stdout }).on('line', onLine);
      readline.createInterface({ input: child.stderr }).on('line', onLine);
      child.on('error', (err) => {
        clearTimeout(deadlineTimer);
        couldNotRun(err.message);
      });
      child.on('close', (code) => {
        current = null;
        if (!run.timedOut) resolve(code);
      });
    });

  // 1. The measured projects: one solution build, then the coverage runner.
  if (measured.length > 0) {
    const buildLines = [];
    const build = nxCommand(repoRoot, ['nx', 'run', 'flowthru:build-solution', '--output-style=stream']);
    const buildCode = await step(build.cmd, build.args, { env: build.env, onLine: (l) => buildLines.push(l) });
    if (buildCode !== 0) {
      const errors = [...new Set(buildLines.filter((l) => /\berror [A-Z]+\d+\b/.test(l)).map((l) => l.replace(/^[\w.-]+:\s+/, '').trim()))];
      run.failures.push(`The solution build failed, so ${measured.join(', ')} did not run:\n${(errors.length ? errors.slice(0, 30) : buildLines.slice(-40)).join('\n')}`);
      viaNx = viaNx.filter((p) => !dotnet.has(p)); // they would fail to build too
    } else {
      const progress = { runId: null, runDir: null, completed: new Map() };
      const stderrTail = [];
      const onLine = (line) => {
        const x = parseRunnerLine(line);
        if (!x) {
          stderrTail.push(line);
          if (stderrTail.length > 20) stderrTail.shift();
          return;
        }
        if (x.runId) progress.runId = x.runId;
        if (x.runDir) progress.runDir = path.resolve(repoRoot, x.runDir);
        if (x.started) run.projectsStarted.add(x.started);
        if (x.completed) {
          // Provisional, from the log line; the manifest decides once the run ends.
          run.projectsCompleted.set(x.completed, { status: x.ok ? 'passed' : 'failed', ...countsFromOutcomes(x.byOutcome) });
        }
      };
      const runnerNote = () => progress.runId && run.notes.push(`Coverage run: dist/coverage/runs/${progress.runId}.`);
      const code = await step(process.execPath, [runnerScript, ...coverageRunnerArgs(measured)], { onLine, onDeadline: runnerNote });
      const manifestFile = progress.runDir && path.join(progress.runDir, 'manifest.json');
      let manifest = null;
      try {
        manifest = JSON.parse(fs.readFileSync(manifestFile, 'utf8'));
      } catch (_) {
        // no manifest: the runner never got as far as starting a run
      }
      if (manifest && manifest.status !== 'running') {
        const { completed, failures, coverageOnly } = resultsFromManifest(manifest, progress.runDir, repoRoot);
        for (const [p, r] of completed) run.projectsCompleted.set(p, r);
        run.failures.push(...failures);
        for (const e of manifest.errors ?? []) run.failures.push(`coverage run ${e.code}: ${e.message}`);
        runnerNote();
        if (coverageOnly.length) run.notes.push(`Tests passed but coverage was not usable for: ${coverageOnly.join('; ')}.`);
      } else if (manifest) {
        // The runner died mid-run; the projects its log reported stand.
        run.stepFailed = true;
        run.failures.push(`The coverage runner exited ${code} before finishing run ${progress.runId}:\n${stderrTail.slice(-10).join('\n')}`);
      } else {
        const why = code === RUNNER_LOCK_HELD
          ? 'another coverage run in this worktree took dist/coverage/.run.lock'
          : `the coverage runner exited ${code} without a run${stderrTail.length ? `: ${stderrTail.slice(-3).join(' / ')}` : ''}`;
        run.notes.push(`No coverage was recorded: ${why}, so the tests ran through nx.`);
        viaNx = [...measured, ...viaNx];
      }
    }
  }

  // 2. Everything else through nx, one invocation after another.
  for (const args of testRuns(viaNx, dotnet)) {
    if (run.timedOut) break;
    const runProjects = args.find((a) => a.startsWith('--projects=')).slice('--projects='.length).split(',');
    const lines = [];
    const failedTasks = new Set(); // projects with a failed task
    const notRun = new Set(); // projects with a task skipped for a failed dependency
    let section = null;
    const onLine = (line) => {
      lines.push(line);
      const taskStart = TASK_START_RE.exec(line);
      if (taskStart) run.projectsStarted.add(taskStart[1]);
      const summary = parseSummary(line);
      if (summary) {
        const { project, ...counts } = summary;
        run.projectsCompleted.set(project, counts);
      }
      if (/^\s*Failed tasks:/.test(line)) section = failedTasks;
      else if (/^\s*Tasks not run because/.test(line)) section = notRun;
      else if (section) {
        const task = TASK_LIST_ITEM_RE.exec(line);
        if (task) section.add(task[1]);
      }
    };
    const nx = nxCommand(repoRoot, args);
    const code = await step(nx.cmd, nx.args, { env: nx.env, onLine });
    // A project with no dotnet summary (a non-.NET target, or a .NET one
    // whose tests never ran): failed when nx lists one of its tasks as failed;
    // passed when nx succeeded, or when nx listed the failures and none of
    // this project's tasks is among them or among those it did not run;
    // otherwise it did not finish.
    const none = { passed: 0, failed: 0, skipped: 0, total: 0 };
    for (const p of runProjects) {
      if (run.projectsCompleted.has(p)) continue;
      if (failedTasks.has(p)) run.projectsCompleted.set(p, { status: 'failed', ...none });
      else if (code === 0 || (failedTasks.size > 0 && !notRun.has(p))) {
        run.projectsCompleted.set(p, { status: 'passed', ...none });
      }
    }
    if (code !== 0) {
      run.stepFailed = true;
      const blocks = extractFailureBlocks(lines);
      run.failures.push(blocks.length > 0 ? blocks : lines.slice(-50).join('\n'));
    }
  }

  finish();
}

if (require.main === module) main();

module.exports = {
  buildResult,
  extractFailureBlocks,
  testRuns,
  dotnetProjects,
  affectedBase,
  listingArgs,
  parseSummary,
  parseRunnerLine,
  resultsFromManifest,
  coverageRunnerArgs,
  coverageJobs,
  chooseScope,
  pendingAfter,
  DOTNET_TEST_ARGS,
  LAST_STOP_REF,
  MAX_FILES,
};
