import assert from 'node:assert/strict';
import { afterEach, beforeEach, describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { makeRepo, runHook } from './_test-repo.mjs';

const HOOK = fileURLToPath(new URL('./test-update-check.js', import.meta.url));

describe('test-update-check hook', () => {
  let repo;
  beforeEach(() => {
    repo = makeRepo({
      'src/core/Foo/Foo.csproj': '<Project Sdk="Microsoft.NET.Sdk" />\n',
      'src/core/Foo/Foo.cs': 'class Foo {}\n',
      'tests/core/Foo.Tests/FooTests.cs': 'class FooTests {}\n',
    });
  });
  afterEach(() => repo.dispose());

  it('blocks with top-level decision JSON and exit 0 when src changed without tests', () => {
    repo.write({ 'src/core/Foo/Foo.cs': 'class Foo { int x; }\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /src\/core\/Foo/);
    assert.equal(r.json.hookSpecificOutput, undefined);
  });

  it('does not block while already continuing from a stop hook', () => {
    repo.write({ 'src/core/Foo/Foo.cs': 'class Foo { int x; }\n' });
    const r = runHook(HOOK, { cwd: repo.root, input: { stop_hook_active: true } });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('passes silently when the mirror test project changed too', () => {
    repo.write({
      'src/core/Foo/Foo.cs': 'class Foo { int x; }\n',
      'tests/core/Foo.Tests/FooTests.cs': 'class FooTests { int x; }\n',
    });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('says nothing when nothing changed under src', () => {
    repo.write({ 'docs/guide.md': '# Guide\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('ignores src projects that are not C# projects', () => {
    repo.write({ 'src/tools/vscode-ext/src/extension.ts': 'export {};\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('ignores ADR changes under a src docs/adr directory', () => {
    repo.write({ 'src/core/docs/adr/0001-a-decision.md': '# A decision\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('ignores Markdown changes in a src project', () => {
    repo.write({ 'src/core/Foo/README.md': '# Foo\n', 'src/core/Foo/skill/SKILL.md': '# Skill\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('ignores a .csproj change in a src project', () => {
    repo.write({ 'src/core/Foo/Foo.csproj': '<Project Sdk="Microsoft.NET.Sdk"><!-- edited --></Project>\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });

  it('still blocks on code changed beside Markdown, and lists only the code', () => {
    repo.write({ 'src/core/Foo/Foo.cs': 'class Foo { int x; }\n', 'src/core/Foo/README.md': '# Foo\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /Foo\.cs/);
    assert.doesNotMatch(r.json.reason, /README\.md/);
  });

  it('does not accept a Markdown change in the mirror as a test change', () => {
    repo.write({
      'src/core/Foo/Foo.cs': 'class Foo { int x; }\n',
      'tests/core/Foo.Tests/README.md': '# Tests\n',
    });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.json.decision, 'block');
  });

  it('counts committed branch work, not only the working tree', () => {
    repo.git('checkout', '-q', '-b', 'feature');
    repo.commit('branch work', { 'src/core/Foo/Foo.cs': 'class Foo { int x; }\n' });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.json.decision, 'block');
    assert.match(r.json.reason, /src\/core\/Foo/);
  });

  it('passes silently when the branch committed the mirror test changes too', () => {
    repo.git('checkout', '-q', '-b', 'feature');
    repo.commit('branch work', {
      'src/core/Foo/Foo.cs': 'class Foo { int x; }\n',
      'tests/core/Foo.Tests/FooTests.cs': 'class FooTests { int x; }\n',
    });
    const r = runHook(HOOK, { cwd: repo.root });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
  });
});
