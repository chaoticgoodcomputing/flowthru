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
 * A starter also carries the version in its `Directory.Packages.props` (`<FlowthruVersion>`), so a plain copy of
 * its directory restores without the template engine. The symbol's `replaces`
 * is that same version, so `dotnet new` can still override it.
 *
 * The advanced examples are sealed in the same way but aren't templates: each
 * carries the version only in its `Directory.Packages.props`.
 *
 * Usage:
 *   node scripts/starter-template-version.mjs           # write the version into every example
 *   node scripts/starter-template-version.mjs --check   # exit 1, naming each example that differs
 */

import { existsSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { dirname, join, relative, resolve } from 'node:path';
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

const PACKAGES_VERSION_RE = /<FlowthruVersion>([^<]*)<\/FlowthruVersion>/;

/** The starter's `Directory.Packages.props`, or null if it has none. */
function packagesPropsOf(templatePath) {
  const props = join(dirname(dirname(templatePath)), 'Directory.Packages.props');
  return existsSync(props) ? props : null;
}

/** Every place the starter carries the version, as `{ path, found }`. */
function carriedVersions(templatePath) {
  const symbol = JSON.parse(readFileSync(templatePath, 'utf8')).symbols?.FlowthruVersion;
  if (!symbol) throw new Error(`${templatePath} has no FlowthruVersion symbol`);
  const carried = [{ path: templatePath, found: symbol.defaultValue }];
  const props = packagesPropsOf(templatePath);
  if (props) {
    const m = readFileSync(props, 'utf8').match(PACKAGES_VERSION_RE);
    if (!m) throw new Error(`no <FlowthruVersion> in ${props}`);
    carried.push({ path: templatePath, found: symbol.replaces }, { path: props, found: m[1] });
  }
  return carried;
}

/** Every advanced example's `Directory.Packages.props` under `root`, as `{ path, found }`. */
function advancedVersions(root) {
  const advanced = join(root, 'examples', 'advanced');
  if (!existsSync(advanced)) return [];
  return readdirSync(advanced)
    .map((name) => join(advanced, name, 'Directory.Packages.props'))
    .filter((p) => existsSync(p))
    .sort()
    .map((path) => {
      const m = readFileSync(path, 'utf8').match(PACKAGES_VERSION_RE);
      if (!m) throw new Error(`no <FlowthruVersion> in ${path}`);
      return { path, found: m[1] };
    });
}

/** The example files whose version differs from `version`, one entry per file, with what they carry. */
export function driftedTemplates(root, version) {
  const drifted = new Map();
  for (const { path, found } of [...starterTemplates(root).flatMap(carriedVersions), ...advancedVersions(root)]) {
    if (found !== version && !drifted.has(path)) drifted.set(path, { path, found });
  }
  return [...drifted.values()];
}

/** Writes `version` into every example file that differs; returns the paths written. */
export function stampTemplateVersions(root, version) {
  return driftedTemplates(root, version).map(({ path }) => {
    if (!path.endsWith('.json')) {
      const props = readFileSync(path, 'utf8');
      writeFileSync(path, props.replace(PACKAGES_VERSION_RE, `<FlowthruVersion>${version}</FlowthruVersion>`));
      return path;
    }
    const json = JSON.parse(readFileSync(path, 'utf8'));
    json.symbols.FlowthruVersion.defaultValue = version;
    if (packagesPropsOf(path)) json.symbols.FlowthruVersion.replaces = version;
    writeFileSync(path, JSON.stringify(json, null, 2) + '\n');
    return path;
  });
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const version = buildPropsVersion(ROOT);
  if (process.argv.includes('--check')) {
    const drifted = driftedTemplates(ROOT, version);
    if (drifted.length > 0) {
      console.error(`Examples don't default to Flowthru ${version} (Directory.Build.props):`);
      for (const d of drifted) console.error(`  ${relative(ROOT, d.path)}: ${d.found}`);
      console.error('Fix: node scripts/starter-template-version.mjs, and commit the examples with the version.');
      process.exit(1);
    }
    console.log(`examples default to Flowthru ${version}`);
  } else {
    const written = stampTemplateVersions(ROOT, version);
    console.log(`examples default to Flowthru ${version} (${written.length} updated)`);
  }
}
