# Sourced by ../post-install.sh.
# ── dotnet ────────────────────────────────────────────────────────────────────
# Required to build and test all Flowthru projects.
# On success, runs 'dotnet restore' to prime the NuGet cache.

REQUIRED_DOTNET_MAJOR=$(grep -o '"version":[[:space:]]*"[^"]*"' "$ROOT_DIR/global.json" \
  | grep -o '[0-9][0-9]*' | head -1)

REQUIRED_DOTNET_SDK=$(grep -o '"version":[[:space:]]*"[^"]*"' "$ROOT_DIR/global.json" \
  | grep -o '[0-9][0-9.]*[0-9]' | head -1)

if command -v dotnet &>/dev/null; then
  # dotnet exits non-zero (155) when no installed SDK satisfies global.json.
  if ! DOTNET_VERSION=$(cd "$ROOT_DIR" && dotnet --version 2>/dev/null); then
    warn "No installed .NET SDK satisfies global.json, which pins $REQUIRED_DOTNET_SDK (rollForward: latestFeature)."
    warn "Installed SDKs: $(dotnet --list-sdks 2>/dev/null | cut -d' ' -f1 | tr '\n' ' ')"
    warn "Download: https://dotnet.microsoft.com/download/dotnet/10.0"
    return 1
  fi
  DOTNET_MAJOR=$(echo "$DOTNET_VERSION" | cut -d. -f1)

  if [ "$DOTNET_MAJOR" -ge "$REQUIRED_DOTNET_MAJOR" ]; then
    ok "dotnet $DOTNET_VERSION  (global.json requires .NET $REQUIRED_DOTNET_MAJOR+)"
    echo ""
    echo "  Running dotnet restore..."
    dotnet restore "$ROOT_DIR"
    ok "dotnet restore complete"
  else
    warn "dotnet $DOTNET_VERSION found, but .NET $REQUIRED_DOTNET_MAJOR+ is required (see global.json)."
    warn "Download: https://dotnet.microsoft.com/download"
  fi
else
  warn "dotnet not found. .NET $REQUIRED_DOTNET_MAJOR+ is required to build and test Flowthru."
  warn "Download: https://dotnet.microsoft.com/download"
fi
