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
  buildId,
  countLines,
  excludedBy,
  fromCsv,
  libraryRunProblems,
  ownerOf,
  pairingProblems,
  projectManifest,
  reportTotals,
  reportedMaxLines,
  runProblems,
  sourcePatterns,
  toCsv,
  treeMode,
} from './stage-lib.mjs';

const settings = {
  sha256: 'a'.repeat(64),
  module_include: [String.raw`.*[\\/]Flowthru[^\\/]*\.dll$`],
  module_exclude: [String.raw`.*[\\/][^\\/]*\.Tests\.dll$`],
  attribute_exclude: [String.raw`^System\.ObsoleteAttribute$`],
  source_exclude: [String.raw`.*[\\/]obj[\\/].*\.cs$`],
  merge_defaults: { module_paths: 'false', attributes: 'false', sources: 'false' },
  skip_auto_properties: true,
  dynamic_managed_instrumentation: true,
  static_managed_instrumentation: false,
  collect_from_child_processes: false,
  include_test_assembly: false,
};
const tool = { name: 'Microsoft Code Coverage', package: 'Microsoft.CodeCoverage', version: '18.13.0', instrumentation: 'dynamic' };

function run(overrides = {}) {
  return {
    schema: RUN_SCHEMA,
    run_id: 'r1',
    status: 'passed',
    finished_at: '2026-12-12T00:00:00Z',
    repo: { commit: 'c1', dirty: false, diff_sha256: null },
    invocation: { configuration: 'Debug', filtered: false, selection: { projects: 'default' } },
    toolchain: { coverage_tool: { ...tool } },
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

test('runs with different coverage settings or tool versions do not pair', () => {
  const p = pairingProblems(
    run(),
    run({
      run_id: 'r2',
      toolchain: { coverage_tool: { ...tool, version: '18.12.1' } },
      runsettings: { ...settings, sha256: 'b'.repeat(64), source_exclude: [] },
    })
  );
  assert.match(p.join('\n'), /coverage tool differs/);
  assert.match(p.join('\n'), /runsettings source_exclude differs/);
  assert.match(p.join('\n'), /runsettings file differs/);
});

test('a build id names commit, tree, configuration, tool and settings, so any difference shows', () => {
  const id = buildId(run());
  assert.equal(id, `c1/clean/Debug/Microsoft Code Coverage 18.13.0/dynamic/${'a'.repeat(64)}`);
  assert.notEqual(buildId(run({ repo: { commit: 'c1', dirty: true, diff_sha256: 'd1' } })), id);
  assert.notEqual(buildId(run({ toolchain: { coverage_tool: { ...tool, version: '18.12.1' } } })), id);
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

test('Sources/Exclude patterns match absolute paths, ignoring case', () => {
  const patterns = sourcePatterns([
    String.raw`.*[\\/]obj[\\/].*\.cs$`,
    String.raw`.*\.g\.cs$`,
    String.raw`.*[\\/]src[\\/](.*[\\/])?Tests[\\/].*\.cs$`,
  ]);
  assert.equal(excludedBy('/repo/src/core/P/obj/Debug/A.cs', patterns), patterns[0].pattern);
  assert.equal(excludedBy('/repo/src/core/P/Gen.G.cs', patterns), patterns[1].pattern);
  assert.equal(excludedBy('/repo/src/extensions/E/Tests/CompilationTest.cs', patterns), patterns[2].pattern);
  assert.equal(excludedBy('/repo/src/core/P/Objects/A.cs', patterns), '');
});

test('a report yields each file\'s highest instrumented line and its root totals', () => {
  const xml = [
    '<coverage line-rate="0.5" lines-covered="2" lines-valid="4" branches-covered="0" branches-valid="0">',
    '<sources><source>/repo/src/</source></sources><packages><package name="P"><classes>',
    '<class name="P.A" filename="core/P/A.cs"><methods><method name="M"><lines><line number="3" hits="1"/></lines></method></methods>',
    '<lines><line number="3" hits="1"/><line number="9" hits="0"/></lines></class>',
    '<class name="P.B" filename="core/P/B&amp;C.cs"><methods/><lines><line number="12" hits="1"/></lines></class>',
    '<class name="P.A/&lt;M&gt;d__1" filename="core/P/A.cs"><lines><line number="5" hits="0"/></lines></class>',
    '</classes></package></packages></coverage>',
  ].join('\n');
  assert.deepEqual([...reportedMaxLines(xml)], [['core/P/A.cs', 9], ['core/P/B&C.cs', 12]]);
  assert.deepEqual(reportTotals(xml), { lines_valid: 4, lines_covered: 2, branches_valid: 0, branches_covered: 0 });
});

test('exclusion attributes are named as source writes them and counted where applied', () => {
  const names = attributeNames([
    String.raw`^System\.ObsoleteAttribute$`,
    String.raw`^System\.CodeDom\.Compiler\.GeneratedCodeAttribute$`,
    String.raw`^System\.Diagnostics\.CodeAnalysis\.ExcludeFromCodeCoverageAttribute$`,
  ]);
  assert.deepEqual(names, ['Obsolete', 'GeneratedCode', 'ExcludeFromCodeCoverage']);
  assert.throws(() => attributeNames(['.*Obsolete.*']), /does not name one type/);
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
