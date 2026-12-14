#!/usr/bin/env node
/**
 * `_test:adr-citations` — code never cites an ADR, and every ADR citation in
 * Markdown is a link that resolves on disk.
 *
 * Links between ADRs and code run one way: an ADR names the files that practise
 * it in its `exemplars` frontmatter, and code never names an ADR. A citation in
 * code goes stale without anyone noticing (ADRs are renumbered when they move,
 * and superseded), and XML doc comments carry it into the published reference
 * docs, where readers can't follow it. See /docs/agents/domain.md.
 *
 * Code is a ban. In C#, MSBuild files and scripts under `src/`, `tests/`,
 * `examples/` and `scripts/`, any of these fails:
 *
 *   - an ADR number: `ADR` followed by four digits, with or without a hyphen or
 *     space, including one wrapped across two comment lines;
 *   - a Markdown link into an ADR directory;
 *   - a path to an ADR file that exists, such as `docs/adr/` plus a numbered
 *     file name (made-up paths in hook fixtures don't count);
 *   - a pointer phrase: "see the ADR", "per the ADR", "the ADR's".
 *
 * This file is not scanned, because its patterns have to spell out what they ban.
 *
 * Code may still talk about ADRs in general: the ADR tooling reads the ADR
 * directories and their frontmatter by design.
 *
 * Markdown keeps three checks, because a citation in prose can rot in two ways
 * and published docs may not cite at all:
 *
 *   1. BARE NUMBER — an ADR number (`ADR-0013` or `ADR 0013`) not carrying a
 *      path. ADRs are numbered PER DIRECTORY, so several directories each start
 *      at `0001` and a bare number identifies nothing. A citation must be a link
 *      carrying the full root-anchored path.
 *
 *   2. BROKEN LINK PATH — a link into an ADR directory whose target is not on
 *      disk. A number can resolve while its link does not.
 *
 *   3. USER DOCS — the pages written for Flowthru's users
 *      (`docs/{tutorials,guides,explanation,reference}/`) never name a specific
 *      ADR, linked or not: ADRs are maintainers' records, not user docs.
 *
 * ADRs are discovered across the root `docs/adr/` and every context-owned
 * `<context>/docs/adr/`. Committed docfx output under `docs/reference/src/` is
 * excluded: it is regenerated from `src/` XML doc comments, so a citation there
 * is reported at the source.
 *
 * Usage:
 *   node scripts/_test/adr-citations.mjs
 */

import { existsSync, readFileSync } from 'node:fs';
import { join, resolve, dirname } from 'node:path';
import { ROOT } from './_lib.mjs';
import { maskCode } from '../lib/markdown-code.mjs';
import { adrs, authoredCode, authoredMarkdown, contexts, reportFailures, reportOk } from './_domain.mjs';

const TARGET = '_test:adr-citations';

/** A bare citation in Markdown — prose, or a link label. Hyphen or space. */
const CITATION_RE = /\bADR[- ](\d{4})\b/g;
/** The user-facing doc sections: tutorials, guides, explanation and reference. */
const PUBLISHED_RE = /^docs\/(?:tutorials|guides|explanation|reference)\//;
/** An ADR file link: names one specific ADR. */
const ADR_FILE_LINK_RE = /\]\([^)\s]*\/adr\/\d{4}-[^)\s]*\)/gi;
/**
 * A Markdown link whose target reaches an ADR directory or a file inside one.
 * The trailing slash is optional so a link to the bare directory, which
 * `scripts/generate-context-map.mjs` emits for its "Owns ADRs" column, is
 * validated too rather than silently skipped.
 */
const ADR_LINK_RE = /\[([^\]]*)\]\(([^)\s]*(?:\/|^)adr(?:\/[^)\s]*)?)\)/gi;

/** An ADR number in code. No leading word boundary, so `LikeADR` plus digits counts. */
const CODE_NUMBER_RE = /ADRs?[-_ ]?\d{4}(?!\d)/g;
/** The end of a comment line whose ADR number wrapped onto the next line. */
const WRAPPED_HEAD_RE = /\bADRs?\s*$/;
/** The start of the next line: comment marker, then the wrapped number. */
const WRAPPED_TAIL_RE = /^\s*(?:\/\/\/?|\*|#|<!--)?\s*\d{4}(?!\d)/;
/** A path to a numbered ADR file. Counted only when the file exists. */
const CODE_PATH_RE = /(?:[\w.-]+\/)*docs\/adr\/\d{4}-[\w.-]+\.md/g;
/** Phrases that point at an ADR without naming it. */
const CODE_PHRASE_RE = /\b(?:see|per) (?:the|this|that|its) ADR\b|\bthe ADR's\b/gi;

const allContexts = contexts();
const known = adrs(allContexts);
const knownFiles = new Set(known.map((a) => a.file));

if (known.length === 0) {
  reportFailures(
    TARGET,
    'no ADRs found — nothing to validate citations against:',
    [`searched: docs/adr/ and ${allContexts.filter((c) => c.ownsAdrs).length} context ADR director(ies)`],
    'An ADR file is named `NNNN-slug.md`.',
  );
}

/** Resolve a Markdown link target to an absolute path, or null if not repo-local. */
function resolveTarget(target, fromFile) {
  const clean = target.split('#')[0].trim();
  if (clean === '' || /^(?:https?:|mailto:)/i.test(clean)) return null;
  // A leading `/` is root-anchored (the repo's convention), not filesystem-absolute.
  if (clean.startsWith('/')) return join(ROOT, clean.slice(1));
  return resolve(ROOT, dirname(fromFile), clean);
}

/**
 * Every ADR citation in one code file, as `file:line  match` strings. A link
 * that also carries a number and a path is reported once, as the link.
 */
function codeCitations(file, text) {
  const found = [];
  const lines = text.split('\n');
  lines.forEach((line, i) => {
    const where = `${file}:${i + 1}`;
    const spans = [];
    const report = (m, shown) => {
      const start = m.index;
      const end = start + m[0].length;
      if (spans.some(([s, e]) => start >= s && end <= e)) return;
      spans.push([start, end]);
      found.push(`${where}  ${shown}`);
    };
    for (const m of line.matchAll(ADR_LINK_RE)) report(m, `[${m[1]}](${m[2]})`);
    for (const m of line.matchAll(CODE_PATH_RE)) {
      const path = m[0];
      if (knownFiles.has(path) || [...knownFiles].some((f) => f.endsWith(`/${path}`))) report(m, path);
    }
    for (const m of line.matchAll(CODE_NUMBER_RE)) report(m, m[0]);
    for (const m of line.matchAll(CODE_PHRASE_RE)) report(m, `"${m[0]}"`);
    if (WRAPPED_HEAD_RE.test(line) && i + 1 < lines.length && WRAPPED_TAIL_RE.test(lines[i + 1])) {
      found.push(`${where}  ADR number wrapped onto the next line`);
    }
  });
  return found;
}

const codeViolations = [];
// This file is skipped: its patterns and fix message have to spell out what they match.
const SELF = 'scripts/_test/adr-citations.mjs';
for (const file of authoredCode().filter((f) => f !== SELF)) {
  codeViolations.push(...codeCitations(file, readFileSync(join(ROOT, file), 'utf8')));
}

const bareNumbers = [];
const brokenLinks = [];
const publishedCitations = [];

// CHANGELOG.md is written by the release from commit subjects, which cite ADRs
// by bare number; it is history, not a page anyone maintains.
for (const file of authoredMarkdown().filter((f) => f !== 'CHANGELOG.md')) {
  // Documentation ABOUT this convention has to quote an example citation, so
  // code spans and fenced blocks are masked — the same rule lint-doc-links.mjs
  // already applies. Masking is length-preserving, so
  // line numbers still line up with the source.
  const lines = maskCode(readFileSync(join(ROOT, file), 'utf8')).split('\n');

  const published = PUBLISHED_RE.test(file);

  lines.forEach((line, i) => {
    const where = `${file}:${i + 1}`;

    if (published) {
      for (const m of line.matchAll(CITATION_RE)) publishedCitations.push(`${where}  ${m[0]}`);
      for (const m of line.matchAll(ADR_FILE_LINK_RE)) publishedCitations.push(`${where}  ${m[0].slice(1)}`);
      return;
    }

    // A citation must carry its path: a link label is checked as a link below,
    // while a naked number is not resolvable at all.
    for (const m of line.matchAll(CITATION_RE)) {
      const before = line.slice(0, m.index);
      const after = line.slice(m.index + m[0].length);
      if (/\[$/.test(before) && /^\]\(/.test(after)) continue; // link label — checked as a link
      bareNumbers.push(`${where}  ADR-${m[1]}  (bare — carry the full path)`);
    }

    for (const m of line.matchAll(ADR_LINK_RE)) {
      const [, label, target] = m;
      const abs = resolveTarget(target, file);
      if (abs === null || existsSync(abs)) continue;
      brokenLinks.push(`${where}  [${label}](${target})`);
    }
  });
}

const total = codeViolations.length + bareNumbers.length + brokenLinks.length + publishedCitations.length;
if (total > 0) {
  const violations = [];
  const section = (title, items) => {
    if (items.length === 0) return;
    if (violations.length > 0) violations.push('');
    violations.push(`${title} (${items.length}):`);
    violations.push(...items.map((v) => `  ${v}`));
  };
  section('ADR CITATION IN CODE — code never cites an ADR', codeViolations);
  section('BARE ADR NUMBER — not resolvable under per-directory numbering', bareNumbers);
  section('BROKEN ADR LINK PATH — target not on disk', brokenLinks);
  section('ADR NAMED IN USER DOCS — ADRs are maintainers\' records, not user docs', publishedCitations);

  const dirs = [...new Set(known.map((a) => a.dir))].sort();
  reportFailures(
    TARGET,
    `${total} bad ADR citation(s) against ${known.length} known ADR(s):`,
    violations,
    `ADR directories on disk: ${dirs.join(', ')}`,
    'Fix, in code: remove the citation. If the comment needs the reasoning, say it in plain\n' +
      "  words. If the file shows the decision, add it to the ADR's `exemplars` frontmatter.\n" +
      '  In Markdown: write the citation as a link carrying the full root-anchored path,\n' +
      '  such as a link to /src/core/docs/adr/ plus the ADR file name. In a published page\n' +
      '  (docs/{tutorials,guides,explanation,reference}/), say the decision in plain words instead.',
  );
}

reportOk(
  TARGET,
  `no ADR citations in code; Markdown citations resolve against ${known.length} ADR(s)`,
);
