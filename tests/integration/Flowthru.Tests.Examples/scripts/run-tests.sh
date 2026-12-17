#!/usr/bin/env bash
# Runs the Flowthru example integration tests: one `dotnet test` per example,
# in parallel, as a pass/fail gate. This script does NOT collect coverage.
# Example coverage comes from the coverage runner, which shards the same way
# but writes into a declared, manifest-described run:
#
#   node scripts/coverage-runner/run.mjs --projects none --examples all
#
# Each example runs against its own copy of the test project's publish output,
# under a shard root private to this invocation, so two invocations (two
# sessions, or nx and a human) never share or delete each other's shards.
#
# Every example must leave a TRX log showing exactly one passing test. A shard
# that leaves nothing (killed, hung past a caller's timeout, test not matched)
# fails the run by name. Earlier versions printed only vstest's discovery lines
# until the shard finished, and a shard killed mid-run left an empty results
# directory that looked like a run with no output.
#
# Inputs:
#   NX_AFFECTED_PROJECTS env var (CI) or `nx show projects --affected --base=HEAD`
#     determines which examples to run. On CI (CI=true) the variable is required:
#     comparing a commit with itself would find nothing, and pass without running
#     an example.
#   FLOWTHRU_TEST_PARALLEL env var caps concurrent shards (default: nproc).
#
# Flags:
#   --run-all   Skip the affected-project filter and run every discovered example.
#
# All other args are forwarded to each `dotnet test` invocation.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROJECT_DIR="$(cd "$SCRIPT_DIR/.." && pwd)"
WORKSPACE_ROOT="$(cd "$PROJECT_DIR/../../.." && pwd)"
EXAMPLES_DIR="$WORKSPACE_ROOT/examples"
PUBLISH_DIR="$WORKSPACE_ROOT/dist/tests/integration/Flowthru.Tests.Examples/publish"
RESULTS_ROOT="$PROJECT_DIR/TestResults"
MAX_PARALLEL="${FLOWTHRU_TEST_PARALLEL:-$(nproc)}"

# ── Parse flags ───────────────────────────────────────────────────────────────

RUN_ALL=false
EXTRA_ARGS=()
for arg in "$@"; do
  if [[ "$arg" == "--run-all" ]]; then
    RUN_ALL=true
  else
    EXTRA_ARGS+=("$arg")
  fi
done

echo "=== Example Test Runner ==="
echo "Project:        $PROJECT_DIR"
echo "Workspace root: $WORKSPACE_ROOT"
echo "Publish source: $PUBLISH_DIR"
echo "Max parallel:   $MAX_PARALLEL"

# Verify publish output exists. The `publish` Nx target is an upstream dependency,
# so this should already be there — fail loudly if not.
if [ ! -f "$PUBLISH_DIR/Flowthru.Tests.Examples.dll" ]; then
  echo "ERROR: Publish output missing at $PUBLISH_DIR" >&2
  echo "Run: nx run Flowthru.Tests.Examples:publish" >&2
  exit 1
fi

# ── 1. Discover example project names from disk ───────────────────────────────

declare -A EXAMPLE_SET
while IFS= read -r csproj; do
  # Skip library sub-projects (no OutputType=Exe) — they're supporting libraries
  # of multi-project examples, not runnable harness entry points.
  grep -q '<OutputType>Exe</OutputType>' "$csproj" || continue
  name="$(basename "$(dirname "$csproj")")"
  EXAMPLE_SET["$name"]=1
done < <(find "$EXAMPLES_DIR" -name "*.csproj" \
           -not -path "*/item-templates/*" \
           -not -path "*/obj/*" \
           -not -path "*/bin/*")

echo "Discovered ${#EXAMPLE_SET[@]} example projects"

# ── 2. Determine which examples to run ────────────────────────────────────────

if [[ "$RUN_ALL" == true ]]; then
  echo "Mode: --run-all (all examples)"
  TARGET_EXAMPLES=("${!EXAMPLE_SET[@]}")
else
  echo "Mode: affected only"

  if [[ -n "${NX_AFFECTED_PROJECTS:-}" ]]; then
    echo "Source: NX_AFFECTED_PROJECTS env var (CI)"
    read -ra AFFECTED <<< "$NX_AFFECTED_PROJECTS"
  elif [[ "${CI:-}" == "true" || "${CI:-}" == "1" ]]; then
    # Empty is an error too: when this suite is affected, the list has at least
    # this project in it.
    echo "ERROR: NX_AFFECTED_PROJECTS is not set, so no example would run." >&2
    echo "Set it to the affected nx projects, separated by spaces, or pass --run-all." >&2
    exit 1
  else
    echo "Source: computing from HEAD (local)"
    NX_BASE="HEAD"
    echo "Base: $NX_BASE"
    AFFECTED_JSON=$(cd "$WORKSPACE_ROOT" && \
      pnpm nx show projects --affected --base="$NX_BASE" --json 2>/dev/null)
    read -ra AFFECTED <<< "$(node -e \
      "process.stdout.write(JSON.parse(require('fs').readFileSync('/dev/stdin','utf8')).join(' '))" \
      <<< "$AFFECTED_JSON")"
  fi

  echo "Affected (${#AFFECTED[@]}): ${AFFECTED[*]:-none}"

  TARGET_EXAMPLES=()
  for proj in "${AFFECTED[@]}"; do
    if [[ -n "${EXAMPLE_SET[$proj]:-}" ]]; then
      TARGET_EXAMPLES+=("$proj")
    fi
  done

  echo "Affected examples (${#TARGET_EXAMPLES[@]}): ${TARGET_EXAMPLES[*]:-none}"

  if [[ ${#TARGET_EXAMPLES[@]} -eq 0 ]]; then
    echo "No example projects affected — skipping example integration tests."
    exit 0
  fi
fi

# ── 3. Run each example in its own shard, in parallel ─────────────────────────
#
# Python-using examples each use their own outputPath/.venv (python.VenvPath =
# outputPath in the example's Program.cs); the Flowthru runtime materializes it
# on first use via `uv sync --frozen`. The shard carries only the test
# project's publish output; the venv lives outside it.

mkdir -p "$RESULTS_ROOT" "$WORKSPACE_ROOT/dist/tests/integration/Flowthru.Tests.Examples"
SHARDS_ROOT="$(mktemp -d "$WORKSPACE_ROOT/dist/tests/integration/Flowthru.Tests.Examples/shards.XXXXXX")"
trap 'rm -rf "$SHARDS_ROOT"' EXIT

run_one_example() {
  local example="$1"
  local shard="$SHARDS_ROOT/$example"
  local results="$RESULTS_ROOT/$example"
  local log="$results/run.log"
  local trx="$results/$example.trx"

  rm -rf "$results"
  mkdir -p "$results"

  cp -r --reflink=auto "$PUBLISH_DIR" "$shard"

  echo "→ $example"

  # Notes on flag choices when invoking against a DLL (not a csproj):
  #   - --no-build / --no-restore are csproj-only; vstest rejects them.
  #   - --filter "FullyQualifiedName~..." silently runs ALL parametric cases.
  #     The Test platform's TestCaseFilter sees only the underlying method
  #     (Example_ExecutesSuccessfully) for parameterized tests, so a substring
  #     match against the example name returns no hits and vstest falls back
  #     to running everything.
  #   - --Tests:<name> matches against the FULL parametric Name, including the
  #     parameter inside parens. The trailing ")" anchors the boundary so e.g.
  #     --Tests:...(Spaceflights) matches only that exact case, not the
  #     SpaceflightsEnhanced / FUnit / GQL / Python siblings. The Windows-
  #     style /Tests: spelling is mis-parsed as a file path on Linux when run
  #     under a non-interactive shell (e.g. the xargs subshell), so use the
  #     --Tests: form for portability.
  local status=0
  dotnet test "$shard/Flowthru.Tests.Examples.dll" \
    "--Tests:Example_ExecutesSuccessfully(${example})" \
    --logger "trx;LogFileName=$example.trx" \
    --results-directory "$results" \
    "${EXTRA_ARGS[@]}" \
    > "$log" 2>&1 || status=$?
  rm -rf "$shard"

  # Fail closed: the TRX must exist and record exactly one result, which passed.
  local reason=""
  if [[ ! -f "$trx" ]]; then
    reason="no TRX log (dotnet test exited $status before writing results)"
  else
    local total passed
    total=$(grep -c '<UnitTestResult ' "$trx" || true)
    passed=$(grep -c '<UnitTestResult [^>]*outcome="Passed"' "$trx" || true)
    if [[ "$total" -ne 1 ]]; then
      reason="expected 1 test result for ${example}, TRX has ${total}"
    elif ! grep -qF "testName=\"Example_ExecutesSuccessfully(${example})\"" "$trx"; then
      reason="the one test that ran is not Example_ExecutesSuccessfully(${example})"
    elif [[ "$passed" -ne 1 ]]; then
      reason="the example test did not pass"
    elif [[ "$status" -ne 0 ]]; then
      reason="dotnet test exited $status"
    fi
  fi

  if [[ -z "$reason" ]]; then
    echo "✓ $example"
  else
    echo "✗ $example — $reason — see $log" >&2
    cat "$log" >&2
    return 1
  fi
}

export -f run_one_example
export SHARDS_ROOT RESULTS_ROOT PUBLISH_DIR
# Cannot export bash arrays via env. Serialize to a single env var; the xargs
# subshell rehydrates via eval. Guard the printf — calling it with zero args
# produces a single empty quoted arg ("''"), which would then leak into every
# dotnet test invocation as a stray empty argument and trip vstest.
if [ ${#EXTRA_ARGS[@]} -gt 0 ]; then
  EXTRA_ARGS_SERIALIZED="$(printf '%q ' "${EXTRA_ARGS[@]}")"
else
  EXTRA_ARGS_SERIALIZED=""
fi
export EXTRA_ARGS_SERIALIZED

if printf '%s\n' "${TARGET_EXAMPLES[@]}" | \
    xargs -P "$MAX_PARALLEL" -I{} bash -c '
      set -euo pipefail
      eval "EXTRA_ARGS=( $EXTRA_ARGS_SERIALIZED )"
      run_one_example "$@"
    ' _ {}; then
  echo "All ${#TARGET_EXAMPLES[@]} example test runs passed."
else
  echo "One or more example test runs failed." >&2
  exit 1
fi
