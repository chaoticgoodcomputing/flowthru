#!/usr/bin/env node

/**
 * Stop hook: checks that every changed C# `src/` project also has changes in
 * its mirror `tests/` project.
 *
 * Mapping convention:
 *   src/<category>/<ProjectName>  →  tests/<category>/<ProjectName>.Tests
 *
 * Rules:
 * - Only fires when src/ files have changed on this branch: from the merge-base
 *   with `main` to the working tree, plus untracked files, so committed branch
 *   work counts (HEAD when there is no `main`).
 * - Skipped for any src project whose tests/ mirror directory does not exist
 *   (no test project created yet — not our concern here).
 * - Only C# projects count: a src/<category>/<ProjectName> directory with a
 *   `.csproj` at its root. Docs, ADRs, scripts and TypeScript tools are
 *   skipped.
 * - tests/ directories with no src/ counterpart (helpers/, integration/) are
 *   ignored entirely — this is a one-way check from src to tests.
 * - Blocks with a per-project breakdown so the agent can justify or add tests.
 * - Allows the stop when `stop_hook_active` is set, so it blocks at most once in
 *   a row instead of looping.
 */

const fs = require('fs');
const path = require('path');
const { readHookInput, emit, block, notice, repoRoot: findRepoRoot, changedOnBranch } = require('./_stop-hook.cjs');

const input = readHookInput();
if (input.stop_hook_active) emit(null);

let repoRoot;
try {
  repoRoot = findRepoRoot(input);
} catch (err) {
  emit(notice(`test-coverage check: could not run (${err.message}).`));
}

// ---------------------------------------------------------------------------
// Collect files changed on this branch (committed, staged, unstaged, untracked)
// ---------------------------------------------------------------------------

const changedFiles = changedOnBranch(repoRoot);

if (changedFiles.length === 0) emit(null);

// ---------------------------------------------------------------------------
// Partition changed files by src project
// ---------------------------------------------------------------------------

// Map<"category/ProjectName", string[]>  (relative paths of changed files)
const srcProjectFiles = new Map();

for (const file of changedFiles) {
  // Must be under src/<category>/<ProjectName>/...
  const match = /^src\/([^/]+)\/([^/]+)\//.exec(file);
  if (!match) continue;

  const key = `${match[1]}/${match[2]}`;
  if (!srcProjectFiles.has(key)) srcProjectFiles.set(key, []);
  srcProjectFiles.get(key).push(file);
}

if (srcProjectFiles.size === 0) {
  emit(notice('test-coverage check: skipped (no src/ changes on this branch).'));
}

// ---------------------------------------------------------------------------
// For each changed src project, check for corresponding tests/ changes
// ---------------------------------------------------------------------------

// Projects whose tests/ mirror directory does not exist at all.
const missingSuite = []; // [{ srcProject, testProject, changedSrcFiles }]

// Projects whose mirror exists but has no corresponding changes.
const noTestChanges = []; // [{ srcProject, testProject, changedSrcFiles }]

// Only C# projects: those with a .csproj at their root.
function isCSharpProject(srcProject) {
  const dir = path.join(repoRoot, 'src', srcProject);
  try {
    return fs.readdirSync(dir).some((name) => name.endsWith('.csproj'));
  } catch {
    return false;
  }
}

for (const key of [...srcProjectFiles.keys()]) {
  if (!isCSharpProject(key)) srcProjectFiles.delete(key);
}

if (srcProjectFiles.size === 0) {
  emit(notice('test-coverage check: skipped (no C# src/ project changes on this branch).'));
}

for (const [srcProject, files] of srcProjectFiles) {
  const [category, projectName] = srcProject.split('/');
  const testProject = `${category}/${projectName}.Tests`;
  const testDir = path.join(repoRoot, 'tests', testProject);

  if (!fs.existsSync(testDir)) {
    missingSuite.push({ srcProject, testProject, changedSrcFiles: files });
    continue;
  }

  const testPrefix = `tests/${testProject}/`;
  const hasTestChanges = changedFiles.some((f) => f.startsWith(testPrefix));

  if (!hasTestChanges) {
    noTestChanges.push({ srcProject, testProject, changedSrcFiles: files });
  }
}

// ---------------------------------------------------------------------------
// Emit result
// ---------------------------------------------------------------------------

if (missingSuite.length === 0 && noTestChanges.length === 0) {
  const covered = [...srcProjectFiles.keys()]
    .map((p) => `  ✓ src/${p}`)
    .join('\n');
  emit(notice([
    `test-coverage check: passed (${srcProjectFiles.size} src project(s) have corresponding test changes).`,
    '',
    covered,
  ].join('\n')));
}

const report = [];

if (missingSuite.length > 0) {
  report.push(
    `${missingSuite.length} src project(s) have changes but no test suite exists — a tests/ mirror must be created.`,
    '',
  );
  for (const { srcProject, testProject, changedSrcFiles } of missingSuite) {
    report.push(`  ✗ src/${srcProject}  →  tests/${testProject}  (MISSING)`);
    for (const f of changedSrcFiles) report.push(`      ${f}`);
    report.push('');
  }
}

if (noTestChanges.length > 0) {
  report.push(
    `${noTestChanges.length} src project(s) have changes with no corresponding test changes.`,
    'For each project below, either add tests or explain why none are needed.',
    '',
  );
  for (const { srcProject, testProject, changedSrcFiles } of noTestChanges) {
    report.push(`  ○ src/${srcProject}  →  tests/${testProject}`);
    for (const f of changedSrcFiles) report.push(`      ${f}`);
    report.push('');
  }
}

emit(block(report.join('\n').trim()));
