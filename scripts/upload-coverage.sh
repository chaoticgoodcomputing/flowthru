#!/usr/bin/env bash
set -euo pipefail

# Upload ONE declared coverage run to Codecov: the Cobertura XMLs listed in the
# run's manifest.json (written by scripts/coverage-runner/run.mjs), one upload per test
# project or example, flagged with its name. Nothing outside the manifest is
# uploaded; no directory is searched for XMLs.
#
# Usage:
#   bash scripts/upload-coverage.sh [RUN_DIR ...]
#     RUN_DIR defaults to dist/coverage/last-run. Several runs may be given (for
#     example a library run and an examples run of the same commit).
#
# A run is refused, and the script exits non-zero, unless its manifest says:
#   status "passed", finished_at set, not filtered, repo.dirty false, and
#   repo.commit equal to the checkout's HEAD.
# Within an accepted run only entries with status "ok" are uploaded, and each
# entry's flag must exist in dist/codecov-flags.json (sync-codecov-flags.mjs).
# An entry whose declared target has no code (target.has_code false) measures
# nothing (the runner accepted its empty report) and is skipped; each skip is
# appended to RUN_DIR/upload.log.
#
# Uses codecov upload-coverage, which:
#   - Automatically creates commit and report server-side
#   - Collects network files (git ls-files) to convey source tree state to Codecov
#   - Properly removes deleted files from carryforward tracking
#
# Prerequisites:
#   - codecov CLI installed and on PATH, jq on PATH
#   - CODECOV_TOKEN environment variable set
#   - dist/codecov-flags.json produced by sync-codecov-flags.mjs

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
FLAGS_JSON="$ROOT/dist/codecov-flags.json"

if [ ! -f "$FLAGS_JSON" ]; then
  echo "Error: $FLAGS_JSON not found. Run sync-codecov-flags.mjs first." >&2
  exit 1
fi

RUN_DIRS=("$@")
if [ ${#RUN_DIRS[@]} -eq 0 ]; then
  RUN_DIRS=("$ROOT/dist/coverage/last-run")
fi

HEAD_SHA="$(git -C "$ROOT" rev-parse HEAD)"

# ── Validate every run before uploading anything ─────────────────────────────

uploads=()   # "flag<TAB>file"
for run_dir in "${RUN_DIRS[@]}"; do
  manifest="$run_dir/manifest.json"
  if [ ! -f "$manifest" ]; then
    echo "Error: no manifest at $manifest" >&2
    exit 1
  fi
  problems="$(jq -r --arg head "$HEAD_SHA" '
    [ (if .schema != "flowthru.coverage-run/v3" then "unknown manifest schema \(.schema)" else empty end),
      (if .status != "passed" then "run status is \(.status)" else empty end),
      (if .finished_at == null then "run never finished" else empty end),
      (if .invocation.filtered then "run was filtered (\(.invocation.filter))" else empty end),
      (if .repo.dirty then "run was built from a dirty tree" else empty end),
      (if .repo.commit != $head then "run is for commit \(.repo.commit), HEAD is \($head)" else empty end)
    ] | .[]' "$manifest")"
  if [ -n "$problems" ]; then
    echo "Error: refusing to upload $run_dir:" >&2
    echo "$problems" | sed 's/^/  - /' >&2
    exit 1
  fi
  while IFS=$'\t' read -r name target; do
    line="$(date -u +%Y-%m-%dT%H:%M:%SZ) skip $name: target $target has no code, so its report measures nothing"
    echo "$line" >> "$run_dir/upload.log"
    echo "Skipping $name (target $target has no code; logged to $run_dir/upload.log)"
  done < <(jq -r '.results[] | select(.status == "ok" and .target != null and .target.has_code == false) | [.name, .target.assembly] | @tsv' "$manifest")
  while IFS=$'\t' read -r name xml; do
    if ! jq -e --arg f "$name" 'any(.[]; .flag == $f)' "$FLAGS_JSON" > /dev/null; then
      echo "Error: no Codecov flag named $name in $FLAGS_JSON (run sync-codecov-flags.mjs)" >&2
      exit 1
    fi
    if [ ! -f "$run_dir/$xml" ]; then
      echo "Error: manifest lists $xml but $run_dir/$xml is missing" >&2
      exit 1
    fi
    uploads+=("$name"$'\t'"$run_dir/$xml")
  done < <(jq -r '.results[] | select(.status == "ok" and (.target == null or .target.has_code != false)) | [.name, .coverage.xml] | @tsv' "$manifest")
done

if [ ${#uploads[@]} -eq 0 ]; then
  echo "Error: the given run(s) contain no uploadable coverage." >&2
  exit 1
fi

# ── Spawn concurrent uploads (one per entry) ─────────────────────────────────

pids=()
failed=0
for u in "${uploads[@]}"; do
  flag="${u%%$'\t'*}"
  coverage_file="${u#*$'\t'}"
  echo "Queuing upload: $coverage_file (flag: $flag)"
  codecov upload-coverage \
    --token "$CODECOV_TOKEN" \
    --flag "$flag" \
    --file "$coverage_file" \
    --disable-search &
  pids+=($!)
done

# ── Wait for all uploads, report failures ────────────────────────────────────

for pid in "${pids[@]}"; do
  if ! wait "$pid"; then
    echo "Upload failed (pid $pid)" >&2
    failed=1
  fi
done

if [ "$failed" -ne 0 ]; then
  echo "One or more uploads failed." >&2
  exit 1
fi

echo "All uploads complete."
