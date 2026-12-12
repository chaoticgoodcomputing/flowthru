/**
 * The Stop hooks run in the session's current directory, which can be any
 * subdirectory of the repo (or outside it). Each hook must find the repo root
 * itself and behave the same from anywhere.
 */

import assert from 'node:assert/strict';
import { existsSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { makeRepo, runHook } from './_test-repo.mjs';

const hook = (name) => fileURLToPath(new URL(`./${name}`, import.meta.url));
const ADR_SWEEP = hook('adr-sweep.mjs');
const UPDATE_CHECK = hook('test-update-check.js');
const AFFECTED = hook('test-affected.js');
const REPO_ROOT = fileURLToPath(new URL('../../../../', import.meta.url));

const adr = ['---', 'status: accepted', 'exemplars:', '  - /src/core/Foo/Foo.cs', '---', '', '# Decision', ''].join('\n');

describe('hooks run from anywhere', () => {
  let repo;
  let outside;
  beforeEach(() => {
    repo = makeRepo({
      'src/core/docs/adr/0001-a.md': adr,
      'src/core/Foo/Foo.csproj': '<Project Sdk="Microsoft.NET.Sdk" />\n',
      'src/core/Foo/Foo.cs': 'class Foo {}\n',
      'tests/core/Foo.Tests/FooTests.cs': 'class FooTests {}\n',
      'examples/advanced/Demo/Demo.cs': 'class Demo {}\n',
    });
    repo.git('checkout', '-q', '-b', 'feature');
    repo.write({ 'src/core/Foo/Foo.cs': 'class Foo { int x; }\n' });
    outside = mkdtempSync(join(tmpdir(), 'flowthru-not-a-repo-'));
  });
  afterEach(() => {
    repo.dispose();
    rmSync(outside, { recursive: true, force: true });
  });

  const subdir = () => join(repo.root, 'examples/advanced/Demo');

  describe('from a subdirectory of the repo', () => {
    it('adr-sweep finds the repo root', () => {
      const r = runHook(ADR_SWEEP, { cwd: subdir(), projectDir: repo.root });
      assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
      assert.match(r.json.reason, /\/src\/core\/Foo\/Foo\.cs/);
    });

    it('test-update-check finds the repo root', () => {
      const r = runHook(UPDATE_CHECK, { cwd: subdir(), projectDir: repo.root });
      assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
      assert.match(r.json.reason, /src\/core\/Foo/);
    });

    it('test-affected finds the repo root', () => {
      const r = runHook(AFFECTED, { cwd: subdir(), projectDir: repo.root });
      assert.equal(r.status, 0);
      assert.match(r.json.systemMessage, /listing the affected projects failed/); // nx ran, from the root
    });
  });

  describe('from outside the repo, with CLAUDE_PROJECT_DIR set', () => {
    it('adr-sweep uses the project dir', () => {
      const r = runHook(ADR_SWEEP, { cwd: outside, projectDir: repo.root });
      assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
    });

    it('test-update-check uses the project dir', () => {
      const r = runHook(UPDATE_CHECK, { cwd: outside, projectDir: repo.root });
      assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
    });

    it('test-affected uses the project dir', () => {
      const r = runHook(AFFECTED, { cwd: outside, projectDir: repo.root });
      assert.match(r.json.systemMessage, /listing the affected projects failed/, r.stdout + r.stderr);
    });
  });

  it('follows Claude into a worktree of the same repo, though CLAUDE_PROJECT_DIR stays at the main checkout', () => {
    repo.git('checkout', '-q', '--', '.'); // main checkout: no exemplar change
    const worktree = join(outside, 'wt');
    repo.git('worktree', 'add', '-q', '-b', 'wt-branch', worktree, 'main');
    const r0 = runHook(ADR_SWEEP, { cwd: repo.root, projectDir: repo.root });
    assert.equal(r0.stdout, '', 'main checkout has no exemplar change');

    writeFileSync(join(worktree, 'src/core/Foo/Foo.cs'), 'class Foo { int wt; }\n');
    const r = runHook(ADR_SWEEP, { cwd: repo.root, projectDir: repo.root, input: { cwd: join(worktree, 'src') } });
    assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
  });

  it('uses the project dir when the cwd is inside a different repository', () => {
    const other = makeRepo({ 'x.txt': 'x\n' });
    try {
      const r = runHook(ADR_SWEEP, { cwd: other.root, projectDir: repo.root });
      assert.equal(r.json?.decision, 'block', r.stdout + r.stderr);
    } finally {
      other.dispose();
    }
  });
});

describe('hook configuration', () => {
  const settings = JSON.parse(readFileSync(join(REPO_ROOT, '.claude/settings.json'), 'utf-8'));
  const commands = Object.values(settings.hooks).flatMap((groups) => groups.flatMap((g) => g.hooks.map((h) => h.command)));

  it('has hook commands to check', () => {
    assert.ok(commands.length > 0);
  });

  for (const command of commands) {
    it(`Claude Code runs \`${command}\` by an absolute path under CLAUDE_PROJECT_DIR`, () => {
      const m = /(?:^|\s)node "\$CLAUDE_PROJECT_DIR"\/(\S+)$/.exec(command);
      assert.ok(m, 'expected `node "$CLAUDE_PROJECT_DIR"/<script>`');
      assert.ok(existsSync(join(REPO_ROOT, m[1])), `${m[1]} does not exist`);
    });
  }

  const copilot = JSON.parse(readFileSync(join(REPO_ROOT, '.github/hooks/hooks.json'), 'utf-8'));

  it('Copilot hook config declares version 1 (a bad version rejects the whole file)', () => {
    assert.equal(copilot.version, 1);
  });

  const scriptsOf = (cmds) => cmds.map((c) => /([^\s"/]+\.m?js)$/.exec(c)?.[1]).filter(Boolean).sort();
  for (const [claudeEvent, copilotEvent] of [['SessionStart', 'sessionStart'], ['Stop', 'agentStop']]) {
    it(`Copilot's ${copilotEvent} runs the same scripts as Claude Code's ${claudeEvent}`, () => {
      const claude = settings.hooks[claudeEvent].flatMap((g) => g.hooks.map((h) => h.command));
      assert.deepEqual(scriptsOf((copilot.hooks[copilotEvent] ?? []).map((e) => e.command)), scriptsOf(claude));
    });
  }
  for (const entry of Object.values(copilot.hooks).flat()) {
    it(`Copilot runs \`${entry.command}\` from the repo root`, () => {
      assert.equal(entry.cwd, '.');
      const script = /node (\S+)$/.exec(entry.command)?.[1];
      assert.ok(script && existsSync(join(REPO_ROOT, script)), `${script} does not exist`);
    });
  }
});
