#!/usr/bin/env node

/**
 * Stop hook: runs the `test` target of every project affected by the latest
 * work and blocks on failures.
 * - Base: HEAD's parent, so the HEAD commit counts, plus uncommitted and
 *   untracked changes (nx compares the base to the working tree). Earlier
 *   branch commits don't, which keeps the run short; CI tests the whole branch.
 * - Leaves out what CI already covers and the loop can't afford: the examples
 *   (tag `scope:examples` and every project under examples/), the packaging
 *   suite (tag `scope:packaging`: it packs first, which forces a Release build
 *   of the whole solution), and any project tagged `hook:skip`. Add `hook:skip`
 *   to a project.json's `tags` to take that project out of the hook.
 * - .NET test projects run with a minimal console logger, which the summary
 *   parsing below relies on, and without tests in the `RequiresDocker`
 *   category. Other test targets (vitest, node:test) run without either, since
 *   they reject `--logger`.
 * - No coverage is collected.
 * - nx can't list projects: says the check could not run, without blocking.
 * - No affected projects: skips entirely.
 * - All tests pass: a one-line systemMessage with the totals.
 * - Any test failures: blocks the stop with top-level `decision: "block"`, so the
 *   agent addresses failures before concluding.
 * - Timeout: kills the child and blocks with a partial-progress report so the
 *   agent knows tests did not complete.
 *
 * Reads stdin to check stop_hook_active and avoid infinite loops.
 * Self-manages a deadline from HOOK_TIMEOUT_SEC so a partial report is always
 * returned before the host kills the process.
 */

const { spawnSync, spawn } = require('child_process');
const readline = require('readline');
const { readHookInput, emit, block, notice, git, repoRoot: findRepoRoot } = require('./_stop-hook.cjs');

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

function buildProjectStatusTable({ affectedProjects, projectsStarted, projectsCompleted, timedOut }) {
  return affectedProjects
    .map((proj) => {
      if (projectsCompleted.has(proj)) {
        const r = projectsCompleted.get(proj);
        const icon = r.failed > 0 ? '✗' : '✓';
        return `  ${icon} ${proj.padEnd(48)} ${r.status} (${r.passed}/${r.total})`;
      }
      if (projectsStarted.has(proj)) {
        // Started but no dotnet summary: timed out mid-run, or a non-dotnet test target.
        return timedOut
          ? `  ○ ${proj.padEnd(48)} running (interrupted)`
          : `  ✓ ${proj.padEnd(48)} passed (no test summary)`;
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

/**
 * The hook result for a finished (or timed-out) test run: a top-level block on
 * failure or timeout, a systemMessage on success.
 */
function buildResult(run) {
  const { affectedProjects, projectsCompleted, outputLines, elapsedSec, budgetMs, timedOut, exitCode } = run;
  const counts = aggregateCounts(projectsCompleted);
  const countsDisplay = formatTestCounts(counts);
  const totalCount = affectedProjects.length;
  const statusTable = buildProjectStatusTable(run);

  if (timedOut) {
    return block([
      `nx affected test TIMED OUT after ${elapsedSec}s (budget: ${Math.round(budgetMs / 1000)}s).`,
      `Completed ${projectsCompleted.size}/${totalCount} test project(s) before deadline.`,
      '',
      'Project Status:',
      statusTable,
      '',
      'Partial Test Summary (completed projects only):',
      countsDisplay,
    ].join('\n'));
  }

  if (exitCode !== 0 || counts.failed > 0) {
    const failureBlocks = extractFailureBlocks(outputLines);
    const summary = failureBlocks.length > 0 ? failureBlocks : outputLines.slice(-50).join('\n');
    return block([
      `nx affected test FAILED (${totalCount} project(s): ${affectedProjects.join(', ')}) — address these failures before concluding.`,
      '',
      'Project Status:',
      statusTable,
      '',
      'Test Summary:',
      countsDisplay,
      '',
      summary,
    ].join('\n'));
  }

  return notice(
    `nx affected test: passed (${totalCount} project(s), ${counts.passed} test(s) passed, ${counts.skipped} skipped).`,
  );
}

// ---------------------------------------------------------------------------
// Affected projects
// ---------------------------------------------------------------------------

/**
 * nx project patterns the hook never tests. CI tests all of them.
 */
const EXCLUDED_PROJECTS = ['tag:scope:examples', 'examples/**', 'tag:scope:packaging', 'tag:hook:skip'];

/** The nx arguments that list the projects to test since `base`. */
function listingArgs(base) {
  return [
    'nx', 'show', 'projects', '--affected', `--base=${base}`, '--withTarget=test',
    `--exclude=${EXCLUDED_PROJECTS.join(',')}`, '--json',
  ];
}

/**
 * Projects with a `test` target affected since `base`, less the excluded ones.
 * Returns `{ projects }`, or `{ error }` when nx could not answer: a failed
 * listing is not an empty one.
 */
function listAffectedProjects(repoRoot, base) {
  const r = spawnSync('pnpm', listingArgs(base), { cwd: repoRoot, encoding: 'utf-8', timeout: 30000 });
  const tail = (text) => (text || '').trim().split('\n').slice(-10).join('\n');
  if (r.error) return { error: r.error.message };
  if (r.status !== 0) return { error: `\`pnpm nx show projects\` exited ${r.status}\n${tail(r.stderr || r.stdout)}` };
  try {
    const projects = JSON.parse(r.stdout || '[]');
    if (Array.isArray(projects)) return { projects };
  } catch (_) {
    // fall through to the error below
  }
  return { error: `\`pnpm nx show projects\` printed something other than a JSON list\n${tail(r.stdout)}` };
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

/**
 * The nx invocations that test `affectedProjects`: .NET projects with the
 * `dotnet test` arguments, every other project without them.
 */
function testRuns(affectedProjects, dotnet) {
  const run = (projects, extra) =>
    projects.length === 0
      ? []
      : [['nx', 'run-many', '-t', 'test', `--projects=${projects.join(',')}`, '--output-style=stream', ...extra]];
  return [
    ...run(affectedProjects.filter((p) => dotnet.has(p)), DOTNET_TEST_ARGS),
    ...run(affectedProjects.filter((p) => !dotnet.has(p)), []),
  ];
}

// ---------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------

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
 * The commit nx compares the working tree against: HEAD's parent, so the HEAD
 * commit and uncommitted work count, or HEAD itself when it is the first
 * commit.
 */
function affectedBase(root) {
  return git(root, ['rev-parse', '--verify', '--quiet', 'HEAD~1']) || 'HEAD';
}

function main() {
  const input = readHookInput();
  if (input.stop_hook_active) emit(null);

  let repoRoot;
  try {
    repoRoot = findRepoRoot(input);
  } catch (err) {
    emit(notice(`nx affected test: could not run (${err.message}).`));
  }

  const base = affectedBase(repoRoot);
  const baseNote = base === 'HEAD' ? 'HEAD' : "HEAD's parent";

  // Budget = hook timeout minus a safety buffer so we always return before the
  // host hard-kills the process. Each tool's hook config (Copilot's hooks.json,
  // Claude's settings.json) passes HOOK_TIMEOUT_SEC inline; falls back to 5min
  // if absent.
  const TIMEOUT_BUFFER_MS = 20_000;
  const hookTimeoutSec = Number(process.env.HOOK_TIMEOUT_SEC) || null;
  const budgetMs = hookTimeoutSec != null ? hookTimeoutSec * 1000 - TIMEOUT_BUFFER_MS : 5 * 60 * 1000;

  const listing = listAffectedProjects(repoRoot, base);
  if (listing.error) {
    emit(notice(
      `nx affected test: could not run — listing the affected projects failed, so no tests were checked.\n${listing.error}`,
    ));
  }
  const affectedProjects = listing.projects;

  if (affectedProjects.length === 0) {
    emit(notice(`nx affected test: skipped (no affected projects with test targets since ${baseNote}).`));
  }

  const run = {
    affectedProjects,
    projectsStarted: new Set(), // projects whose `test` task has started executing
    projectsCompleted: new Map(), // project → { status, passed, failed, skipped, total }
    outputLines: [], // all output lines, for failure block extraction
    budgetMs,
    timedOut: false,
  };
  const startTime = Date.now();

  function processLine(line) {
    run.outputLines.push(line);

    const taskStart = TASK_START_RE.exec(line);
    if (taskStart) {
      run.projectsStarted.add(taskStart[1]);
      return;
    }

    const summary = parseSummary(line);
    if (summary) {
      const { project, ...counts } = summary;
      run.projectsCompleted.set(project, counts);
    }
  }

  const pending = testRuns(affectedProjects, dotnetProjects(repoRoot));
  let child = null;
  let exitCode = 0;

  // Report at the deadline itself. Killing pnpm alone leaves nx and its test
  // hosts running with the output pipes open, so waiting for `close` would
  // outlast the host's timeout; each run gets its own process group instead,
  // and the whole group goes.
  const deadlineTimer = setTimeout(() => {
    run.timedOut = true;
    if (child) {
      try {
        process.kill(-child.pid, 'SIGTERM');
      } catch (_) {
        // already gone
      }
    }
    finish();
  }, budgetMs);

  const finish = () => {
    clearTimeout(deadlineTimer);
    const elapsedSec = Math.round((Date.now() - startTime) / 1000);
    emit(buildResult({ ...run, elapsedSec, exitCode }));
  };

  // The runs go one after another, so they share the deadline and the output.
  const next = () => {
    const args = pending.shift();
    if (!args || run.timedOut) return finish();
    child = spawn('pnpm', args, { cwd: repoRoot, detached: true });
    readline.createInterface({ input: child.stdout }).on('line', processLine);
    readline.createInterface({ input: child.stderr }).on('line', processLine);
    child.on('error', (err) => {
      clearTimeout(deadlineTimer);
      emit(notice(`nx affected test: could not run (${err.message}).`));
    });
    child.on('close', (code) => {
      if (exitCode === 0 && code !== 0) exitCode = code;
      next();
    });
  };
  next();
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
  DOTNET_TEST_ARGS,
};
