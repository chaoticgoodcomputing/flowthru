import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { existsSync } from 'node:fs';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';

const HOOK = fileURLToPath(new URL('./load-agent-skills.js', import.meta.url));
const SKILL = fileURLToPath(new URL('../../../../.claude/skills/flowthru-contributing/SKILL.md', import.meta.url));

describe('load-agent-skills hook', () => {
  it('stays silent when the flowthru-contributing skill is not installed', { skip: existsSync(SKILL) }, () => {
    const r = spawnSync(process.execPath, [HOOK], { encoding: 'utf-8' });
    assert.equal(r.status, 0);
    assert.equal(r.stdout, '');
    assert.equal(r.stderr, '');
  });

  it('feeds the skill into session context when it is installed', { skip: !existsSync(SKILL) }, () => {
    const r = spawnSync(process.execPath, [HOOK], { encoding: 'utf-8' });
    assert.equal(r.status, 0);
    assert.equal(JSON.parse(r.stdout).hookSpecificOutput.hookEventName, 'SessionStart');
  });
});
