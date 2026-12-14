/**
 * Pure helpers for stage-coverage.mjs: which coverage runs may be staged
 * together, what the solution's projects are, and who owns a source file.
 *
 * Kept free of I/O so stage-lib.test.mjs can pin every refusal with fixtures.
 */

import { basename, dirname } from 'node:path';

export const RUN_SCHEMA = 'flowthru.coverage-run/v2';
export const STAGED_SCHEMA = 'flowthru.coverage-staged/v2';

/** The settings fields (as the run manifest records them) that change what is measured. */
export const EFFECTIVE_RUNSETTINGS = [
  'module_include',
  'module_exclude',
  'attribute_exclude',
  'source_exclude',
  'merge_defaults',
  'skip_auto_properties',
  'dynamic_managed_instrumentation',
  'static_managed_instrumentation',
  'collect_from_child_processes',
  'include_test_assembly',
];

/**
 * Why a run manifest can't be staged as `role` ("library run" or
 * "examples run"). Empty when it can. Never consults anything but the
 * manifest, so the reasons are exactly what the run says about itself.
 */
export function runProblems(manifest, role) {
  const p = [];
  if (manifest?.schema !== RUN_SCHEMA) {
    p.push(`${role}: unknown manifest schema ${JSON.stringify(manifest?.schema)} (expected ${RUN_SCHEMA})`);
    return p;
  }
  if (manifest.status === 'running' || !manifest.finished_at) {
    p.push(`${role} ${manifest.run_id} never finished (status ${manifest.status}); it was killed or is still running`);
  } else if (manifest.status !== 'passed') {
    const why = [
      ...(manifest.errors ?? []).map((e) => e.code),
      ...(manifest.summary?.errored ?? []).map((n) => `${n} errored`),
    ];
    p.push(`${role} ${manifest.run_id} did not pass (status ${manifest.status}${why.length ? `: ${why.join(', ')}` : ''})`);
  }
  if (manifest.invocation?.filtered) {
    p.push(`${role} ${manifest.run_id} was filtered (--filter ${JSON.stringify(manifest.invocation.filter)}); it is not a complete measurement`);
  }
  for (const r of manifest.results ?? []) {
    if (r.status !== 'ok') {
      p.push(`${role} ${manifest.run_id}: ${r.kind} ${r.name} is ${r.status} (${(r.errors ?? []).map((e) => e.code).join(', ')})`);
    }
  }
  return p;
}

/** Library-side requirements on top of runProblems. */
export function libraryRunProblems(manifest) {
  const p = [];
  const projects = (manifest.results ?? []).filter((r) => r.kind === 'project');
  if (projects.length === 0) {
    p.push(`library run ${manifest.run_id} measured no test project (selection ${JSON.stringify(manifest.invocation?.selection?.projects)}); pass a library run`);
  } else if (!manifest.scope?.complete_library_set) {
    const missing = manifest.scope?.unselected_library_projects ?? [];
    p.push(
      `library run ${manifest.run_id} is not the complete library set` +
        (missing.length ? ` (not measured: ${missing.join(', ')})` : '') +
        `; re-run with --projects default`
    );
  }
  return p;
}

/**
 * Why an examples run can't be paired with a library run. Pairing needs the
 * same commit and the same working-tree state (so the same source was built),
 * the same build configuration and coverage tool, and the same effective
 * coverage settings. Nothing is waived: a mismatch means re-running.
 */
export function pairingProblems(lib, ex) {
  const p = [];
  const l = lib.repo ?? {};
  const e = ex.repo ?? {};
  if (l.commit !== e.commit) {
    p.push(`examples run ${ex.run_id} is for commit ${e.commit}, the library run ${lib.run_id} is for ${l.commit}`);
  } else if ((l.diff_sha256 ?? null) !== (e.diff_sha256 ?? null) || !!l.dirty !== !!e.dirty) {
    p.push(
      `examples run ${ex.run_id} and library run ${lib.run_id} measured different working trees ` +
        `(diff ${e.diff_sha256 ?? 'clean'} vs ${l.diff_sha256 ?? 'clean'}); run both from the same tree, ` +
        `e.g. one run with --examples all`
    );
  }
  if (lib.invocation?.configuration !== ex.invocation?.configuration) {
    p.push(`build configuration differs: ${ex.invocation?.configuration} (examples) vs ${lib.invocation?.configuration} (library)`);
  }
  const tool = (m) => {
    const t = m.toolchain?.coverage_tool ?? {};
    return JSON.stringify([t.name ?? null, t.version ?? null, t.instrumentation ?? null]);
  };
  if (tool(lib) !== tool(ex)) p.push(`coverage tool differs: ${tool(ex)} (examples) vs ${tool(lib)} (library)`);
  for (const k of EFFECTIVE_RUNSETTINGS) {
    const a = JSON.stringify(lib.runsettings?.[k] ?? null);
    const b = JSON.stringify(ex.runsettings?.[k] ?? null);
    if (a !== b) p.push(`runsettings ${k} differs: ${b} (examples) vs ${a} (library)`);
  }
  if ((lib.runsettings?.sha256 ?? null) !== (ex.runsettings?.sha256 ?? null)) {
    p.push(`runsettings file differs: sha256 ${ex.runsettings?.sha256} (examples) vs ${lib.runsettings?.sha256} (library)`);
  }
  return p;
}

/**
 * Paths whose content staging must read exactly as the run saw it: source
 * files (paths and line counts) and the solution (which projects exist). When
 * a run was dirty in none of them, the commit describes them and staging reads
 * them from git; otherwise only the working tree can, and only while it is
 * still byte-identical to what the run saw. Project files outside src/ are
 * read from the commit either way: a dirty one that renamed an assembly shows
 * up as an entry the manifest doesn't know, which the flow's contract refuses.
 * (Whether two runs built the same thing is a separate question, answered by
 * comparing their whole-tree digests in pairingProblems.)
 */
export function sourceInputPath(path) {
  return path.startsWith('src/') || path === 'Flowthru.slnx';
}

/** "commit" when the run's commit alone describes what it measured, else "worktree". */
export function treeMode(manifest) {
  const repo = manifest.repo ?? {};
  if (!repo.dirty) return 'commit';
  if (repo.dirty_files_truncated) return 'worktree';
  return (repo.dirty_files ?? []).some(sourceInputPath) ? 'worktree' : 'commit';
}

const SUBGROUPS = { core: 'Core', extensions: 'Extensions', misc: 'Misc' };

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
  const max = new Map();
  let file = null;
  const re = /<class\b[^>]*?\bfilename="([^"]*)"|<line\b[^>]*?\bnumber="(\d+)"/g;
  for (const m of String(xml).matchAll(re)) {
    if (m[1] !== undefined) {
      file = decodeXml(m[1]);
      if (!max.has(file)) max.set(file, 0);
    } else if (file !== null) {
      const n = Number(m[2]);
      if (n > max.get(file)) max.set(file, n);
    }
  }
  return max;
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
 * Identity of what a run measured: commit, working-tree digest, build
 * configuration, coverage tool and version, and settings hash. Two runs with
 * the same id built and measured the same thing.
 */
export function buildId(manifest) {
  const tool = manifest.toolchain?.coverage_tool ?? {};
  const version = [tool.version ?? []].flat().join(',');
  return [
    manifest.repo?.commit ?? '',
    manifest.repo?.dirty ? manifest.repo?.diff_sha256 ?? 'dirty' : 'clean',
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
