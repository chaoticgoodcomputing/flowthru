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
//
// Regenerate it when the staged layout or the contract changes; its numbers
// mean nothing.

import { createHash } from 'node:crypto';
import { mkdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { fromCsv, toCsv } from './stage-lib.mjs';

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
];

/**
 * A library kept in the solution and the inventory with no test project and no
 * reports, so the fixture exercises the unmeasured state (never shown as 0%).
 */
const UNMEASURED = ['Flowthru.Extensions.Http'];

/** Solution projects kept so the declared skips still name real projects. */
const SKIPPED = ['Flowthru.Tests.Examples', 'Flowthru.Tests.Packaging'];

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

for (const e of entries) {
  let xml = read(join('coverage', e.XmlFile));
  // Keep only the fixture's libraries' packages.
  xml = xml.replace(/\s*<package\b[^>]*\bname="([^"]*)"[\s\S]*?<\/package>/g, (block, name) =>
    keep.has(name) ? block : ''
  );
  xml = xml.replace(/<source>[\s\S]*?<\/source>/, `<source>/repo/${e.SourceDir}</source>`);

  const mine = packages.filter((p) => p.Entry === e.Name);
  const valid = mine.reduce((n, p) => n + Number(p.LinesValid), 0);
  const covered = mine.reduce((n, p) => n + Number(p.LinesCovered), 0);
  let branchesValid = 0;
  let branchesCovered = 0;
  for (const block of xml.matchAll(/<\/methods>([\s\S]*?)<\/class>/g))
    for (const m of block[1].matchAll(/condition-coverage="[^"]*\((\d+)\/(\d+)\)"/g)) {
      branchesCovered += Number(m[1]);
      branchesValid += Number(m[2]);
    }
  xml = xml.replace(/<coverage\b[^>]*>/, (root) =>
    root
      .replace(/lines-valid="\d+"/, `lines-valid="${valid}"`)
      .replace(/lines-covered="\d+"/, `lines-covered="${covered}"`)
      .replace(/branches-valid="\d+"/, `branches-valid="${branchesValid}"`)
      .replace(/branches-covered="\d+"/, `branches-covered="${branchesCovered}"`)
  );
  writeFileSync(join(dest, 'coverage', e.XmlFile), xml);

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
}

const projects = fromCsv(projectsText).filter(
  (p) =>
    keep.has(p.AssemblyName) ||
    UNMEASURED.includes(p.AssemblyName) ||
    ENTRIES.includes(p.AssemblyName) ||
    SKIPPED.includes(p.AssemblyName)
);
const inventory = fromCsv(inventoryText).filter(
  (i) => keep.has(i.AssemblyName) || UNMEASURED.includes(i.AssemblyName)
);

writeFileSync(join(dest, 'entries.csv'), toCsv(entries, columns(entriesText)));
writeFileSync(join(dest, 'packages.csv'), toCsv(packages, columns(packagesText)));
writeFileSync(join(dest, 'projects.csv'), toCsv(projects, columns(projectsText)));
writeFileSync(join(dest, 'src_inventory.csv'), toCsv(inventory, columns(inventoryText)));

const lib = stagedRecord.LibraryRun;
writeFileSync(
  join(dest, 'staged.json'),
  JSON.stringify(
    {
      ...stagedRecord,
      ExamplesSource: 'none',
      ExamplesRun: null,
      LibraryRun: {
        ...lib,
        ExpectedLibraryProjects: ENTRIES,
        UnselectedLibraryProjects: [],
        SelectedExamples: [],
      },
    },
    null,
    2
  ) + '\n'
);

console.log(
  `fixture: ${entries.length} entries, ${packages.length} packages, ${projects.length} projects, ` +
    `${inventory.length} files -> ${dest}`
);
