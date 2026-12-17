#!/usr/bin/env bash
# Regenerate the synthetic multi-row-group Parquet dataset this example reads.
#
# Row count knob (larger = wider eager-vs-streaming memory gap, longer runtime):
#   ./src/StreamingBulkLoad/scripts/generate-dataset.sh              # default (200,000 rows)
#   ./src/StreamingBulkLoad/scripts/generate-dataset.sh 2000000      # crank it up to 2,000,000
#   STREAMINGBULKLOAD_ROWS=500000 ./src/StreamingBulkLoad/scripts/generate-dataset.sh
#
# The dataset lands at data/01_Raw/transactions.parquet with small
# (10,000-row) row groups so even a modest dataset spans many groups — that is
# what lets the streaming reader keep peak memory to one row group.
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
EXAMPLE_DIR="$(cd "$SCRIPT_DIR/../../.." && pwd)"

ROWS="${1:-${STREAMINGBULKLOAD_ROWS:-}}"

cd "$EXAMPLE_DIR"
if [[ -n "$ROWS" ]]; then
  dotnet run --project src/StreamingBulkLoad -- --generate --rows "$ROWS"
else
  dotnet run --project src/StreamingBulkLoad -- --generate
fi
