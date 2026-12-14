// Pins the coverage runner's parsing and fail-closed verdict rules.
// Run: node --test scripts/coverage-runner/lib.test.mjs

import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  exampleEntries,
  judge,
  optionProblem,
  parseCobertura,
  parseTrx,
  resolveSourcePaths,
  slnxProjects,
} from './lib.mjs';

const TRX = `<?xml version="1.0" encoding="utf-8"?>
<TestRun>
  <TestDefinitions>
    <UnitTest name="NeedsPostgres" id="t-b">
      <TestMethod className="Laws.EfLaws&lt;PostgresBackend&gt;" name="NeedsPostgres" />
    </UnitTest>
  </TestDefinitions>
  <Results>
    <UnitTestResult testName="A.Passes" outcome="Passed" />
    <UnitTestResult testId="t-b" testName="B.NeedsPostgres" outcome="NotExecuted">
      <Output><ErrorInfo><Message>FLOWTHRU_PG_TEST_CONNSTRING is not set &amp; so this is skipped
second line</Message></ErrorInfo></Output>
    </UnitTestResult>
    <UnitTestResult testName="C.Breaks" outcome="Failed">
      <Output><ErrorInfo><Message>Expected 1 but was 2</Message></ErrorInfo></Output>
    </UnitTestResult>
  </Results>
  <ResultSummary outcome="Failed">
    <Counters total="3" executed="2" passed="1" failed="1" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="1" disconnected="0" warning="0" completed="0" inProgress="0" pending="0" />
  </ResultSummary>
</TestRun>`;

const COBERTURA = `<?xml version="1.0" encoding="utf-8"?>
<coverage line-rate="0.5" branch-rate="0" version="1.9" timestamp="1" lines-covered="2" lines-valid="4" branches-covered="0" branches-valid="0">
  <sources>
    <source>/repo/src/</source>
  </sources>
  <packages>
    <package name="Flowthru.Lib" line-rate="0.5" branch-rate="0" complexity="1">
      <classes>
        <class name="Flowthru.Lib.Foo" filename="lib/Foo.cs" line-rate="1" branch-rate="1" complexity="1">
          <methods>
            <method name="Bar" signature="()" line-rate="1" branch-rate="1" complexity="1">
              <lines><line number="10" hits="3" branch="False" /></lines>
            </method>
          </methods>
          <lines>
            <line number="10" hits="3" branch="False" />
            <line number="11" hits="0" branch="False" />
          </lines>
        </class>
        <class name="Flowthru.Lib.Foo/&lt;Baz&gt;d__2" filename="lib/Foo.cs" line-rate="1" branch-rate="1" complexity="1">
          <methods>
            <method name="MoveNext" signature="()" line-rate="1" branch-rate="1" complexity="1">
              <lines><line number="11" hits="1" branch="False" /></lines>
            </method>
          </methods>
          <lines>
            <line number="11" hits="1" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
    <package name="Flowthru.Other" line-rate="0" branch-rate="0" complexity="1">
      <classes>
        <class name="Flowthru.Other.Q" filename="other/Q.cs" line-rate="0" branch-rate="0" complexity="1">
          <methods />
          <lines>
            <line number="5" hits="0" branch="False" />
            <line number="6" hits="0" branch="False" />
          </lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`;

test('parseTrx tallies per-test outcomes and keeps the first message line', () => {
  const t = parseTrx(TRX);
  assert.equal(t.outcome, 'Failed');
  assert.equal(t.results, 3);
  assert.deepEqual(t.byOutcome, { Passed: 1, NotExecuted: 1, Failed: 1 });
  assert.equal(t.counters.notExecuted, 1);
  assert.deepEqual(t.notPassed[0], {
    class: 'Laws.EfLaws<PostgresBackend>',
    name: 'B.NeedsPostgres',
    outcome: 'NotExecuted',
    message: 'FLOWTHRU_PG_TEST_CONNSTRING is not set & so this is skipped',
  });
  assert.equal(t.notPassedReasons['NotExecuted: FLOWTHRU_PG_TEST_CONNSTRING is not set & so this is skipped'], 1);
  assert.equal(t.notPassedReasons['Failed: Expected 1 but was 2'], 1);
});

test('parseCobertura counts class-level lines once per (file, line)', () => {
  const c = parseCobertura(COBERTURA);
  assert.equal(c.linesValid, 4);
  assert.deepEqual(c.sources, ['/repo/src/']);
  const lib = c.packages.find((p) => p.name === 'Flowthru.Lib');
  assert.equal(lib.classes, 2);
  assert.equal(lib.linesValid, 2); // lines 10 and 11 of lib/Foo.cs
  assert.equal(lib.linesCovered, 2); // 11 is hit through the state machine
  const other = c.packages.find((p) => p.name === 'Flowthru.Other');
  assert.equal(other.linesCovered, 0);
  assert.deepEqual(c.filenames.sort(), ['lib/Foo.cs', 'other/Q.cs']);
});

test('resolveSourcePaths yields repo-relative paths and reports the rest', () => {
  const exists = (p) => p === '/repo/src/lib/Foo.cs';
  const r = resolveSourcePaths(['lib/Foo.cs', 'other/Q.cs'], ['/repo/src/'], '/repo', exists);
  assert.deepEqual(r.resolved, ['src/lib/Foo.cs']);
  assert.deepEqual(r.unresolved, ['other/Q.cs']);
  const outside = resolveSourcePaths(['/elsewhere/X.cs'], [], '/repo', () => true);
  assert.deepEqual(outside.unresolved, ['/elsewhere/X.cs']);
});

test('slnxProjects reads project paths', () => {
  assert.deepEqual(slnxProjects('<Solution><Project Path="tests/a/A.Tests.csproj" /></Solution>'), [
    'tests/a/A.Tests.csproj',
  ]);
});

const okInputs = () => ({
  kind: 'project',
  exitCode: 0,
  timedOut: false,
  trx: parseTrx(TRX.replace(/<UnitTestResult testName="C.Breaks"[\s\S]*?<\/UnitTestResult>/, '')),
  coverage: parseCobertura(COBERTURA),
  coverageFiles: 1,
  filter: null,
  target: { assembly: 'Flowthru.Lib', hasCode: true },
  unresolved: [],
  profilerFailure: null,
  binariesChanged: [],
});
const codes = (v) => v.errors.map((e) => e.code);

test('judge: a clean run is ok, with skipped tests as a warning', () => {
  const v = judge(okInputs());
  assert.equal(v.status, 'ok');
  assert.deepEqual(codes(v), []);
  assert.deepEqual(v.warnings.map((w) => w.code), ['tests-not-run']);
});

test('judge: missing XML fails closed', () => {
  const v = judge({ ...okInputs(), coverage: null, coverageFiles: 0 });
  assert.equal(v.status, 'error');
  assert.ok(codes(v).includes('coverage-xml-missing'));
});

test('judge: lines-valid=0 fails closed', () => {
  const coverage = parseCobertura(COBERTURA.replace('lines-valid="4"', 'lines-valid="0"'));
  assert.ok(codes(judge({ ...okInputs(), coverage })).includes('lines-valid-zero'));
});

test('judge: zero hits on the target, or target absent, fails closed', () => {
  assert.ok(codes(judge({ ...okInputs(), target: { assembly: 'Flowthru.Other', hasCode: true } })).includes('target-zero-hits'));
  assert.ok(codes(judge({ ...okInputs(), target: { assembly: 'Flowthru.Gone', hasCode: true } })).includes('target-not-instrumented'));
  const nothing = parseCobertura(COBERTURA.replace(/hits="[1-9]\d*"/g, 'hits="0"').replace('lines-covered="2"', 'lines-covered="0"'));
  const umbrella = judge({ ...okInputs(), coverage: nothing, target: { assembly: 'Flowthru', hasCode: false } });
  assert.equal(umbrella.status, 'ok');
  assert.ok(umbrella.warnings.some((w) => w.code === 'no-lines-covered'));
  const noCode = judge({ ...okInputs(), target: { assembly: 'Flowthru.Gone', hasCode: false } });
  assert.equal(noCode.status, 'ok');
  assert.ok(noCode.warnings.some((w) => w.code === 'target-has-no-code'));
});

test('judge: failing tests, timeouts, changed binaries and unresolved paths fail closed', () => {
  assert.ok(codes(judge({ ...okInputs(), trx: parseTrx(TRX), exitCode: 1 })).includes('tests-failed'));
  assert.ok(codes(judge({ ...okInputs(), timedOut: true, exitCode: 137 })).includes('timeout'));
  assert.ok(codes(judge({ ...okInputs(), trx: null })).includes('trx-missing'));
  assert.ok(codes(judge({ ...okInputs(), binariesChanged: ['Flowthru.Lib.dll'] })).includes('binaries-changed'));
  assert.ok(codes(judge({ ...okInputs(), unresolved: ['x.cs'] })).includes('source-path-unresolvable'));
  assert.ok(codes(judge({ ...okInputs(), coverageFiles: 2 })).includes('coverage-xml-ambiguous'));
});

const EMPTY = '<?xml version="1.0"?>\n<coverage line-rate="0" branch-rate="0" lines-covered="0" lines-valid="0" branches-covered="0" branches-valid="0">\n  <sources />\n  <packages />\n</coverage>';
const PROFILER = 'No code coverage data available. Profiler was not initialized.';

test('judge: a profiler that never attached fails closed, whatever the report says', () => {
  const v = judge({ ...okInputs(), profilerFailure: PROFILER });
  assert.equal(v.status, 'error');
  assert.ok(codes(v).includes('profiler-not-initialized'));
  const empty = judge({ ...okInputs(), coverage: parseCobertura(EMPTY), profilerFailure: PROFILER });
  assert.deepEqual(codes(empty).sort(), ['lines-valid-zero', 'profiler-not-initialized', 'target-not-instrumented']);
});

test('judge: an empty report is accepted only for a target with no code, and says so', () => {
  const empty = parseCobertura(EMPTY);
  const umbrella = judge({ ...okInputs(), coverage: empty, target: { assembly: 'Flowthru', hasCode: false } });
  assert.equal(umbrella.status, 'ok');
  assert.deepEqual(umbrella.warnings.map((w) => w.code).sort(), ['empty-report-accepted', 'target-has-no-code', 'tests-not-run']);
  // The same empty report anywhere else is a failed collection.
  assert.ok(codes(judge({ ...okInputs(), coverage: empty })).includes('lines-valid-zero'));
  assert.ok(codes(judge({ ...okInputs(), coverage: empty, kind: 'example', target: null })).includes('lines-valid-zero'));
  assert.ok(codes(judge({ ...okInputs(), coverage: empty, target: null })).includes('lines-valid-zero'));
  // ...and so is an empty report for a no-code target when the profiler failed.
  const failed = judge({ ...okInputs(), coverage: empty, target: { assembly: 'Flowthru', hasCode: false }, profilerFailure: PROFILER });
  assert.deepEqual(codes(failed).sort(), ['lines-valid-zero', 'profiler-not-initialized']);
});

test('judge: a filter that selects nothing fails closed; any filter is flagged', () => {
  const empty = parseTrx('<TestRun><ResultSummary outcome="Completed"><Counters total="0" /></ResultSummary></TestRun>');
  const v = judge({ ...okInputs(), trx: empty, filter: 'FullyQualifiedName~Nope' });
  assert.ok(codes(v).includes('no-tests-passed'));
  assert.ok(v.warnings.some((w) => w.code === 'filtered'));
});

test('judge: an example must select exactly one test and hit something', () => {
  const ex = { ...okInputs(), kind: 'example', target: null };
  assert.ok(codes(judge(ex)).includes('example-selection')); // fixture has 2 results
  const one = parseTrx('<TestRun><Results><UnitTestResult testName="Example_ExecutesSuccessfully(Minimal)" outcome="Passed" /></Results></TestRun>');
  assert.equal(judge({ ...ex, exampleName: 'Minimal', trx: one }).status, 'ok');
  assert.ok(codes(judge({ ...ex, exampleName: 'Iris', trx: one })).includes('example-selection'));
});

test('a filter cannot be combined with examples', () => {
  assert.match(optionProblem({ filter: 'TestCategory!=RequiresDocker', examples: 'all' }), /cannot be combined with --examples/);
  assert.match(optionProblem({ filter: 'X', examples: 'Iris' }), /--examples/);
  assert.equal(optionProblem({ filter: 'X', examples: 'none' }), null);
  assert.equal(optionProblem({ filter: null, examples: 'all' }), null);
});

test('examples without a collector each get a collector-missing result, not an entry', () => {
  const examples = [{ name: 'Iris' }, { name: 'Minimal' }];
  const { entries, results } = exampleEntries(examples, {
    collector: null, binDir: '/pub', dll: 'X.dll', toolPackage: 'Microsoft.CodeCoverage',
  });
  assert.deepEqual(entries, []);
  assert.deepEqual(results.map((r) => [r.kind, r.name, r.status, r.errors[0].code]), [
    ['example', 'Iris', 'error', 'collector-missing'],
    ['example', 'Minimal', 'error', 'collector-missing'],
  ]);
});

test('examples with a collector become entries that share it', () => {
  const collector = { adapterPath: '/a', version: '18.13.0' };
  const { entries, results } = exampleEntries([{ name: 'Iris' }], {
    collector, binDir: '/pub', dll: 'X.dll', toolPackage: 'Microsoft.CodeCoverage',
  });
  assert.deepEqual(results, []);
  assert.deepEqual(entries, [{ kind: 'example', name: 'Iris', binDir: '/pub', dll: 'X.dll', collector, target: null }]);
});
