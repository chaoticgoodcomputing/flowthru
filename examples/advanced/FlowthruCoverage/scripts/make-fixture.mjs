#!/usr/bin/env node
// Cut the committed fixture run out of a real staged run.
//
//   node scripts/make-fixture.mjs --from <staged dir> [--dest <dir>]
//
// The fixture is a staged run of a smaller solution: the libraries and test
// projects below, with every report trimmed to those libraries' assemblies
// and the manifests, inventory and totals recomputed to match. It satisfies
// the coverage input contract the way a real run does, so the examples
// harness can run the flows end to end without a coverage run. Source
// directories are rewritten under /repo so the fixture names no machine.
// The fixture keeps the umbrella package's tests, whose target has no code,
// so it carries the one empty report the runner accepts. Cut from an overlay,
// it also keeps whatever the overlay says about its entries (stale, filtered,
// latest attempt failed) and the test projects in NO_DATA, which have none.
//
// Regenerate it when the staged layout or the contract changes; its numbers
// mean nothing.

import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { fromCsv, reportedMaxLines, toCsv } from './stage-lib.mjs';

const here = dirname(fileURLToPath(import.meta.url));

/** The fixture's libraries. Small ones, so the reports stay small. */
const LIBRARIES = ['Flowthru.Extensions.Csv', 'Flowthru.Extensions.Excel', 'Flowthru.Extensions.Parquet'];

/**
 * The fixture's test projects: each library's own, plus one that targets
 * none of them, so the fixture exercises peer and zero-hit (dropped) packages.
 */
const ENTRIES = [
  'Flowthru.Extensions.Csv.Tests',
  'Flowthru.Extensions.Excel.Tests',
  'Flowthru.Extensions.Parquet.Tests',
  'Flowthru.Core.Architecture.Tests',
  'Flowthru.Tests',
];

/** Libraries kept in the solution because a kept entry targets them, though they have no code. */
const NO_CODE = ['Flowthru'];

/**
 * A library kept in the solution and the inventory with no test project and no
 * reports, so the fixture exercises the unmeasured state (never shown as 0%).
 */
const UNMEASURED = ['Flowthru.Extensions.Http'];

/** Test projects kept with no data (overlay only), so the fixture exercises the no-data state. */
const NO_DATA = ['Flowthru.Core.Tests'];

/** Solution projects kept so the declared skips still name real projects. */
const SKIPPED = ['Flowthru.Tests.Examples', 'Flowthru.Tests.Packaging'];

/**
 * A report's totals the way the coverage runner counts them: per package,
 * unique (file, line) pairs from the class-level lines, a line covered and
 * its branches taken as the best of its rows.
 */
function uniqueLineTotals(xml) {
  let valid = 0, covered = 0, branchesValid = 0, branchesCovered = 0;
  for (const pkg of xml.matchAll(/<package\b[^>]*>([\s\S]*?)<\/package>/g)) {
    const lines = new Map();
    for (const cls of pkg[1].matchAll(/<class\b([^>]*)>([\s\S]*?)<\/class>/g)) {
      const file = cls[1].match(/\bfilename="([^"]*)"/)?.[1] ?? '';
      const body = cls[2];
      const own = body.includes('</methods>') ? body.slice(body.lastIndexOf('</methods>')) : body;
      for (const l of own.matchAll(/<line\b([^>]*?)\/?>/g)) {
        const number = l[1].match(/\bnumber="(\d+)"/)?.[1];
        if (number === undefined) continue;
        const hits = Number(l[1].match(/\bhits="(\d+)"/)?.[1] ?? 0);
        const cc = l[1].match(/condition-coverage="[^"]*\((\d+)\/(\d+)\)"/);
        const v = [hits, cc ? Number(cc[1]) : 0, cc ? Number(cc[2]) : 0];
        const key = `${file}\0${number}`;
        const o = lines.get(key);
        lines.set(key, o ? o.map((x, i) => Math.max(x, v[i])) : v);
      }
    }
    for (const [h, c, t] of lines.values()) {
      valid += 1;
      covered += h > 0 ? 1 : 0;
      branchesCovered += c;
      branchesValid += t;
    }
  }
  return { valid, covered, branchesValid, branchesCovered };
}

function arg(name, fallback) {
  const i = process.argv.findIndex((a) => a === `--${name}` || a.startsWith(`--${name}=`));
  if (i < 0) return fallback;
  const a = process.argv[i];
  return a.includes('=') ? a.slice(a.indexOf('=') + 1) : process.argv[i + 1];
}

const from = arg('from');
if (!from) {
  console.error('usage: make-fixture.mjs --from <staged dir> [--dest <dir>]');
  process.exit(2);
}
const src = resolve(from);
const dest = resolve(arg('dest', join(here, '..', 'Data', '_01_Raw', 'Fixtures', 'staged-run')));
const read = (f) => readFileSync(join(src, f), 'utf8');
const columns = (text) => text.slice(0, text.indexOf('\n')).split(',');

const keep = new Set(LIBRARIES);
const entriesText = read('entries.csv');
const packagesText = read('packages.csv');
const projectsText = read('projects.csv');
const inventoryText = read('src_inventory.csv');
const entryFilesText = read('entry_files.csv');
const allEntryFiles = fromCsv(entryFilesText);
const keptEntryFiles = [];

const stagedRecord = JSON.parse(read('staged.json'));
const entries = fromCsv(entriesText).filter((e) => ENTRIES.includes(e.Name));
const missing = ENTRIES.filter((n) => !entries.some((e) => e.Name === n));
if (missing.length) {
  console.error(`make-fixture: the staged run has no entry for ${missing.join(', ')}`);
  process.exit(1);
}

rmSync(dest, { recursive: true, force: true });
mkdirSync(join(dest, 'coverage'), { recursive: true });

const packages = fromCsv(packagesText).filter((p) => ENTRIES.includes(p.Entry) && keep.has(p.Package));
const reported = new Map();

for (const e of entries) {
  if (e.EmptyReportAccepted === 'true' || e.XmlFile === '') continue;
  let xml = read(join('coverage', e.XmlFile));
  // Keep only the fixture's libraries' packages.
  xml = xml.replace(/\s*<package\b[^>]*\bname="([^"]*)"[\s\S]*?<\/package>/g, (block, name) =>
    keep.has(name) ? block : ''
  );
  xml = xml.replace(/<source>[\s\S]*?<\/source>/, `<source>/repo/${e.SourceDir}</source>`);

  const mine = packages.filter((p) => p.Entry === e.Name);
  const { valid, covered, branchesValid, branchesCovered } = uniqueLineTotals(xml);
  xml = xml.replace(/<coverage\b[^>]*>/, (root) =>
    root
      .replace(/lines-valid="\d+"/, `lines-valid="${valid}"`)
      .replace(/lines-covered="\d+"/, `lines-covered="${covered}"`)
      .replace(/branches-valid="\d+"/, `branches-valid="${branchesValid}"`)
      .replace(/branches-covered="\d+"/, `branches-covered="${branchesCovered}"`)
  );
  writeFileSync(join(dest, 'coverage', e.XmlFile), xml);
  // The entry's files in the trimmed report; a file dropped as changed since
  // its run gives no line to the inventory.
  const rows = new Map(allEntryFiles.filter((f) => f.Entry === e.Name).map((f) => [f.RepoPath, f]));
  for (const [file, line] of reportedMaxLines(xml)) {
    const repoPath = e.SourceDir + file;
    const row = rows.get(repoPath);
    if (row) keptEntryFiles.push(row);
    if (row?.Dropped === 'true') continue;
    reported.set(repoPath, Math.max(reported.get(repoPath) ?? 0, line));
  }

  const target = mine.find((p) => p.Package === e.TargetAssembly);
  Object.assign(e, {
    XmlSha256: createHash('sha256').update(xml).digest('hex'),
    LinesValid: valid,
    LinesCovered: covered,
    BranchesValid: branchesValid,
    BranchesCovered: branchesCovered,
    TargetLinesValid: target?.LinesValid ?? e.TargetLinesValid,
    TargetLinesCovered: target?.LinesCovered ?? e.TargetLinesCovered,
  });
  const dropped = keptEntryFiles.filter((f) => f.Entry === e.Name && f.Dropped === 'true').map((f) => f.RepoPath);
  Object.assign(e, { DroppedFiles: dropped.length, DroppedPaths: dropped.join(';') });
}

const projects = fromCsv(projectsText)
  .filter(
    (p) =>
      keep.has(p.AssemblyName) ||
      UNMEASURED.includes(p.AssemblyName) ||
      NO_CODE.includes(p.AssemblyName) ||
      ENTRIES.includes(p.AssemblyName) ||
      SKIPPED.includes(p.AssemblyName) ||
      (NO_DATA.includes(p.AssemblyName) && p.NoDataReason)
  )
  .map((p) => ({
    ...p,
    CoverageExpected: p.CoverageExpected === 'true' && p.ProjectType !== 'Example',
    Measured: ENTRIES.includes(p.AssemblyName),
  }));
const inventory = fromCsv(inventoryText)
  .filter((i) => i.InSource === 'true' && (keep.has(i.AssemblyName) || UNMEASURED.includes(i.AssemblyName)))
  .map((i) => ({ ...i, ReportedMaxLine: reported.get(i.RepoPath) ?? 0 }));

writeFileSync(join(dest, 'entries.csv'), toCsv(entries, columns(entriesText)));
writeFileSync(join(dest, 'packages.csv'), toCsv(packages, columns(packagesText)));
writeFileSync(join(dest, 'projects.csv'), toCsv(projects, columns(projectsText)));
writeFileSync(join(dest, 'src_inventory.csv'), toCsv(inventory, columns(inventoryText)));
writeFileSync(join(dest, 'entry_files.csv'), toCsv(keptEntryFiles, columns(entryFilesText)));

const trim = (run, supplies) => ({
  ...run,
  ExpectedLibraryProjects: ENTRIES,
  UnselectedLibraryProjects: [],
  SelectedExamples: [],
  EmptyReportsAccepted: entries.filter((e) => e.EmptyReportAccepted === 'true' && e.RunId === run.RunId).map((e) => e.Name),
  Supplies: supplies,
});
const supplies = (id) => entries.filter((e) => e.RunId === id).length;
const runs = JSON.parse(read('runs.json'))
  .filter((r) => supplies(r.RunId) > 0)
  .map((r) => trim(r, supplies(r.RunId)));
writeFileSync(join(dest, 'runs.json'), JSON.stringify(runs, null, 2) + '\n');
writeFileSync(
  join(dest, 'staged.json'),
  JSON.stringify(
    {
      ...stagedRecord,
      ExamplesMeasured: false,
      EmptyReportsAccepted: entries.filter((e) => e.EmptyReportAccepted === 'true').map((e) => e.Name),
      ReferenceRun: trim(stagedRecord.ReferenceRun, supplies(stagedRecord.ReferenceRun.RunId)),
      IgnoredRuns: [],
    },
    null,
    2
  ) + '\n'
);

console.log(
  `fixture: ${entries.length} entries, ${packages.length} packages, ${projects.length} projects, ` +
    `${inventory.length} files -> ${dest}`
);
