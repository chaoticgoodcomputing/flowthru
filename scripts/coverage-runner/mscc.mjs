/**
 * Microsoft Code Coverage (MSCC) specifics for the coverage runner: what the
 * repo's settings file says, whether the collector's profiler ran, and the
 * rewrite of the collector's Cobertura into the one shape the pipeline reads.
 *
 * The rewrite:
 *  - one <source> (the common directory of the report's files) and class
 *    filenames relative to it; MSCC writes absolute filenames and no <sources>;
 *  - nested compiler-generated types separated by "/" (MSCC writes
 *    `Outer.<M>d__3`) and generic type parameters as an arity suffix
 *    (`Box<T>` -> "Box`1"), so the compiler-generated fold downstream sees one
 *    spelling per type;
 *  - root and package totals counted over unique (file, line) pairs. MSCC's
 *    root totals add up every class's lines, so a line shared by a method and
 *    a lambda on it counts twice.
 *
 * MSCC hit counts are 0/1 (covered or not), never execution counts.
 */

const ATTR = /([A-Za-z_][\w.-]*)="([^"]*)"/g;

const xmlEscape = (s) =>
  s.replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
const xmlUnescape = (s) =>
  s.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&apos;/g, "'").replace(/&amp;/g, '&');

/** MSCC class name -> the pipeline's spelling of the same type (nested types after "/", generics as an arity). */
export function className(name) {
  return name
    .replace(/\.(?=<)/g, '/')
    .replace(/([A-Za-z0-9_])<([A-Za-z_]\w*(?:,\s*[A-Za-z_]\w*)*)>/g, (_, c, args) => `${c}\`${args.split(',').length}`);
}

function commonDir(paths) {
  if (!paths.length) return null;
  let parts = paths[0].split('/').slice(0, -1);
  for (const p of paths.slice(1)) {
    const q = p.split('/');
    let i = 0;
    while (i < parts.length && i < q.length - 1 && parts[i] === q[i]) i++;
    parts = parts.slice(0, i);
  }
  return parts.join('/') + '/';
}

/**
 * Rewrite one MSCC Cobertura report into the pipeline's shape (see the module
 * comment). Returns the new XML text. A report with no classes (the tests
 * loaded no measured assembly, or the profiler never ran) keeps no <source>
 * and totals of 0, which the verdict reads as lines-valid-zero.
 */
export function normalizeMsccCobertura(text) {
  text = text.replace(/^﻿/, '');
  const filenames = [...text.matchAll(/<class\b[^>]*\bfilename="([^"]*)"/g)].map((m) => xmlUnescape(m[1]));
  const absolute = [...new Set(filenames.filter((f) => f.startsWith('/')))];
  const source = commonDir(absolute);

  let out = text.replace(/<class\b([^>]*)>/g, (tag, body) => {
    const a = Object.fromEntries([...body.matchAll(ATTR)].map((m) => [m[1], xmlUnescape(m[2])]));
    let fn = a.filename ?? '';
    if (source && fn.startsWith(source)) fn = fn.slice(source.length);
    return tag
      .replace(/\bname="[^"]*"/, `name="${xmlEscape(className(a.name ?? ''))}"`)
      .replace(/\bfilename="[^"]*"/, `filename="${xmlEscape(fn)}"`);
  });

  // Totals over unique (file, line) per package, from class-level <lines>.
  let rootLv = 0, rootLc = 0, rootBv = 0, rootBc = 0;
  out = out.replace(/<package\b([^>]*)>([\s\S]*?)<\/package>/g, (whole, head, body) => {
    const lines = new Map(); // file\0line -> [hits, bc, bv]
    for (const cm of body.matchAll(/<class\b([^>]*)>([\s\S]*?)<\/class>/g)) {
      const fn = cm[1].match(/\bfilename="([^"]*)"/)?.[1] ?? '';
      const cbody = cm[2];
      const own = cbody.includes('</methods>') ? cbody.slice(cbody.lastIndexOf('</methods>')) : cbody.replace(/<methods\s*\/>/, '');
      for (const lm of own.matchAll(/<line\b([^>]*?)\/?>/g)) {
        const la = Object.fromEntries([...lm[1].matchAll(ATTR)].map((m) => [m[1], m[2]]));
        if (la.number === undefined) continue;
        const cc = (la['condition-coverage'] ?? '').match(/\((\d+)\/(\d+)\)/);
        const v = [Number(la.hits ?? 0), cc ? Number(cc[1]) : 0, cc ? Number(cc[2]) : 0];
        const k = `${fn}\u0000${la.number}`;
        const o = lines.get(k);
        lines.set(k, o ? [Math.max(o[0], v[0]), Math.max(o[1], v[1]), Math.max(o[2], v[2])] : v);
      }
    }
    let lv = 0, lc = 0, bv = 0, bc = 0;
    for (const [h, c, t] of lines.values()) {
      lv += 1;
      lc += h > 0 ? 1 : 0;
      bc += c;
      bv += t;
    }
    rootLv += lv; rootLc += lc; rootBv += bv; rootBc += bc;
    const newHead = head
      .replace(/\bline-rate="[^"]*"/, `line-rate="${lv ? lc / lv : 0}"`)
      .replace(/\bbranch-rate="[^"]*"/, `branch-rate="${bv ? bc / bv : 0}"`);
    return `<package${newHead}>${body}</package>`;
  });

  out = out.replace(/<coverage\b([^>]*)>/, (tag, head) => {
    const kept = head
      .replace(/\s(?:line-rate|branch-rate|lines-valid|lines-covered|branches-valid|branches-covered)="[^"]*"/g, '');
    return (
      `<coverage line-rate="${rootLv ? rootLc / rootLv : 0}" branch-rate="${rootBv ? rootBc / rootBv : 0}"${kept}` +
      ` lines-covered="${rootLc}" lines-valid="${rootLv}" branches-covered="${rootBc}" branches-valid="${rootBv}">` +
      (source ? `\n  <sources>\n    <source>${xmlEscape(source)}</source>\n  </sources>` : '\n  <sources />')
    );
  });
  return out;
}

/**
 * The settings a coverage.runsettings text declares, as the manifest records
 * them. Every list is the regexes verbatim; a missing element reads as null,
 * never as a default, so the runner can refuse a file that leaves a pinned
 * setting implicit.
 */
export function readSettings(text) {
  const body = text.replace(/<!--[\s\S]*?-->/g, '');
  const block = (tag) => body.match(new RegExp(`<${tag}\\b[^>]*>([\\s\\S]*?)</${tag}>`))?.[1] ?? null;
  const list = (outer, side, inner) => {
    const o = block(outer);
    if (o === null) return [];
    const s = o.match(new RegExp(`<${side}>([\\s\\S]*?)</${side}>`))?.[1] ?? '';
    return [...s.matchAll(new RegExp(`<${inner}>([^<]*)</${inner}>`, 'g'))].map((m) => xmlUnescape(m[1].trim()));
  };
  const merge = (outer) => body.match(new RegExp(`<${outer}\\b[^>]*\\bmergeDefaults="([^"]*)"`))?.[1] ?? null;
  const flag = (tag) => {
    const v = body.match(new RegExp(`<${tag}>\\s*([^<\\s]*)\\s*</${tag}>`))?.[1];
    return v === undefined ? null : v.toLowerCase() === 'true';
  };
  return {
    format: body.match(/<Format>\s*([^<\s]*)\s*<\/Format>/)?.[1] ?? null,
    module_include: list('ModulePaths', 'Include', 'ModulePath'),
    module_exclude: list('ModulePaths', 'Exclude', 'ModulePath'),
    attribute_exclude: list('Attributes', 'Exclude', 'Attribute'),
    source_exclude: list('Sources', 'Exclude', 'Source'),
    merge_defaults: {
      module_paths: merge('ModulePaths'),
      attributes: merge('Attributes'),
      sources: merge('Sources'),
    },
    skip_auto_properties: flag('SkipAutoProperties'),
    dynamic_managed_instrumentation: flag('EnableDynamicManagedInstrumentation'),
    static_managed_instrumentation: flag('EnableStaticManagedInstrumentation'),
    collect_from_child_processes: flag('CollectFromChildProcesses'),
    include_test_assembly: flag('IncludeTestAssembly'),
  };
}

/**
 * Why a settings file cannot be used for a measurement, or [] if it can.
 * Static instrumentation rewrites the DLLs under test on disk (the runner
 * tests straight from the shared dist/ output), and the profiler-failure check
 * relies on child-process collection being off (with it on, the collector
 * prints its "Profiler was not initialized" message for healthy runs too).
 */
export function settingsProblems(s) {
  const p = [];
  if (s.format !== 'cobertura') p.push(`<Format> must be cobertura (is ${s.format ?? 'missing'})`);
  if (s.module_include.length === 0) p.push('<ModulePaths><Include> is empty: nothing would be measured');
  if (s.dynamic_managed_instrumentation !== true) p.push('<EnableDynamicManagedInstrumentation> must be true');
  if (s.static_managed_instrumentation !== false) p.push('<EnableStaticManagedInstrumentation> must be explicitly false (static rewrites the DLLs under test)');
  if (s.collect_from_child_processes !== false) p.push('<CollectFromChildProcesses> must be explicitly false (the profiler-failure check depends on it)');
  return p;
}

const COLLECTOR_MESSAGE = /Data collector 'Code Coverage' message: (.*)$/gm;
const PROFILER_FAILURE = /Profiler was not initialized|No code coverage data available/i;

/**
 * What the "Code Coverage" collector told vstest, from a dotnet test console
 * log: every message line, and the one that says the profiler never attached
 * (null if none). A failed profiler still yields a well-formed, empty report,
 * so this message is the only direct evidence of the failure.
 */
export function collectorMessages(consoleText) {
  const messages = [...consoleText.matchAll(COLLECTOR_MESSAGE)].map((m) => m[1].trim());
  return { messages, profilerFailure: messages.find((m) => PROFILER_FAILURE.test(m)) ?? null };
}
