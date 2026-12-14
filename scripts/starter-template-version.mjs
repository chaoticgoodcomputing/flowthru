#!/usr/bin/env node
/**
 * The Flowthru version each starter template (`examples/starter/<X>/.template.config/template.json`)
 * restores by default: its `FlowthruVersion` symbol's `defaultValue`, which must
 * equal `<Version>` in Directory.Build.props.
 *
 * The committed templates carry the version themselves. A release writes the
 * new version into Directory.Build.props and every starter template in the
 * same commit (scripts/release.mjs), so packing never has to change a tracked
 * file: a checkout stays clean through build, test and pack, which a coverage
 * run needs before Codecov will take it.
 *
 * Usage:
 *   node scripts/starter-template-version.mjs           # write the version into every starter
 *   node scripts/starter-template-version.mjs --check   # exit 1, naming each starter that differs
 */

import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const ROOT = resolve(fileURLToPath(import.meta.url), '..', '..');

/** `<Version>` from Directory.Build.props under `root`. */
export function buildPropsVersion(root) {
  const props = readFileSync(join(root, 'Directory.Build.props'), 'utf8');
  const m = props.match(/<Version>([^<]+)<\/Version>/);
  if (!m) throw new Error('no <Version> in Directory.Build.props');
  return m[1].trim();
}

/** Every starter's template.json under `root`, sorted. */
export function starterTemplates(root) {
  const starters = join(root, 'examples', 'starter');
  return readdirSync(starters, { withFileTypes: true })
    .filter((e) => e.isDirectory())
    .map((e) => join(starters, e.name, '.template.config', 'template.json'))
    .filter((p) => existsSync(p))
    .sort();
}

function templateVersion(json, path) {
  const symbol = json.symbols?.FlowthruVersion;
  if (!symbol) throw new Error(`${path} has no FlowthruVersion symbol`);
  return symbol.defaultValue;
}

/** The starters whose version differs from `version`, with what they carry. */
export function driftedTemplates(root, version) {
  return starterTemplates(root).flatMap((path) => {
    const found = templateVersion(JSON.parse(readFileSync(path, 'utf8')), path);
    return found === version ? [] : [{ path, found }];
  });
}

/** Writes `version` into every starter that differs; returns the paths written. */
export function stampTemplateVersions(root, version) {
  return driftedTemplates(root, version).map(({ path }) => {
    const json = JSON.parse(readFileSync(path, 'utf8'));
    json.symbols.FlowthruVersion.defaultValue = version;
    writeFileSync(path, JSON.stringify(json, null, 2) + '\n');
    return path;
  });
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const version = buildPropsVersion(ROOT);
  if (process.argv.includes('--check')) {
    const drifted = driftedTemplates(ROOT, version);
    if (drifted.length > 0) {
      console.error(`Starter templates don't default to Flowthru ${version} (Directory.Build.props):`);
      for (const d of drifted) console.error(`  ${relative(ROOT, d.path)}: ${d.found}`);
      console.error('Fix: node scripts/starter-template-version.mjs, and commit the templates with the version.');
      process.exit(1);
    }
    console.log(`starter templates default to Flowthru ${version}`);
  } else {
    const written = stampTemplateVersions(ROOT, version);
    console.log(`starter templates default to Flowthru ${version} (${written.length} updated)`);
  }
}
