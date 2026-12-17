// Pins the staging rules: which run --run refuses, how the overlay picks each
// entry's run, when an entry is stale, and how projects, owners and exclusions
// are derived.
//
//   node --test examples/advanced/FlowthruCoverage/src/FlowthruCoverage/scripts/stage-lib.test.mjs

import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  EXAMPLES_TEST_DIR,
  RUN_SCHEMA,
  STAGED_SCHEMA,
  attributeNames,
  attributeUses,
  buildId,
  buildMismatch,
  countLines,
  excludedBy,
  fromCsv,
  judgeEntry,
  libraryDependents,
  linesDigest,
  overlaySelection,
  pickCandidate,
  projectReferences,
  ownerOf,
  projectManifest,
  reportTotals,
  reportedLines,
  reportedMaxLines,
  runProblems,
  sourcePatterns,
  stagedId,
  staleReason,
  testDirs,
  toCsv,
} from './stage-lib.mjs';

const settings = {
  path: 'coverage.runsettings',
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
const ok = (name, kind = 'project') => ({ kind, name, status: 'ok', errors: [] });
const failed = (name, kind = 'project') => ({ kind, name, status: 'error', errors: [{ code: 'tests-failed' }] });

function run(overrides = {}) {
  return {
    schema: RUN_SCHEMA,
    run_id: 'r1',
    status: 'passed',
    started_at: '2026-12-12T00:00:00Z',
    finished_at: '2026-12-12T00:10:00Z',
    repo: { commit: 'c1', tree: 't1', dirty: false },
    invocation: { configuration: 'Debug', filtered: false, selection: { projects: 'default', examples: 'all' } },
    toolchain: { coverage_tool: { ...tool } },
    runsettings: { ...settings },
    scope: { kind: 'full', complete_library_set: true, complete_example_set: true, unselected_library_projects: [] },
    results: [ok('Pkg.Tests'), ok('Ex', 'example')],
    ...overrides,
  };
}

/** A partial run, as the on-stop hook leaves one. */
function partial(id, startedAt, results, overrides = {}) {
  return run({
    run_id: id,
    started_at: startedAt,
    finished_at: startedAt.replace(/:00Z$/, ':30Z'),
    status: results.every((r) => r.status === 'ok') ? 'passed' : 'failed',
    invocation: { configuration: 'Debug', filtered: true, filter: 'TestCategory!=RequiresDocker', selection: { projects: 'affected', examples: 'affected' } },
    scope: { kind: 'partial', complete_library_set: false, complete_example_set: false, unselected_library_projects: ['Other.Tests'] },
    results,
    ...overrides,
  });
}

const dir = (manifest) => ({ manifest, dir: `/runs/${manifest.run_id}` });

test('staging writes the v3 staged schema and reads v3 runs', () => {
  assert.equal(STAGED_SCHEMA, 'flowthru.coverage-staged/v3');
  assert.equal(RUN_SCHEMA, 'flowthru.coverage-run/v3');
});

test('--run takes a full run that finished, passed, unfiltered and complete', () => {
  assert.deepEqual(runProblems(run()), []);
});

test('--run refuses an older manifest schema with a re-run command, before anything else is read', () => {
  const p = runProblems(run({ schema: 'flowthru.coverage-run/v2' }));
  assert.equal(p.length, 1);
  assert.match(p[0], /has manifest schema "flowthru.coverage-run\/v2"; staging reads flowthru.coverage-run\/v3 only/);
  assert.match(p[0], /Re-run coverage: node scripts\/coverage-runner\/run.mjs --projects default --examples all/);
});

test('--run refuses an unfinished run', () => {
  assert.match(runProblems(run({ status: 'running', finished_at: null })).join(), /never finished/);
});

test('--run refuses a failed run with its error codes', () => {
  const p = runProblems(run({ status: 'failed', summary: { errored: ['Pkg.Tests'] }, results: [failed('Pkg.Tests')] }));
  assert.match(p[0], /did not pass \(status failed: Pkg.Tests errored\)/);
  assert.match(p[1], /Pkg.Tests is error \(tests-failed\)/);
});

test('--run refuses a partial run and points at the overlay', () => {
  const p = runProblems(partial('hook', '2026-12-12T01:00:00Z', [ok('Pkg.Tests')]));
  assert.match(p.join('\n'), /is a partial run; --run stages a full run only\. Stage the overlay/);
  assert.match(p.join('\n'), /was filtered/);
  assert.match(p.join('\n'), /did not measure every library test project \(not measured: Other.Tests\)/);
  assert.match(p.join('\n'), /did not measure every example/);
});

const ids = (list) => list.map((c) => c.run.manifest.run_id);

test('the overlay lists, per entry, every run in which it passed, newest first', () => {
  const full = run({ run_id: 'full' });
  const hook = partial('hook', '2026-12-12T02:00:00Z', [ok('Pkg.Tests')]);
  const { candidates, failures, ignored } = overlaySelection([dir(full), dir(hook)]);
  assert.deepEqual(ids(candidates.get('project:Pkg.Tests')), ['hook', 'full']);
  assert.deepEqual(ids(candidates.get('example:Ex')), ['full']);
  assert.equal(failures.size, 0);
  assert.deepEqual(ignored, []);
});

test('the overlay keeps the last pass of an entry whose latest attempt failed, and says so', () => {
  const full = run({ run_id: 'full' });
  const hook = partial('hook', '2026-12-12T02:00:00Z', [failed('Pkg.Tests')]);
  const { candidates, failures } = overlaySelection([dir(full), dir(hook)]);
  assert.deepEqual(ids(candidates.get('project:Pkg.Tests')), ['full']);
  assert.equal(failures.get('project:Pkg.Tests').run.manifest.run_id, 'hook');
});

test('the overlay leaves out older schemas and unfinished runs, naming each', () => {
  const old = { ...run({ run_id: 'old' }), schema: 'flowthru.coverage-run/v2' };
  const killed = run({ run_id: 'killed', status: 'running', finished_at: null, started_at: '2026-12-13T00:00:00Z' });
  const { candidates, ignored } = overlaySelection([dir(old), dir(killed), dir(run())]);
  assert.deepEqual(ids(candidates.get('project:Pkg.Tests')), ['r1']);
  assert.deepEqual(ignored.map((i) => i.RunId), ['killed', 'old']);
  assert.match(ignored[1].Reason, /the overlay reads flowthru.coverage-run\/v3 runs only/);
  assert.match(ignored[0].Reason, /never finished/);
});

test('each entry takes the newest wholly fresh run, else the newest partly stale one, else the newest', () => {
  const c = (id) => ({ run: { manifest: { run_id: id } }, result: {} });
  const verdicts = {
    newest: { whole: ['tests/core/Pkg.Tests/A.cs'], dropped: [] },
    partly: { whole: [], dropped: ['src/core/Pkg/A.cs'] },
    fresh: { whole: [], dropped: [] },
    gone: { whole: null, dropped: [] },
  };
  const judged = [];
  const judge = (x) => (judged.push(x.run.manifest.run_id), verdicts[x.run.manifest.run_id]);

  // An edit since reverted: the newer run measured it, the older one matches the staged tree again.
  assert.equal(pickCandidate([c('partly'), c('fresh'), c('gone')], judge).run.manifest.run_id, 'fresh');
  assert.deepEqual(judged, ['partly', 'fresh'], 'judged lazily, newest first, up to the first wholly fresh');

  const pick = pickCandidate([c('newest'), c('partly'), c('gone')], judge);
  assert.equal(pick.run.manifest.run_id, 'partly');
  assert.deepEqual(pick.dropped, ['src/core/Pkg/A.cs']);
  assert.equal(pickCandidate([c('newest'), c('gone')], judge).run.manifest.run_id, 'newest');
});

test('a library counts the distinct libraries that depend on it, transitively, the umbrella included', () => {
  const lib = (name) => ({ AssemblyName: name, Csproj: `src/${name}/${name}.csproj` });
  const refs = {
    'src/Ext/Ext.csproj': ['src/Core/Core.csproj', 'src/Gen/Gen.csproj'],
    'src/Core/Core.csproj': ['src/Gen/Gen.csproj', 'tests/helpers/Kits/Kits.csproj'],
    'src/Gen/Gen.csproj': [],
    'src/Umbrella/Umbrella.csproj': ['src/Ext/Ext.csproj', 'src/Core/Core.csproj'],
  };
  const counts = libraryDependents(['Ext', 'Core', 'Gen', 'Umbrella'].map(lib), (p) => refs[p] ?? []);
  // Gen: Ext, Core and (through them) Umbrella; Core: Ext and Umbrella; Ext: Umbrella; Kits is no library.
  assert.deepEqual(Object.fromEntries(counts), { Ext: 1, Core: 2, Gen: 3, Umbrella: 0 });
});

test('project references resolve against the repo root and the csproj, without wildcards', () => {
  const csproj = [
    '<ProjectReference Include="$(RepoRoot)src/extensions/Pkg/Pkg.csproj" />',
    '<ProjectReference Include="$(RepoRoot)tests\\helpers\\Kits\\Kits.csproj" />',
    '<ProjectReference Include="../../helpers/Helpers/Helpers.csproj" />',
    '<ProjectReference Include="$(RepoRoot)examples/**/*.csproj" />',
  ].join('\n');
  assert.deepEqual(projectReferences(csproj, 'tests/core/Pkg.Tests/Pkg.Tests.csproj'), [
    'src/extensions/Pkg/Pkg.csproj',
    'tests/helpers/Kits/Kits.csproj',
    'tests/helpers/Helpers/Helpers.csproj',
  ]);
});

test('an entry\'s tests are its test project and the test kits it references; an example\'s, its project and the harness', () => {
  const refs = {
    'tests/core/Pkg.Tests/Pkg.Tests.csproj': ['src/core/Pkg/Pkg.csproj', 'tests/helpers/Kits/Kits.csproj'],
    'tests/helpers/Kits/Kits.csproj': ['src/core/Core/Core.csproj', 'tests/helpers/Helpers/Helpers.csproj'],
    [`${EXAMPLES_TEST_DIR}Flowthru.Tests.Examples.csproj`]: ['tests/helpers/Helpers/Helpers.csproj'],
  };
  const refsOf = (p) => refs[p] ?? [];
  assert.deepEqual(testDirs({ kind: 'project', csproj: 'tests/core/Pkg.Tests/Pkg.Tests.csproj' }, refsOf), [
    'tests/core/Pkg.Tests/',
    'tests/helpers/Kits/',
    'tests/helpers/Helpers/',
  ]);
  assert.deepEqual(testDirs({ kind: 'example', csproj: 'examples/starter/Iris/src/Iris/Iris.csproj' }, refsOf), [
    EXAMPLES_TEST_DIR,
    'examples/starter/Iris/src/Iris/',
    'tests/helpers/Helpers/',
    'examples/starter/Iris/data/',
  ]);
});

const judged = {
  covered: new Set(['src/core/Pkg/A.cs', 'src/core/Peer/B.cs']),
  tests: ['tests/core/Pkg.Tests/', 'tests/helpers/Kits/'],
  buildDirs: ['src/core/Pkg/', 'src/core/Peer/'],
  settings: 'coverage.runsettings',
};

test('a changed file an entry covers is dropped from it alone', () => {
  // Unrelated changes, and a new source file it never measured, touch nothing.
  assert.deepEqual(judgeEntry(['README.md', 'src/core/Other/C.cs', 'tests/core/Other.Tests/X.cs', 'src/core/Pkg/New.cs'], judged), {
    whole: [],
    dropped: [],
  });
  assert.deepEqual(judgeEntry(['src/core/Peer/B.cs', 'src/core/Pkg/A.cs', 'docs/x.md'], judged), {
    whole: [],
    dropped: ['src/core/Peer/B.cs', 'src/core/Pkg/A.cs'],
  });
  assert.deepEqual(judgeEntry(null, judged), { whole: null, dropped: [] });
});

test('a change to its tests, the test kits, the settings or a project build input stales an entry whole', () => {
  assert.deepEqual(
    judgeEntry(
      [
        'coverage.runsettings',
        'tests/core/Pkg.Tests/ATests.cs',
        'tests/helpers/Kits/Kit.cs',
        'src/core/Peer/Peer.csproj',
        'src/core/Pkg/packages.lock.json',
        'src/core/Pkg/build/worker.py',
        'src/core/Pkg/A.cs',
      ],
      judged
    ),
    {
      whole: [
        'coverage.runsettings',
        'src/core/Peer/Peer.csproj',
        'src/core/Pkg/build/worker.py',
        'src/core/Pkg/packages.lock.json',
        'tests/core/Pkg.Tests/ATests.cs',
        'tests/helpers/Kits/Kit.cs',
      ],
      dropped: ['src/core/Pkg/A.cs'],
    }
  );
});

test('repo-wide build files and build files above its projects stale every entry whole', () => {
  for (const f of [
    'Directory.Build.props',
    'Directory.Build.targets',
    'Directory.Packages.props',
    'global.json',
    'NuGet.config',
    'tests/NuGet.Config',
    'src/core/Directory.Build.props',
    'build/FlowthruInRepoSwap.props',
    'src/core/Other/build/Other.targets',
  ]) {
    assert.deepEqual(judgeEntry([f], judged).whole, [f], f);
  }
  // A Directory.Packages.props beside an example builds only that example.
  assert.deepEqual(judgeEntry(['examples/starter/Iris/Directory.Packages.props'], judged).whole, []);
});

test('docs and other non-build files of a covered library leave an entry counted', () => {
  assert.deepEqual(
    judgeEntry(['src/core/Pkg/README.md', 'src/core/Pkg/skill/SKILL.md', 'src/core/Peer/AnalyzerReleases.Shipped.md', 'src/core/Pkg/data.json'], judged),
    { whole: [], dropped: [] }
  );
});

test('a wholly stale entry says why in a few words; any other says nothing', () => {
  assert.equal(staleReason([], 't1'), '');
  assert.equal(staleReason(['a', 'b'], 't1'), '2 file(s) of its tests, settings or build changed since: a, b');
  assert.equal(staleReason(['a', 'b', 'c', 'd'], 't1'), '4 file(s) of its tests, settings or build changed since: a, b, c, …');
  assert.match(staleReason(null, 't1'), /the tree it measured \(t1\) is no longer in the repository/);
});

test('the staged id is the run id for one run, and names time and tree for the overlay', () => {
  assert.equal(stagedId({ mode: 'single-run', runId: 'r1', stagedAt: '2026-12-14T10:11:12.345Z', tree: 'abcdef0123' }), 'r1');
  assert.equal(stagedId({ mode: 'overlay', runId: undefined, stagedAt: '2026-12-14T10:11:12.345Z', tree: 'abcdef0123' }), 'overlay-20261214T101112Z-abcdef01');
});

test('an entry measured with another build than the staged one says how it differs', () => {
  assert.equal(buildMismatch(run(), run({ run_id: 'r2', repo: { commit: 'c2', tree: 't2', dirty: true } })), '');
  const older = run({ toolchain: { coverage_tool: { ...tool, version: '18.12.1' } }, runsettings: { ...settings, sha256: 'b'.repeat(64) } });
  assert.equal(
    buildMismatch(older, run()),
    "measured with different coverage settings (coverage tool Microsoft Code Coverage 18.12.1, the staged build's Microsoft Code Coverage 18.13.0; settings sha256 bbbbbbbb, the staged build's aaaaaaaa)"
  );
});

test('a build id names configuration, tool, instrumentation and settings, not the source', () => {
  const id = buildId(run());
  assert.equal(id, `Debug/Microsoft Code Coverage 18.13.0/dynamic/${'a'.repeat(64)}`);
  assert.equal(buildId(run({ repo: { commit: 'c2', tree: 't2', dirty: true } })), id);
  assert.notEqual(buildId(run({ toolchain: { coverage_tool: { ...tool, version: '18.12.1' } } })), id);
  assert.notEqual(buildId(run({ runsettings: { ...settings, sha256: 'b'.repeat(64) } })), id);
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
  assert.deepEqual([...reportedLines(xml).get('core/P/A.cs')].sort((a, b) => a - b), [3, 5, 9]);
  assert.equal(linesDigest(new Set([9, 3, 5])), linesDigest(new Set([3, 5, 9])));
  assert.notEqual(linesDigest(new Set([3, 5])), linesDigest(new Set([3, 5, 9])));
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
