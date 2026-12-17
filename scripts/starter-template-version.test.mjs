// Pins how the starters' default Flowthru version follows Directory.Build.props.
// Run: node --test scripts/starter-template-version.test.mjs

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import {
  buildPropsVersion,
  driftedTemplates,
  stampTemplateVersions,
  starterTemplates,
} from './starter-template-version.mjs';

function repo(versions) {
  const root = mkdtempSync(join(tmpdir(), 'starter-version-'));
  writeFileSync(join(root, 'Directory.Build.props'), '<Project><PropertyGroup><Version>1.2.0</Version></PropertyGroup></Project>\n');
  for (const [name, v] of Object.entries(versions)) {
    const dir = join(root, 'examples', 'starter', name, '.template.config');
    mkdirSync(dir, { recursive: true });
    const json = { identity: name, symbols: { FlowthruVersion: { type: 'parameter', defaultValue: v, replaces: 'FlowthruVersion' } } };
    writeFileSync(join(dir, 'template.json'), JSON.stringify(json, null, 2) + '\n');
  }
  mkdirSync(join(root, 'examples', 'starter', 'NotATemplate'), { recursive: true });
  return root;
}

test('the version comes from Directory.Build.props', () => {
  assert.equal(buildPropsVersion(repo({})), '1.2.0');
});

test('only directories with a template.json are starters', () => {
  const root = repo({ A: '1.2.0', B: '1.1.0' });
  assert.deepEqual(starterTemplates(root).map((p) => p.split('/').at(-3)), ['A', 'B']);
});

test('a starter on another version is drifted, with what it carries', () => {
  const root = repo({ A: '1.2.0', B: '1.1.0' });
  assert.deepEqual(driftedTemplates(root, '1.2.0').map((d) => [d.path.split('/').at(-3), d.found]), [['B', '1.1.0']]);
});

test('stamping writes only the drifted starters and keeps the rest of the file', () => {
  const root = repo({ A: '1.2.0', B: '1.1.0' });
  const a = starterTemplates(root)[0];
  const before = readFileSync(a, 'utf8');
  const written = stampTemplateVersions(root, '1.2.0');
  assert.deepEqual(written.map((p) => p.split('/').at(-3)), ['B']);
  assert.equal(readFileSync(a, 'utf8'), before);
  const b = JSON.parse(readFileSync(written[0], 'utf8'));
  assert.equal(b.symbols.FlowthruVersion.defaultValue, '1.2.0');
  assert.equal(b.symbols.FlowthruVersion.replaces, 'FlowthruVersion');
  assert.deepEqual(driftedTemplates(root, '1.2.0'), []);
});

test('stamping an up-to-date repo writes nothing', () => {
  assert.deepEqual(stampTemplateVersions(repo({ A: '1.2.0' }), '1.2.0'), []);
});

test('a starter with a packages file carries the version there too', () => {
  const root = repo({ A: '1.1.0' });
  const starter = join(root, 'examples', 'starter', 'A');
  const props = join(starter, 'Directory.Packages.props');
  writeFileSync(props, '<Project><FlowthruVersion>1.1.0</FlowthruVersion></Project>\n');
  const template = starterTemplates(root)[0];

  assert.deepEqual(driftedTemplates(root, '1.2.0').map((d) => d.path), [template, props]);
  assert.deepEqual(stampTemplateVersions(root, '1.2.0'), [template, props]);
  assert.equal(readFileSync(props, 'utf8'), '<Project><FlowthruVersion>1.2.0</FlowthruVersion></Project>\n');
  const symbol = JSON.parse(readFileSync(template, 'utf8')).symbols.FlowthruVersion;
  assert.deepEqual([symbol.defaultValue, symbol.replaces], ['1.2.0', '1.2.0']);
  assert.deepEqual(driftedTemplates(root, '1.2.0'), []);
});

test('an advanced example carries the version in its packages file only', () => {
  const root = repo({ A: '1.2.0' });
  const example = join(root, 'examples', 'advanced', 'X');
  mkdirSync(example, { recursive: true });
  const props = join(example, 'Directory.Packages.props');
  writeFileSync(props, '<Project><FlowthruVersion>1.1.0</FlowthruVersion></Project>\n');

  assert.deepEqual(driftedTemplates(root, '1.2.0'), [{ path: props, found: '1.1.0' }]);
  assert.deepEqual(stampTemplateVersions(root, '1.2.0'), [props]);
  assert.equal(readFileSync(props, 'utf8'), '<Project><FlowthruVersion>1.2.0</FlowthruVersion></Project>\n');
});
