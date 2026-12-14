import { test } from 'node:test';
import assert from 'node:assert/strict';
import { className, collectorMessages, normalizeMsccCobertura, readSettings, settingsProblems } from './mscc.mjs';
import { parseCobertura } from './lib.mjs';

const SETTINGS = String.raw`<RunSettings><DataCollectionRunSettings><DataCollectors>
<DataCollector friendlyName="Code Coverage"><Configuration><Format>cobertura</Format><CodeCoverage>
<!-- <ModulePath>commented-out.dll</ModulePath> -->
<ModulePaths mergeDefaults="false"><Include><ModulePath>.*[\\/]Flowthru[^\\/]*\.dll$</ModulePath></Include>
<Exclude><ModulePath>.*\.Tests\.dll$</ModulePath></Exclude></ModulePaths>
<Attributes><Exclude><Attribute>^System\.ObsoleteAttribute$</Attribute></Exclude></Attributes>
<SkipAutoProperties>true</SkipAutoProperties>
<EnableDynamicManagedInstrumentation>true</EnableDynamicManagedInstrumentation>
<EnableStaticManagedInstrumentation>false</EnableStaticManagedInstrumentation>
<CollectFromChildProcesses>false</CollectFromChildProcesses>
</CodeCoverage></Configuration></DataCollector></DataCollectors></DataCollectionRunSettings></RunSettings>`;

test('settings are read verbatim, comments ignored', () => {
  const s = readSettings(SETTINGS);
  assert.deepEqual(s.module_include, [String.raw`.*[\\/]Flowthru[^\\/]*\.dll$`]);
  assert.deepEqual(s.module_exclude, [String.raw`.*\.Tests\.dll$`]);
  assert.deepEqual(s.attribute_exclude, [String.raw`^System\.ObsoleteAttribute$`]);
  assert.deepEqual(s.source_exclude, []);
  assert.equal(s.merge_defaults.module_paths, 'false');
  assert.equal(s.merge_defaults.attributes, null);
  assert.equal(s.static_managed_instrumentation, false);
  assert.deepEqual(settingsProblems(s), []);
});

test('settings that leave static instrumentation implicit, or turn child collection on, are refused', () => {
  const implicit = readSettings(SETTINGS.replace(/<EnableStaticManagedInstrumentation>false<\/EnableStaticManagedInstrumentation>/, ''));
  assert.equal(implicit.static_managed_instrumentation, null);
  assert.match(settingsProblems(implicit).join('\n'), /Static.*explicitly false/);
  const on = readSettings(SETTINGS.replace('<EnableStaticManagedInstrumentation>false', '<EnableStaticManagedInstrumentation>true'));
  assert.match(settingsProblems(on).join('\n'), /EnableStaticManagedInstrumentation/);
  const child = readSettings(SETTINGS.replace('<CollectFromChildProcesses>false', '<CollectFromChildProcesses>true'));
  assert.match(settingsProblems(child).join('\n'), /CollectFromChildProcesses/);
  const nothing = readSettings(SETTINGS.replace(/<Include>[\s\S]*?<\/Include>/, ''));
  assert.match(settingsProblems(nothing).join('\n'), /nothing would be measured/);
});

test('a profiler that never attached is found in the console log', () => {
  const failed = collectorMessages(
    "Passed!  - Failed: 0\nData collector 'Code Coverage' message: No code coverage data available. Profiler was not initialized. Verify that glibc (>=2.27), libxml2 and all .NET dependencies are installed..\n"
  );
  assert.equal(failed.messages.length, 1);
  assert.match(failed.profilerFailure, /Profiler was not initialized/);
  const healthy = collectorMessages('Passed!  - Failed: 0, Passed: 3\nAttachments:\n  /x/y.cobertura.xml\n');
  assert.deepEqual(healthy, { messages: [], profilerFailure: null });
  const other = collectorMessages("Data collector 'Code Coverage' message: something else.\n");
  assert.equal(other.profilerFailure, null);
  assert.equal(other.messages.length, 1);
});

test('class names take the pipeline spelling', () => {
  assert.equal(className('Ns.Outer.<RunAsync>d__16'), 'Ns.Outer/<RunAsync>d__16');
  assert.equal(className('Ns.Box<T>.<>c'), 'Ns.Box`1/<>c');
  assert.equal(className('Ns.O.<>c__DisplayClass5_0.<<Emit>b__0>d'), 'Ns.O/<>c__DisplayClass5_0/<<Emit>b__0>d');
  assert.equal(className('Ns.Map<TKey, TValue>'), 'Ns.Map`2');
});

const MSCC = `﻿<?xml version="1.0" encoding="utf-8" standalone="yes"?>
<coverage line-rate="0.5" branch-rate="0.5" complexity="3" version="1.9" timestamp="1" lines-covered="2" lines-valid="4" branches-covered="1" branches-valid="2">
  <packages>
    <package line-rate="0.5" branch-rate="0.5" complexity="3" name="Flowthru.Core">
      <classes>
        <class line-rate="1" branch-rate="1" complexity="1" name="Ns.A" filename="/repo/src/core/A.cs">
          <methods><method name="M" signature="()" line-rate="1" branch-rate="1" complexity="1"><lines><line number="3" hits="1" branch="True" condition-coverage="50% (1/2)"><conditions><condition number="0" type="jump" coverage="50%" /></conditions></line></lines></method></methods>
          <lines><line number="3" hits="1" branch="True" condition-coverage="50% (1/2)"><conditions><condition number="0" type="jump" coverage="50%" /></conditions></line></lines>
        </class>
        <class line-rate="0" branch-rate="1" complexity="1" name="Ns.A.&lt;&gt;c" filename="/repo/src/core/A.cs">
          <methods><method name="&lt;M&gt;b__0_0" signature="()" line-rate="0" branch-rate="1" complexity="1"><lines><line number="3" hits="0" branch="False" /></lines></method></methods>
          <lines><line number="3" hits="0" branch="False" /></lines>
        </class>
        <class line-rate="0.5" branch-rate="1" complexity="1" name="Ns.B" filename="/repo/src/ext/B.cs">
          <methods />
          <lines><line number="7" hits="0" branch="False" /><line number="8" hits="1" branch="False" /></lines>
        </class>
      </classes>
    </package>
  </packages>
</coverage>`;

test('a normalised MSCC report has one source, relative files and unique totals', () => {
  const out = normalizeMsccCobertura(MSCC);
  const c = parseCobertura(out);
  assert.deepEqual(c.sources, ['/repo/src/']);
  assert.deepEqual(c.filenames.sort(), ['core/A.cs', 'ext/B.cs']);
  // MSCC's root said 4 lines (line 3 counted under the method and its lambda); unique is 3.
  assert.equal(c.linesValid, 3);
  assert.equal(c.linesCovered, 2);
  assert.equal(c.branchesValid, 2);
  assert.equal(c.branchesCovered, 1);
  assert.equal(c.packages[0].linesValid, 3);
  assert.match(out, /name="Ns.A\/&lt;&gt;c"/);
});

test('an empty MSCC report stays empty (lines-valid 0, no source)', () => {
  const out = normalizeMsccCobertura('<?xml version="1.0"?>\n<coverage line-rate="1" branch-rate="1" complexity="1" version="1.9" timestamp="1">\n  <packages />\n</coverage>');
  const c = parseCobertura(out);
  assert.equal(c.linesValid, 0);
  assert.deepEqual(c.sources, []);
});
