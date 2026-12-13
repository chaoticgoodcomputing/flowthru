// Pins the staging rules: which runs stage-coverage.mjs refuses, how a library
// run and an examples run pair, and how projects, owners and exclusions are
// derived.
//
//   node --test examples/advanced/FlowthruCoverage/scripts/stage-lib.test.mjs

import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  RUN_SCHEMA,
  attributeNames,
  attributeUses,
  countLines,
  excludedBy,
  fromCsv,
  globToRegExp,
  libraryRunProblems,
  ownerOf,
  pairingProblems,
  projectManifest,
  runProblems,
  toCsv,
  treeMode,
} from './stage-lib.mjs';

const settings = {
  sha256: 'a'.repeat(64),
  include: '[Flowthru*]*',
  exclude: '[*.Tests]*',
  exclude_by_attribute: 'Obsolete',
  exclude_by_file: '**/obj/**/*.cs',
  use_source_link: 'false',
  skip_auto_props: 'true',
};

function run(overrides = {}) {
  return {
    schema: RUN_SCHEMA,
    run_id: 'r1',
    status: 'passed',
    finished_at: '2026-12-12T00:00:00Z',
    repo: { commit: 'c1', dirty: false, diff_sha256: null },
    invocation: { configuration: 'Debug', filtered: false, selection: { projects: 'default' } },
    toolchain: { coverlet_collector: ['6.0.2'] },
    runsettings: { ...settings },
    scope: { complete_library_set: true, unselected_library_projects: [] },
    results: [{ kind: 'project', name: 'Pkg.Tests', status: 'ok', errors: [] }],
    ...overrides,
  };
}

test('a passed, finished, unfiltered run has no problems', () => {
  assert.deepEqual(runProblems(run(), 'library run'), []);
  assert.deepEqual(libraryRunProblems(run()), []);
});

test('an unknown schema is refused before anything else is read', () => {
  const p = runProblems(run({ schema: 'something/v0' }), 'library run');
  assert.equal(p.length, 1);
  assert.match(p[0], /unknown manifest schema/);
});

test('an unfinished run is refused', () => {
  assert.match(runProblems(run({ status: 'running', finished_at: null }), 'r').join(), /never finished/);
});

test('a failed run is refused with its error codes', () => {
  const p = runProblems(
    run({
      status: 'failed',
      summary: { errored: ['Pkg.Tests'] },
      results: [{ kind: 'project', name: 'Pkg.Tests', status: 'error', errors: [{ code: 'tests-failed' }] }],
    }),
    'library run'
  );
  assert.match(p[0], /did not pass \(status failed: Pkg.Tests errored\)/);
  assert.match(p[1], /Pkg.Tests is error \(tests-failed\)/);
});

test('a filtered run is refused', () => {
  const p = runProblems(run({ invocation: { configuration: 'Debug', filtered: true, filter: 'X' } }), 'r');
  assert.match(p.join(), /was filtered/);
});

test('a library run must measure the complete library set', () => {
  const p = libraryRunProblems(
    run({ scope: { complete_library_set: false, unselected_library_projects: ['Other.Tests'] } })
  );
  assert.match(p[0], /not the complete library set \(not measured: Other.Tests\)/);
});

test('an examples-only run is not a library run', () => {
  const p = libraryRunProblems(run({ results: [{ kind: 'example', name: 'Ex', status: 'ok' }] }));
  assert.match(p[0], /measured no test project/);
});

test('runs of one tree with one configuration pair', () => {
  assert.deepEqual(pairingProblems(run(), run({ run_id: 'r2' })), []);
});

test('runs of different commits do not pair', () => {
  const p = pairingProblems(run(), run({ run_id: 'r2', repo: { commit: 'c2', dirty: false } }));
  assert.match(p.join(), /is for commit c2/);
});

test('runs of different working trees at one commit do not pair', () => {
  const p = pairingProblems(
    run({ repo: { commit: 'c1', dirty: true, diff_sha256: 'd1' } }),
    run({ run_id: 'r2', repo: { commit: 'c1', dirty: true, diff_sha256: 'd2' } })
  );
  assert.match(p.join(), /measured different working trees/);
});

test('runs with different coverlet settings or collectors do not pair', () => {
  const p = pairingProblems(
    run(),
    run({
      run_id: 'r2',
      toolchain: { coverlet_collector: ['6.0.4'] },
      runsettings: { ...settings, sha256: 'b'.repeat(64), exclude_by_file: '' },
    })
  );
  assert.match(p.join('\n'), /coverlet collector differs/);
  assert.match(p.join('\n'), /runsettings exclude_by_file differs/);
  assert.match(p.join('\n'), /runsettings file differs/);
});

test('a clean run, or one dirty only outside src/, is read from the commit', () => {
  assert.equal(treeMode(run()), 'commit');
  assert.equal(treeMode(run({ repo: { dirty: true, dirty_files: ['README.md', 'tests/x.cs'] } })), 'commit');
});

test('a run dirty under src/ (or with a truncated list) must be read from the working tree', () => {
  assert.equal(treeMode(run({ repo: { dirty: true, dirty_files: ['src/core/A.cs'] } })), 'worktree');
  assert.equal(treeMode(run({ repo: { dirty: true, dirty_files: ['Flowthru.slnx'] } })), 'worktree');
  assert.equal(treeMode(run({ repo: { dirty: true, dirty_files: [], dirty_files_truncated: true } })), 'worktree');
});

test('project roles come from where the solution places a project', () => {
  const rows = projectManifest({
    slnxPaths: [
      'src/core/Pkg/Pkg.csproj',
      'tests/core/Pkg.Tests/Pkg.Tests.csproj',
      'tests/integration/Flowthru.Tests.Examples/Flowthru.Tests.Examples.csproj',
      'tests/helpers/Flowthru.Tests.Kits/Flowthru.Tests.Kits.csproj',
      'examples/starter/Ex/Ex.csproj',
    ],
    exampleExes: ['examples/starter/Ex/Ex.csproj', 'examples/advanced/Stray/Stray.csproj'],
    exampleOther: ['examples/advanced/Multi/Multi.Lib/Multi.Lib.csproj'],
    readCsproj: (p) => (p.includes('Pkg/Pkg.csproj') ? '<AssemblyName>Flowthru.Pkg</AssemblyName>' : ''),
    hasCode: (dir) => dir !== 'examples/advanced/Stray/',
  });
  const by = Object.fromEntries(rows.map((r) => [r.Csproj, r]));
  assert.equal(by['src/core/Pkg/Pkg.csproj'].AssemblyName, 'Flowthru.Pkg');
  assert.equal(by['src/core/Pkg/Pkg.csproj'].ProjectType, 'Library');
  assert.equal(by['src/core/Pkg/Pkg.csproj'].Subgroup, 'Core');
  assert.equal(by['tests/core/Pkg.Tests/Pkg.Tests.csproj'].ProjectType, 'LibraryTest');
  assert.equal(
    by['tests/integration/Flowthru.Tests.Examples/Flowthru.Tests.Examples.csproj'].ProjectType,
    'IntegrationTest'
  );
  assert.equal(by['tests/helpers/Flowthru.Tests.Kits/Flowthru.Tests.Kits.csproj'].ProjectType, 'TestSupport');
  assert.equal(by['examples/advanced/Stray/Stray.csproj'].ProjectType, 'Example');
  assert.equal(by['examples/advanced/Stray/Stray.csproj'].InSolution, false);
  assert.equal(by['examples/advanced/Stray/Stray.csproj'].HasCode, false);
  assert.equal(by['examples/advanced/Multi/Multi.Lib/Multi.Lib.csproj'].ProjectType, 'ExampleSupport');
});

test('a file belongs to the library with the longest matching directory', () => {
  const libs = [{ ProjectDir: 'src/core/Flowthru/' }, { ProjectDir: 'src/core/Flowthru.Core/' }];
  assert.equal(ownerOf('src/core/Flowthru.Core/A.cs', libs).ProjectDir, 'src/core/Flowthru.Core/');
  assert.equal(ownerOf('src/core/Flowthru/A.cs', libs).ProjectDir, 'src/core/Flowthru/');
  assert.equal(ownerOf('src/misc/X/A.cs', libs), null);
});

test('ExcludeByFile globs match repo paths the way coverlet does', () => {
  const globs = ['**/obj/**/*.cs', '**/*.g.cs', '**/src/**/Tests/**/*.cs'].map((g) => ({ glob: g, re: globToRegExp(g) }));
  assert.equal(excludedBy('src/core/P/obj/Debug/A.cs', globs), '**/obj/**/*.cs');
  assert.equal(excludedBy('src/core/P/Gen.g.cs', globs), '**/*.g.cs');
  assert.equal(excludedBy('src/extensions/E/Tests/CompilationTest.cs', globs), '**/src/**/Tests/**/*.cs');
  assert.equal(excludedBy('src/core/P/Objects/A.cs', globs), '');
});

test('exclusion attributes are named as source writes them and counted where applied', () => {
  const names = attributeNames('Obsolete,GeneratedCodeAttribute,System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute');
  assert.deepEqual(names, ['Obsolete', 'GeneratedCode', 'ExcludeFromCodeCoverage']);
  const source = [
    '[ExcludeFromCodeCoverage]',
    'public sealed class A {',
    '  [Obsolete("use B")] public void M() {}',
    '  [Pure, System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverageAttribute(Justification = "x")]',
    '  public void N() {}',
    '  // ObsoleteThing is not an attribute; neither is new ExcludeFromCodeCoverageAttribute()',
    '}',
  ].join('\n');
  assert.equal(attributeUses(source, names), 'Obsolete:1;ExcludeFromCodeCoverage:2');
  assert.equal(attributeUses('class B {}', names), '');
});

test('line counts match an editor: a trailing newline ends the last line', () => {
  assert.equal(countLines(Buffer.from('')), 0);
  assert.equal(countLines(Buffer.from('a')), 1);
  assert.equal(countLines(Buffer.from('a\n')), 1);
  assert.equal(countLines(Buffer.from('a\nb')), 2);
  assert.equal(countLines(Buffer.from('a\n\n')), 2);
});

test('CSV round-trips fields with commas, quotes and newlines', () => {
  const rows = [{ A: 'plain', B: 'a,b', C: 'say "hi"' }, { A: 'x\ny', B: '', C: '1' }];
  assert.deepEqual(fromCsv(toCsv(rows, ['A', 'B', 'C'])), rows);
});
