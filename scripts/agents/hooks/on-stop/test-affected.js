#!/usr/bin/env node

/**
 * Stop hook: runs the `test` target of every project affected by the latest
 * work and blocks on failures.
 * - Base: HEAD's parent, so the HEAD commit counts, plus uncommitted and
 *   untracked changes (nx compares the base to the working tree). Earlier
 *   branch commits don't, which keeps the run short; CI tests the whole branch.
 * - .NET test projects run with a minimal console logger, which the summary
 *   parsing below relies on. Other test targets (vitest, node:test) run without
 *   it, since they reject `--logger`.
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
 * Projects with a `test` target affected since `base`. Returns `{ projects }`, or
 * `{ error }` when nx could not answer: a failed listing is not an empty one.
 */
function listAffectedProjects(repoRoot, base) {
  const r = spawnSync(
    'pnpm',
    ['nx', 'show', 'projects', '--affected', `--base=${base}`, '--withTarget=test', '--json'],
    { cwd: repoRoot, encoding: 'utf-8', timeout: 30000 },
  );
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

const DOTNET_LOGGER = ['--logger', 'console;verbosity=minimal'];

/**
 * The nx invocations that test `affectedProjects`: .NET projects with the
 * minimal console logger, every other project without it.
 */
function testRuns(affectedProjects, dotnet) {
  const run = (projects, extra) =>
    projects.length === 0
      ? []
      : [['nx', 'run-many', '-t', 'test', `--projects=${projects.join(',')}`, '--output-style=stream', ...extra]];
  return [
    ...run(affectedProjects.filter((p) => dotnet.has(p)), DOTNET_LOGGER),
    ...run(affectedProjects.filter((p) => !dotnet.has(p)), []),
  ];
}

// ---------------------------------------------------------------------------
// Main
// ---------------------------------------------------------------------------

// "> nx run ProjectName:test [--logger ...] [[existing outputs match the cache]]"
// Matches all :test task lines regardless of trailing flags or cache marker.
const TASK_START_RE = /^>\s+nx run ([\w.-]+):test/;

// "Passed!  - Failed: 0, Passed: 30, Skipped: 0, Total: 30, Duration: 39 ms - ProjectName.dll (net10.0)"
// With --logger console;verbosity=minimal, NX strips the "ProjectName: " prefix from summary
// lines (both live and cached). The project name is recoverable from the dll filename at the end.
const SUMMARY_RE =
  /^(Passed!|Failed!)\s+-\s+Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+).*-\s+([\w.-]+)\.dll\b/;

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

    const summary = SUMMARY_RE.exec(line);
    if (summary) {
      const [, verdict, failed, passed, skipped, total, dllName] = summary;
      run.projectsCompleted.set(dllName, {
        status: verdict === 'Passed!' ? 'passed' : 'failed',
        failed: parseInt(failed, 10),
        passed: parseInt(passed, 10),
        skipped: parseInt(skipped, 10),
        total: parseInt(total, 10),
      });
    }
  }

  const pending = testRuns(affectedProjects, dotnetProjects(repoRoot));
  let child = null;
  let exitCode = 0;

  const deadlineTimer = setTimeout(() => {
    run.timedOut = true;
    if (child) child.kill('SIGTERM');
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
    child = spawn('pnpm', args, { cwd: repoRoot });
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

module.exports = { buildResult, extractFailureBlocks, testRuns, dotnetProjects, affectedBase };
