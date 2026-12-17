/**
 * Pure helpers for stage-coverage.mjs: which coverage runs it stages, when an
 * entry is stale, what the solution's projects are, and who owns a source file.
 *
 * Kept free of I/O so stage-lib.test.mjs can pin every rule with fixtures.
 */

import { createHash } from 'node:crypto';
import { basename, dirname } from 'node:path';
import {
  MANIFEST_SCHEMA,
  entryKey,
  newerFailures,
  newestOkResults,
} from '../../../../../../scripts/coverage-runner/overlay.mjs';

export { entryKey };

export const RUN_SCHEMA = MANIFEST_SCHEMA;
export const STAGED_SCHEMA = 'flowthru.coverage-staged/v3';

/** The test project every example entry runs in. */
export const EXAMPLES_TEST_DIR = 'tests/integration/Flowthru.Tests.Examples/';

const RERUN = 'node scripts/coverage-runner/run.mjs --projects default --examples all';

/**
 * Why a run can't be staged on its own (--run). Empty when it can. Only a
 * full run qualifies, and only one that finished, passed, was not filtered and
 * measured every library test project and every example. Never consults
 * anything but the manifest, so the reasons are what the run says about itself.
 */
export function runProblems(manifest) {
  const p = [];
  const id = manifest?.run_id ?? '(no run id)';
  if (manifest?.schema !== RUN_SCHEMA) {
    p.push(
      `run ${id} has manifest schema ${JSON.stringify(manifest?.schema)}; staging reads ${RUN_SCHEMA} only ` +
        `(older runs carry no measured tree). Re-run coverage: ${RERUN}`
    );
    return p;
  }
  if (manifest.status === 'running' || !manifest.finished_at) {
    p.push(`run ${id} never finished (status ${manifest.status}); it was killed or is still running`);
  } else if (manifest.status !== 'passed') {
    const why = [
      ...(manifest.errors ?? []).map((e) => e.code),
      ...(manifest.summary?.errored ?? []).map((n) => `${n} errored`),
    ];
    p.push(`run ${id} did not pass (status ${manifest.status}${why.length ? `: ${why.join(', ')}` : ''})`);
  }
  if (manifest.scope?.kind !== 'full') {
    p.push(
      `run ${id} is a ${manifest.scope?.kind ?? 'unknown'} run; --run stages a full run only. ` +
        `Stage the overlay of every run instead (no --run), or take a full run: ${RERUN}`
    );
  }
  if (manifest.invocation?.filtered) {
    p.push(`run ${id} was filtered (--filter ${JSON.stringify(manifest.invocation.filter)}); it is not a complete measurement`);
  }
  if (!manifest.scope?.complete_library_set) {
    const missing = manifest.scope?.unselected_library_projects ?? [];
    p.push(`run ${id} did not measure every library test project${missing.length ? ` (not measured: ${missing.join(', ')})` : ''}`);
  }
  if (!manifest.scope?.complete_example_set) {
    p.push(`run ${id} did not measure every example (selection ${JSON.stringify(manifest.invocation?.selection?.examples)})`);
  }
  for (const r of manifest.results ?? []) {
    if (r.status !== 'ok') {
      p.push(`run ${id}: ${r.kind} ${r.name} is ${r.status} (${(r.errors ?? []).map((e) => e.code).join(', ')})`);
    }
  }
  return p;
}

/**
 * The overlay of `runs` ([{ manifest, dir }], any schema). For each entry,
 * `candidates` lists every finished run in which it passed, newest first (the
 * first is newestOkResults' pick); staging judges them against the staged
 * tree and takes the best (see pickCandidate). Also: the entries whose latest
 * attempt failed after their newest pass (`failures`, from newerFailures),
 * and the runs left out with the reason (`ignored`: older manifest schemas,
 * and runs that never finished).
 */
export function overlaySelection(runs) {
  const ignored = [];
  const usable = [];
  for (const run of runs) {
    const m = run.manifest;
    const id = m?.run_id ?? basename(run.dir ?? '');
    if (m?.schema !== RUN_SCHEMA) {
      ignored.push({
        RunId: id,
        Reason: `manifest schema ${JSON.stringify(m?.schema ?? null)}: the overlay reads ${RUN_SCHEMA} runs only (older runs carry no measured tree)`,
      });
    } else if (m.status === 'running' || !m.finished_at) {
      ignored.push({ RunId: id, Reason: `never finished (status ${m.status}): still running, or killed` });
    } else {
      usable.push(run);
    }
  }
  const newest = newestOkResults(usable);
  const ordered = [...usable].sort(
    (a, b) =>
      Date.parse(b.manifest.started_at) - Date.parse(a.manifest.started_at) ||
      (a.manifest.run_id < b.manifest.run_id ? 1 : -1)
  );
  const candidates = new Map();
  for (const run of ordered) {
    for (const result of run.manifest.results ?? []) {
      if (result.status !== 'ok') continue;
      const key = entryKey(result);
      if (!candidates.has(key)) candidates.set(key, []);
      candidates.get(key).push({ run, result });
    }
  }
  return {
    candidates,
    failures: newerFailures(usable, newest),
    ignored: ignored.sort((a, b) => a.RunId.localeCompare(b.RunId)),
  };
}

/**
 * The candidate to stage for one entry, from its passing results newest first:
 * the newest that is wholly fresh (nothing it measured changed since), else
 * the newest that is only partly stale (its changed files are dropped), else
 * the newest. `judge(candidate)` returns { whole, dropped } (see judgeEntry);
 * it is called lazily, newest first, and not past the first wholly fresh one.
 * So an edit since reverted does not penalise the older run that matches the
 * staged tree again.
 */
export function pickCandidate(candidates, judge) {
  let partly = null;
  let any = null;
  for (const c of candidates) {
    const j = { ...c, ...judge(c) };
    any ??= j;
    if (j.whole === null || j.whole.length > 0) continue;
    if (j.dropped.length === 0) return j;
    partly ??= j;
  }
  return partly ?? any;
}

const dirOf = (path) => (path ? path.slice(0, path.lastIndexOf('/') + 1) : '');

/**
 * The repo paths of the projects a csproj references through ProjectReference,
 * resolved against `$(RepoRoot)` and the csproj's own directory. Wildcard
 * references (the examples harness's `examples/**\/*.csproj`) are left out:
 * each example is its own entry.
 */
export function projectReferences(csprojText, csprojPath) {
  const base = dirOf(csprojPath);
  const out = [];
  for (const m of String(csprojText ?? '').matchAll(/<ProjectReference\b[^>]*\bInclude="([^"]+)"/g)) {
    let ref = m[1].replaceAll('\\', '/');
    if (ref.includes('*')) continue;
    ref = ref.startsWith('$(RepoRoot)') ? ref.slice('$(RepoRoot)'.length) : base + ref;
    const parts = [];
    for (const part of ref.split('/')) {
      if (part === '..') parts.pop();
      else if (part !== '.' && part !== '') parts.push(part);
    }
    out.push(parts.join('/'));
  }
  return out;
}

/**
 * The directories of an entry's tests: its test project's (for an example,
 * its own project's and the examples harness's, which runs it), and those of
 * every project outside src/ they reference, transitively: the shared test
 * kits and helpers are part of every test that uses them. A change there
 * changes the tests, so every number they produced.
 *
 * @param refsOf csproj repo path -> repo paths it references (projectReferences)
 */
export function testDirs(result, refsOf = () => []) {
  const roots = result.kind === 'example' ? [`${EXAMPLES_TEST_DIR}Flowthru.Tests.Examples.csproj`, result.csproj] : [result.csproj];
  const seen = new Set();
  const queue = roots.filter(Boolean);
  while (queue.length > 0) {
    const csproj = queue.shift();
    if (seen.has(csproj)) continue;
    seen.add(csproj);
    for (const ref of refsOf(csproj)) if (!ref.startsWith('src/')) queue.push(ref);
  }
  const dirs = [...seen].map(dirOf);
  // An example's data/ is beside the src/ its project is in, and its run reads it.
  if (result.kind === 'example') dirs.push(result.csproj?.match(/^(examples\/[^/]+\/[^/]+\/)src\//)?.[1].concat('data/'));
  return [...new Set(dirs.filter(Boolean))];
}

/** File names that configure the build of every project under their directory. */
const ANCESTOR_BUILD_FILES = new Set([
  'directory.build.props',
  'directory.build.targets',
  'directory.packages.props',
  'nuget.config',
  'global.json',
]);

/**
 * Whether a changed file changes how every project builds or every test runs:
 * MSBuild logic shared repo-wide (the root build/ directory, and the .props
 * and .targets under src/, which Directory.Build.targets imports everywhere
 * and the packages ship to consumers).
 */
export function isRepoBuildFile(f) {
  return f.startsWith('build/') || (f.startsWith('src/') && /\.(props|targets)$/.test(f));
}

/**
 * Whether a changed file is a build input of the project in `dir`: its csproj,
 * .props, .targets, lock file, or anything under its build/ directory (the
 * MSBuild logic and the content it ships, such as the Python worker). Other
 * non-source files (docs, the analyzers' release notes) build nothing; no
 * library declares an embedded resource.
 */
export function isProjectBuildFile(f, dir) {
  if (!f.startsWith(dir)) return false;
  const rel = f.slice(dir.length);
  return /\.(csproj|props|targets)$/.test(rel) || rel.endsWith('packages.lock.json') || rel.startsWith('build/');
}

/**
 * What the changes since an entry's run do to it.
 *
 * `whole`: changed files that invalidate the whole entry: a file of its tests
 * (testDirs), the coverage settings file, a repo-wide build file
 * (isRepoBuildFile), a Directory.Build.* / Directory.Packages.props /
 * NuGet.config / global.json in a directory above any of its projects, or a
 * build input (isProjectBuildFile) of a project whose code it measured
 * (`buildDirs`: its target's directory and those of the libraries owning the
 * files its report covers). null when the tree it measured is gone, which
 * invalidates it too.
 *
 * `dropped`: changed files its report covers. Only these lose its facts:
 * every other file it measured is byte-identical in the staged tree, so its
 * facts for them still hold.
 *
 * @param changed   repo paths that differ between its run's tree and the staged tree, or null
 * @param covered   Set of repo paths its report covers
 * @param tests     testDirs(result, refsOf)
 * @param buildDirs project directories whose build inputs it depends on
 * @param settings  repo path of the coverage settings file the run used
 */
export function judgeEntry(changed, { covered, tests, buildDirs, settings }) {
  if (changed === null) return { whole: null, dropped: [] };
  const projectDirs = [...tests, ...buildDirs];
  const aboveAProject = (f) => {
    const name = f.slice(f.lastIndexOf('/') + 1).toLowerCase();
    return ANCESTOR_BUILD_FILES.has(name) && projectDirs.some((d) => d.startsWith(dirOf(f)));
  };
  const whole = changed.filter(
    (f) =>
      f === settings ||
      tests.some((d) => f.startsWith(d)) ||
      isRepoBuildFile(f) ||
      aboveAProject(f) ||
      buildDirs.some((d) => isProjectBuildFile(f, d))
  );
  const dropped = changed.filter((f) => covered.has(f) && !whole.includes(f));
  return { whole: whole.sort(), dropped: dropped.sort() };
}

/**
 * Why an entry is wholly stale, in a few words, or "" when it is not. `files`
 * is judgeEntry's `whole`: null when the tree it measured is gone.
 */
export function staleReason(files, tree) {
  if (files === null) return `the tree it measured (${tree || 'none recorded'}) is no longer in the repository`;
  if (files.length === 0) return '';
  const shown = files.slice(0, 3).join(', ');
  return `${files.length} file(s) of its tests, settings or build changed since: ${shown}${files.length > 3 ? ', …' : ''}`;
}

/**
 * An id for what was staged: the run's own id in single-run mode, else
 * `overlay-<UTC stamp>-<tree prefix>`.
 */
export function stagedId({ mode, runId, stagedAt, tree }) {
  if (mode === 'single-run') return runId;
  return `overlay-${stagedAt.replace(/[-:]/g, '').replace(/\.\d+Z$/, 'Z')}-${tree.slice(0, 8)}`;
}

const SUBGROUPS = { core: 'Core', extensions: 'Extensions', misc: 'Misc' };

/**
 * How many distinct libraries depend on each library, transitively, through
 * ProjectReference (the reverse closure): the heatmap orders libraries by it,
 * most dependents first. Every library row counts as a dependent, the umbrella
 * package included though it has no code of its own. A library nothing
 * references counts 0.
 *
 * @param libraries rows of projectManifest() whose ProjectType is Library
 * @param refsOf    csproj repo path -> repo paths it references (projectReferences)
 */
export function libraryDependents(libraries, refsOf) {
  const nameOf = new Map(libraries.map((l) => [l.Csproj, l.AssemblyName]));
  const counts = new Map(libraries.map((l) => [l.AssemblyName, 0]));
  for (const lib of libraries) {
    const seen = new Set();
    const queue = [...refsOf(lib.Csproj)];
    while (queue.length > 0) {
      const csproj = queue.shift();
      if (seen.has(csproj) || csproj === lib.Csproj) continue;
      seen.add(csproj);
      queue.push(...refsOf(csproj));
    }
    for (const csproj of seen) {
      const name = nameOf.get(csproj);
      if (name !== undefined) counts.set(name, counts.get(name) + 1);
    }
  }
  return counts;
}

/**
 * The project manifest: every project in the solution, plus every example
 * executable (examples are discovered from disk the way the coverage runner
 * discovers them, so the two agree on what an example is).
 *
 * @param slnxPaths    repo-relative csproj paths listed in Flowthru.slnx
 * @param exampleExes  repo-relative csproj paths of example executables
 * @param exampleOther repo-relative csproj paths under examples/ that are not executables
 * @param readCsproj   (path) => csproj text
 * @param hasCode      (projectDir) => whether the directory holds a .cs file
 */
export function projectManifest({ slnxPaths, exampleExes, exampleOther, readCsproj, hasCode }) {
  const inSolution = new Set(slnxPaths);
  const all = [...new Set([...slnxPaths, ...exampleExes, ...exampleOther])].sort();
  const exes = new Set(exampleExes);
  const rows = [];
  for (const csproj of all) {
    const text = readCsproj(csproj);
    const declared = text?.match(/<AssemblyName>\s*([^<\s]+)\s*<\/AssemblyName>/)?.[1];
    const assemblyName = declared && !declared.includes('$(') ? declared : basename(csproj, '.csproj');
    const projectDir = dirname(csproj) + '/';
    const seg = csproj.split('/');
    let type;
    let subgroup = '';
    if (seg[0] === 'src' && SUBGROUPS[seg[1]]) {
      type = 'Library';
      subgroup = SUBGROUPS[seg[1]];
    } else if (seg[0] === 'tests' && SUBGROUPS[seg[1]]) {
      type = 'LibraryTest';
      subgroup = SUBGROUPS[seg[1]];
    } else if (seg[0] === 'tests' && seg[1] === 'integration') {
      type = 'IntegrationTest';
    } else if (seg[0] === 'tests' && seg[1] === 'helpers') {
      type = 'TestSupport';
    } else if (seg[0] === 'examples') {
      type = exes.has(csproj) ? 'Example' : 'ExampleSupport';
    } else {
      type = 'Other';
    }
    rows.push({
      AssemblyName: assemblyName,
      ProjectType: type,
      Subgroup: subgroup,
      Csproj: csproj,
      ProjectDir: projectDir,
      InSolution: inSolution.has(csproj),
      HasCode: hasCode(projectDir),
    });
  }
  return rows;
}

/** The Library project whose directory holds `repoPath` (longest prefix wins), or null. */
export function ownerOf(repoPath, libraries) {
  let best = null;
  for (const lib of libraries) {
    if (repoPath.startsWith(lib.ProjectDir) && (!best || lib.ProjectDir.length > best.ProjectDir.length)) {
      best = lib;
    }
  }
  return best;
}

/**
 * The settings' Sources/Exclude patterns as RegExps. They are .NET regular
 * expressions over absolute paths; the ones a runsettings file uses
 * (character classes, groups, anchors) read the same in JavaScript. The
 * collector matches them without regard to case.
 */
export function sourcePatterns(patterns) {
  return (patterns ?? []).map((pattern) => ({ pattern, re: new RegExp(pattern, 'i') }));
}

/** The first Sources/Exclude pattern that matches the absolute `path`, or "". */
export function excludedBy(path, patterns) {
  for (const p of patterns) if (p.re.test(path)) return p.pattern;
  return '';
}

/**
 * The attribute names an Attributes/Exclude list names, as source writes
 * them: `^System\.ObsoleteAttribute$` -> "Obsolete". Each pattern must name
 * one type (anchored, escaped dots); anything looser can't be matched against
 * source text and is refused.
 */
export function attributeNames(patterns) {
  return (patterns ?? []).map((pattern) => {
    const m = String(pattern).match(/^\^((?:[A-Za-z_]\w*\\\.)*[A-Za-z_]\w*)\$$/);
    if (!m) throw new Error(`Attributes/Exclude pattern ${JSON.stringify(pattern)} does not name one type (^Namespace\\.TypeAttribute$)`);
    return m[1].split('\\.').pop().replace(/Attribute$/, '');
  });
}

/**
 * The highest line number each source file has in a Cobertura report, keyed
 * by the class `filename` attribute as written (relative to the report's one
 * `<source>`, or a URL or absolute path when the report is broken). A text
 * scan: classes hold their method and class lines, so the last class opened
 * owns every `<line>` until the next.
 */
export function reportedMaxLines(xml) {
  return new Map([...reportedLines(xml)].map(([file, lines]) => [file, Math.max(0, ...lines)]));
}

/** The instrumented line numbers of each source file in a Cobertura report, keyed as in {@link reportedMaxLines}. */
export function reportedLines(xml) {
  const lines = new Map();
  let file = null;
  const re = /<class\b[^>]*?\bfilename="([^"]*)"|<line\b[^>]*?\bnumber="(\d+)"/g;
  for (const m of String(xml).matchAll(re)) {
    if (m[1] !== undefined) {
      file = decodeXml(m[1]);
      if (!lines.has(file)) lines.set(file, new Set());
    } else if (file !== null) {
      lines.get(file).add(Number(m[2]));
    }
  }
  return lines;
}

/** A digest of a set of line numbers: equal sets, equal digests. */
export function linesDigest(lines) {
  return createHash('sha256').update([...lines].sort((a, b) => a - b).join(',')).digest('hex').slice(0, 16);
}

/** A Cobertura report's root totals, from the `<coverage>` element's attributes. */
export function reportTotals(xml) {
  const root = String(xml).match(/<coverage\b[^>]*>/)?.[0] ?? '';
  const attr = (name) => {
    const v = root.match(new RegExp(`\\b${name}="(\\d+)"`))?.[1];
    return v === undefined ? null : Number(v);
  };
  return {
    lines_valid: attr('lines-valid'),
    lines_covered: attr('lines-covered'),
    branches_valid: attr('branches-valid'),
    branches_covered: attr('branches-covered'),
  };
}

function decodeXml(s) {
  return s.replace(/&(lt|gt|quot|apos|amp|#\d+|#x[0-9a-f]+);/gi, (_, e) => {
    const named = { lt: '<', gt: '>', quot: '"', apos: "'", amp: '&' }[e.toLowerCase()];
    if (named) return named;
    return String.fromCodePoint(e[1].toLowerCase() === 'x' ? parseInt(e.slice(2), 16) : Number(e.slice(1)));
  });
}

/**
 * How a run measured, apart from which source: build configuration, coverage
 * tool and version, instrumentation, and settings hash. Two runs with the same
 * id instrument the same source the same way; which source each measured is
 * the tree, judged per entry by staleness.
 */
/**
 * Why a run measured differently from the reference run, apart from which
 * source: configuration, coverage tool and version, instrumentation or
 * settings. Empty when it measured the same way. An entry measured
 * differently is stale, like one whose source changed: its numbers do not
 * compare with the staged build's.
 */
export function buildMismatch(manifest, reference) {
  const parts = (m) => {
    const tool = m.toolchain?.coverage_tool ?? {};
    return [
      ['configuration', m.invocation?.configuration ?? ''],
      ['coverage tool', `${tool.name ?? ''} ${[tool.version ?? []].flat().join(',')}`.trim()],
      ['instrumentation', tool.instrumentation ?? ''],
      ['settings sha256', (m.runsettings?.sha256 ?? '').slice(0, 8)],
    ];
  };
  const theirs = parts(reference);
  const differ = parts(manifest)
    .map(([name, value], i) => [name, value, theirs[i][1]])
    .filter(([, value, ref]) => value !== ref)
    .map(([name, value, ref]) => `${name} ${value || 'none'}, the staged build's ${ref || 'none'}`);
  return differ.length === 0 ? '' : `measured with different coverage settings (${differ.join('; ')})`;
}

export function buildId(manifest) {
  const tool = manifest.toolchain?.coverage_tool ?? {};
  const version = [tool.version ?? []].flat().join(',');
  return [
    manifest.invocation?.configuration ?? '',
    `${tool.name ?? ''} ${version}`.trim(),
    tool.instrumentation ?? '',
    manifest.runsettings?.sha256 ?? '',
  ].join('/');
}

/**
 * How often a C# source applies each of `names`, as `Name:count` pairs joined
 * by `;` (`ExcludeFromCodeCoverage:2;Obsolete:1`), or "" when it applies none.
 * A text match: the name, optionally namespace-qualified and with or without
 * the `Attribute` suffix, opening an attribute list (`[Name`) or following a
 * comma inside one (`[A, Name(...)]`).
 */
export function attributeUses(text, names) {
  const uses = [];
  for (const name of names) {
    const re = new RegExp(`[\\[,]\\s*(?:global::)?(?:[A-Za-z_]\\w*\\.)*${name}(?:Attribute)?\\s*[\\](,]`, 'g');
    const n = (String(text).match(re) ?? []).length;
    if (n > 0) uses.push(`${name}:${n}`);
  }
  return uses.join(';');
}

/** Lines in a file the way an editor numbers them: a trailing newline ends the last line. */
export function countLines(buf) {
  if (buf.length === 0) return 0;
  let n = 0;
  for (const b of buf) if (b === 10) n += 1;
  return buf[buf.length - 1] === 10 ? n : n + 1;
}

/** RFC 4180 CSV, header from the first row's keys (or `columns`). */
export function toCsv(rows, columns) {
  const cols = columns ?? Object.keys(rows[0] ?? {});
  const cell = (v) => {
    const s = v === null || v === undefined ? '' : String(v);
    return /[",\r\n]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s;
  };
  return [cols.join(','), ...rows.map((r) => cols.map((c) => cell(r[c])).join(','))].join('\n') + '\n';
}

/**
 * Parse CSV written by {@link toCsv}: a header row, then one record per line,
 * fields quoted when they hold a comma, quote or newline. Returns objects
 * keyed by header.
 */
export function fromCsv(text) {
  const records = [];
  let row = [];
  let field = '';
  let quoted = false;
  for (let i = 0; i < text.length; i += 1) {
    const ch = text[i];
    if (quoted) {
      if (ch === '"' && text[i + 1] === '"') {
        field += '"';
        i += 1;
      } else if (ch === '"') quoted = false;
      else field += ch;
    } else if (ch === '"') quoted = true;
    else if (ch === ',') {
      row.push(field);
      field = '';
    } else if (ch === '\n' || ch === '\r') {
      if (ch === '\r' && text[i + 1] === '\n') i += 1;
      row.push(field);
      records.push(row);
      row = [];
      field = '';
    } else field += ch;
  }
  if (field !== '' || row.length > 0) {
    row.push(field);
    records.push(row);
  }
  const [header = [], ...body] = records;
  return body.map((r) => Object.fromEntries(header.map((h, j) => [h, r[j] ?? ''])));
}
