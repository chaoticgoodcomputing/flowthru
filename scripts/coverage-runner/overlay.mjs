/**
 * Which coverage runs a report is built from, and which runs are kept.
 *
 * Runs stack: a full run measures every entry, and later partial runs (the
 * on-stop hook's) re-measure some. For each entry (a library test project or
 * an example) the overlay takes the newest result that passed. "Newest" is by
 * the run's started_at, the moment its tree was snapshotted, not by when it
 * finished. Only finished runs of this manifest schema count; a run still
 * running, or killed mid-way, is ignored.
 *
 * The runner prunes with runsToKeep() and FlowthruCoverage stages with
 * newestOkResults(), so the two can never disagree about which run supplies
 * an entry.
 */

export const MANIFEST_SCHEMA = 'flowthru.coverage-run/v3';

/** Key of an entry across runs: `project:<name>` or `example:<name>`. */
export const entryKey = (result) => `${result.kind}:${result.name}`;

const finished = (m) => m.schema === MANIFEST_SCHEMA && m.status !== 'running' && !!m.finished_at;
const startedMs = (m) => Date.parse(m.started_at);

/**
 * runs: [{ manifest, dir }]. Returns a Map from entryKey to { run, result }:
 * for each entry, the newest finished run in which it passed. Ties on
 * started_at break by run_id, so the choice never depends on input order.
 */
export function newestOkResults(runs) {
  const ordered = runs
    .filter((r) => finished(r.manifest))
    .sort((a, b) => startedMs(b.manifest) - startedMs(a.manifest) || (a.manifest.run_id < b.manifest.run_id ? 1 : -1));
  const picked = new Map();
  for (const run of ordered) {
    for (const result of run.manifest.results ?? []) {
      const key = entryKey(result);
      if (result.status === 'ok' && !picked.has(key)) picked.set(key, { run, result });
    }
  }
  return picked;
}

/**
 * For each entry, the newest finished run that measured it at all, passing or
 * not, when that is newer than its newest passing result: the report flags
 * an entry whose latest attempt failed.
 */
export function newerFailures(runs, picked = newestOkResults(runs)) {
  const out = new Map();
  for (const run of runs.filter((r) => finished(r.manifest))) {
    for (const result of run.manifest.results ?? []) {
      if (result.status === 'ok') continue;
      const key = entryKey(result);
      const ok = picked.get(key);
      if (ok && startedMs(ok.run.manifest) >= startedMs(run.manifest)) continue;
      const seen = out.get(key);
      if (!seen || startedMs(seen.run.manifest) < startedMs(run.manifest)) out.set(key, { run, result });
    }
  }
  return out;
}

/**
 * run_ids to keep: every run started within `keepDays` of `now`, every run
 * that is not finished (it may still be writing), and every run supplying an
 * entry's newest passing result. Everything else may be deleted.
 */
export function runsToKeep(runs, { now = Date.now(), keepDays = 7 } = {}) {
  const keep = new Set();
  const horizon = now - keepDays * 24 * 3600 * 1000;
  for (const { manifest: m } of runs) {
    if (m.schema === MANIFEST_SCHEMA && (!finished(m) || startedMs(m) >= horizon)) keep.add(m.run_id);
  }
  for (const { run } of newestOkResults(runs).values()) keep.add(run.manifest.run_id);
  return keep;
}
