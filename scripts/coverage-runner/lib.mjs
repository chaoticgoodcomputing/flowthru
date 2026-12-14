/**
 * Pure helpers for the coverage runner (scripts/coverage-runner/run.mjs): parsing the
 * artifacts one `dotnet test` run leaves behind (TRX log, Cobertura XML,
 * .deps.json) and deciding whether that run is trustworthy.
 *
 * Both TRX and Cobertura here are machine-written (by vstest, and by the
 * runner's rewrite of the coverage collector's report) with a fixed shape, so they are read with anchored regular expressions rather than a
 * general XML parser (the repo carries no XML dependency for Node). Anything the
 * patterns do not recognise surfaces as a missing value, which the verdict
 * functions treat as an error, never as zero.
 *
 * Kept free of I/O except where a function says so, so lib.test.mjs can pin the
 * fail-closed rules with fixtures.
 */

import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { basename, isAbsolute, join, relative, sep } from 'node:path';

/** Decode the five predefined XML entities plus numeric references. */
export function xmlUnescape(s) {
  return s
    .replace(/&#x([0-9a-fA-F]+);/g, (_, h) => String.fromCodePoint(parseInt(h, 16)))
    .replace(/&#(\d+);/g, (_, d) => String.fromCodePoint(parseInt(d, 10)))
    .replace(/&lt;/g, '<')
    .replace(/&gt;/g, '>')
    .replace(/&quot;/g, '"')
    .replace(/&apos;/g, "'")
    .replace(/&amp;/g, '&');
}

function attrs(tagText) {
  const out = {};
  for (const m of tagText.matchAll(/([A-Za-z_][\w.-]*)="([^"]*)"/g)) {
    out[m[1]] = xmlUnescape(m[2]);
  }
  return out;
}

const COUNTER_KEYS = [
  'total',
  'executed',
  'passed',
  'failed',
  'error',
  'timeout',
  'aborted',
  'inconclusive',
  'passedButRunAborted',
  'notRunnable',
  'notExecuted',
  'disconnected',
  'warning',
  'completed',
  'inProgress',
  'pending',
];

/**
 * Parse a vstest TRX log.
 *
 * Returns the run-level outcome, vstest's own `<Counters>`, a tally of every
 * `<UnitTestResult outcome>` (the authoritative per-test view: an NUnit
 * Assume.That failure, which is how gated tiers skip, lands here as
 * `NotExecuted` even when the console summary prints `Skipped: 0`), the tests
 * that did not pass (class, name, first message line), and a count of those
 * tests per distinct (outcome, first message line), which names each skipped
 * gated tier once.
 */
export function parseTrx(text, { maxNotPassed = 500 } = {}) {
  const summaryMatch = text.match(/<ResultSummary\b([^>]*)>/);
  const countersMatch = text.match(/<Counters\b([^>]*)\/>/);
  const counters = {};
  if (countersMatch) {
    const a = attrs(countersMatch[1]);
    for (const k of COUNTER_KEYS) {
      if (a[k] !== undefined) counters[k] = Number(a[k]);
    }
  }

  // testId -> fully-qualified class, from <TestDefinitions>; a gated backend
  // tier is usually only identifiable by its fixture class
  // (e.g. S3GatewayLaws<LiveS3Backend>), not by the test name.
  const classById = new Map();
  for (const m of text.matchAll(/<UnitTest\b[^>]*\bid="([^"]+)"[^>]*>[\s\S]*?<TestMethod\b[^>]*\bclassName="([^"]*)"/g)) {
    classById.set(m[1], xmlUnescape(m[2]));
  }

  const byOutcome = {};
  const notPassed = [];
  const notPassedReasons = {};
  let results = 0;
  const testNames = [];
  const resultRe = /<UnitTestResult\b([^>]*?)(?:\/>|>([\s\S]*?)<\/UnitTestResult>)/g;
  for (const m of text.matchAll(resultRe)) {
    results += 1;
    const a = attrs(m[1]);
    const outcome = a.outcome ?? 'Unknown';
    if (testNames.length < 10) testNames.push(a.testName ?? null);
    byOutcome[outcome] = (byOutcome[outcome] ?? 0) + 1;
    if (outcome !== 'Passed') {
      const body = m[2] ?? '';
      const msg = body.match(/<Message>([\s\S]*?)<\/Message>/);
      const firstLine = msg ? xmlUnescape(msg[1]).trim().split('\n')[0].slice(0, 300) : null;
      const reasonKey = `${outcome}: ${firstLine ?? '(no message)'}`;
      notPassedReasons[reasonKey] = (notPassedReasons[reasonKey] ?? 0) + 1;
      if (notPassed.length < maxNotPassed) {
        notPassed.push({
          class: classById.get(a.testId) ?? null,
          name: a.testName ?? null,
          outcome,
          message: firstLine,
        });
      }
    }
  }

  return {
    outcome: summaryMatch ? (attrs(summaryMatch[1]).outcome ?? null) : null,
    counters: countersMatch ? counters : null,
    results,
    testNames,
    byOutcome,
    notPassed,
    notPassedReasons,
    notPassedTruncated: results - (byOutcome.Passed ?? 0) > notPassed.length,
  };
}

/**
 * Parse a Cobertura report in the pipeline's shape (scripts/coverage-runner/mscc.mjs
 * writes it from the collector's output).
 *
 * Root attributes are the report's totals over unique (file, line). Per package, lines are counted
 * from the class-level `<lines>` (method-level `<lines>` repeat them) and
 * de-duplicated by (file, line), so a line shared by a class and its nested
 * state machine counts once.
 */
export function parseCobertura(text) {
  const rootMatch = text.match(/<coverage\b([^>]*)>/);
  if (!rootMatch) return null;
  const root = attrs(rootMatch[1]);
  const sources = [...text.matchAll(/<source>([\s\S]*?)<\/source>/g)].map((m) =>
    xmlUnescape(m[1]).trim()
  );

  const packages = [];
  const files = new Set();
  const pkgRe = /<package\b([^>]*)>([\s\S]*?)<\/package>/g;
  for (const pm of text.matchAll(pkgRe)) {
    const pa = attrs(pm[1]);
    const lineHits = new Map(); // "file\u0000line" -> max hits
    const pkgFiles = new Set();
    let classes = 0;
    const classRe = /<class\b([^>]*)>([\s\S]*?)<\/class>/g;
    for (const cm of pm[2].matchAll(classRe)) {
      classes += 1;
      const ca = attrs(cm[1]);
      const filename = ca.filename ?? '';
      pkgFiles.add(filename);
      files.add(filename);
      const body = cm[2];
      const afterMethods = body.includes('</methods>')
        ? body.slice(body.lastIndexOf('</methods>'))
        : body.replace(/<methods\s*\/>/, '');
      for (const lm of afterMethods.matchAll(/<line\b[^>]*\bnumber="(\d+)"[^>]*\bhits="(\d+)"/g)) {
        const key = `${filename}\u0000${lm[1]}`;
        const hits = Number(lm[2]);
        lineHits.set(key, Math.max(lineHits.get(key) ?? 0, hits));
      }
    }
    let covered = 0;
    for (const h of lineHits.values()) if (h > 0) covered += 1;
    packages.push({
      name: pa.name,
      classes,
      files: pkgFiles.size,
      linesValid: lineHits.size,
      linesCovered: covered,
    });
  }

  const num = (k) => (root[k] === undefined ? null : Number(root[k]));
  return {
    linesValid: num('lines-valid'),
    linesCovered: num('lines-covered'),
    branchesValid: num('branches-valid'),
    branchesCovered: num('branches-covered'),
    sources,
    packages,
    filenames: [...files],
  };
}

/**
 * Resolve every Cobertura class filename to a repo-relative path.
 * `fileExists` is injectable for tests. A filename resolves when some
 * `<source>` joined with it (or the filename itself, if absolute) names an
 * existing file under `repoRoot`.
 */
export function resolveSourcePaths(filenames, sources, repoRoot, fileExists = existsSync) {
  const resolved = [];
  const unresolved = [];
  for (const f of filenames) {
    const candidates = isAbsolute(f) ? [f] : sources.map((s) => join(s, f));
    const hit = candidates.find((c) => fileExists(c));
    const rel = hit ? relative(repoRoot, hit) : null;
    if (hit && rel && !rel.startsWith('..') && !isAbsolute(rel)) {
      resolved.push(rel.split(sep).join('/'));
    } else {
      unresolved.push(f);
    }
  }
  return { resolved, unresolved };
}

/** Project paths listed in Flowthru.slnx (forward-slash, repo-relative). */
export function slnxProjects(slnxText) {
  return [...slnxText.matchAll(/<Project\s+Path="([^"]+)"/g)].map((m) => m[1]);
}

/** Where the library test projects live; their coverage is the default set. */
export const LIBRARY_TEST_DIRS = ['tests/core/', 'tests/extensions/', 'tests/misc/'];

/**
 * The library test projects a default run measures: every `*.Tests.csproj` the
 * solution lists under {@link LIBRARY_TEST_DIRS}, by name. Each is one coverage
 * entry and one Codecov flag.
 */
export function libraryTestProjects(slnxText) {
  return slnxProjects(slnxText)
    .filter((p) => LIBRARY_TEST_DIRS.some((d) => p.startsWith(d)) && p.endsWith('.Tests.csproj'))
    .map((csproj) => ({ name: basename(csproj, '.csproj'), csproj }))
    .sort((a, b) => a.name.localeCompare(b.name));
}

/**
 * The examples a run can measure: every `OutputType=Exe` csproj under
 * `examples/` (item templates, bin and obj aside), whether or not the solution
 * lists it. Each is one coverage entry and one Codecov flag. Reads the tree
 * under `root`.
 */
export function exampleExecutables(root) {
  const out = [];
  const walk = (dir) => {
    for (const e of readdirSync(dir, { withFileTypes: true })) {
      if (e.name.startsWith('.') || e.name === 'bin' || e.name === 'obj' || e.name === 'item-templates') continue;
      const p = join(dir, e.name);
      if (e.isDirectory()) walk(p);
      else if (e.name.endsWith('.csproj') && /<OutputType>Exe<\/OutputType>/.test(readFileSync(p, 'utf8'))) {
        out.push({ name: basename(p, '.csproj'), csproj: relative(root, p).split(sep).join('/') });
      }
    }
  };
  walk(join(root, 'examples'));
  return out.sort((a, b) => a.name.localeCompare(b.name));
}

/**
 * Why a combination of runner options can't be honoured, or null.
 *
 * Each example runs as `--Tests:Example_ExecutesSuccessfully(<name>)`, and
 * vstest refuses a test-case filter alongside `/Tests`, so every example
 * would fail with an argument error that reads as a missing report.
 */
export function optionProblem(opts) {
  if (opts.filter && opts.examples !== 'none') {
    return '--filter selects tests inside test projects; it cannot be combined with --examples (each example is one named test). Run the examples without a filter.';
  }
  return null;
}

/**
 * The entries for the selected examples, or, when the examples harness has no
 * coverage collector in its restore graph, one `collector-missing` result per
 * example: the same verdict a test project without one gets.
 */
export function exampleEntries(examples, { collector, binDir, dll, toolPackage }) {
  if (!collector) {
    return {
      entries: [],
      results: examples.map((e) => ({
        kind: 'example', name: e.name, status: 'error',
        errors: [{ code: 'collector-missing', message: `${toolPackage} is not in the examples harness's restore graph` }],
        warnings: [],
      })),
    };
  }
  return { entries: examples.map((e) => ({ kind: 'example', ...e, binDir, dll, collector, target: null })), results: [] };
}

/**
 * The fail-closed verdict for one test-project (or example) run.
 *
 * Every condition that would make the XML untrustworthy is an error with a
 * stable code; consumers key off `status === "ok"`. Conditions that are honest
 * but worth surfacing (a filter, skipped tests, no mirror target) are warnings.
 */
export function judge({
  kind,
  exampleName = null,
  exitCode,
  timedOut,
  trx,
  coverage,
  coverageFiles,
  filter,
  target,
  unresolved,
  profilerFailure = null,
  binariesChanged = [],
}) {
  const errors = [];
  const warnings = [];
  const err = (code, message) => errors.push({ code, message });
  const warn = (code, message) => warnings.push({ code, message });

  if (profilerFailure) {
    err('profiler-not-initialized', `the coverage profiler never attached, so the report is empty whatever ran: ${profilerFailure}`);
  }
  if (binariesChanged.length > 0) {
    err('binaries-changed', `assemblies under test changed on disk during the run: ${binariesChanged.join(', ')}`);
  }
  if (timedOut) err('timeout', 'dotnet test exceeded the per-project timeout and was killed');

  if (!trx) {
    err('trx-missing', 'no TRX log was written');
  } else {
    const failed = (trx.byOutcome.Failed ?? 0) + (trx.byOutcome.Error ?? 0) + (trx.byOutcome.Timeout ?? 0) + (trx.byOutcome.Aborted ?? 0);
    if (failed > 0) err('tests-failed', `${failed} test(s) failed`);
    if (trx.results === 0 || (trx.byOutcome.Passed ?? 0) === 0) {
      err('no-tests-passed', `no test passed (${trx.results} result(s) in the TRX)`);
    }
    if (kind === 'example' && trx.results !== 1) {
      err('example-selection', `expected exactly one example test result, found ${trx.results}`);
    } else if (kind === 'example' && exampleName && trx.testNames[0] !== `Example_ExecutesSuccessfully(${exampleName})`) {
      err('example-selection', `the test that ran was ${trx.testNames[0]}, not Example_ExecutesSuccessfully(${exampleName})`);
    }
    const skipped = trx.results - (trx.byOutcome.Passed ?? 0) - failed;
    if (skipped > 0) {
      warn('tests-not-run', `${skipped} test(s) did not run (inconclusive/skipped/not executed); see tests.not_passed`);
    }
  }
  if (exitCode !== 0 && !errors.some((e) => e.code === 'tests-failed')) {
    err('dotnet-test-exit', `dotnet test exited ${exitCode}`);
  }

  if (coverageFiles === 0) {
    err('coverage-xml-missing', 'no Cobertura report was produced (collector missing, crashed, or killed)');
  } else if (coverageFiles > 1) {
    err('coverage-xml-ambiguous', `${coverageFiles} distinct coverage XMLs were produced for one run`);
  }
  if (coverage) {
    // The profiler reports only the assemblies the tests load. A project whose
    // target has no code (the umbrella package's tests) may load none, so an
    // empty report is its honest result. That is the ONE accepted empty
    // report, and only when the profiler demonstrably ran; anywhere else an
    // empty report means collection failed.
    if (!coverage.linesValid && target && !target.hasCode && !profilerFailure) {
      warn(
        'empty-report-accepted',
        `the report is empty: the tests loaded no measured assembly, which is expected because target ${target.assembly} has no code`
      );
    } else if (!coverage.linesValid) err('lines-valid-zero', 'coverage XML has lines-valid=0');
    if (kind === 'example' && !coverage.linesCovered) {
      err('zero-hits', 'the example covered no Flowthru lines at all');
    } else if (coverage.linesValid && !coverage.linesCovered) {
      warn('no-lines-covered', 'the XML covers no line of any package; it carries no measurement');
    }
  } else if (coverageFiles === 1) {
    err('coverage-xml-unparseable', 'coverage XML has no <coverage> root');
  }

  if (target) {
    if (!target.hasCode) {
      warn('target-has-no-code', `target ${target.assembly} has no C# sources, so nothing of it can be covered`);
    } else if (coverage) {
      const pkg = coverage.packages.find((p) => p.name === target.assembly);
      if (!pkg) {
        err('target-not-instrumented', `target ${target.assembly} is absent from the coverage XML`);
      } else if (pkg.linesCovered === 0) {
        err('target-zero-hits', `target ${target.assembly} has 0 covered lines`);
      }
    }
  } else if (kind === 'project') {
    warn('no-mirror-target', 'no src/ project mirrors this test project; every package in its XML is non-target');
  }

  if (unresolved.length > 0) {
    err(
      'source-path-unresolvable',
      `${unresolved.length} class filename(s) do not resolve to a file under the repo root, e.g. ${unresolved[0]}`
    );
  }
  if (filter) warn('filtered', `run restricted by --filter ${JSON.stringify(filter)}; not a complete measurement`);

  return { status: errors.length ? 'error' : 'ok', errors, warnings };
}
