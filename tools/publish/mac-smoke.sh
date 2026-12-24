#!/usr/bin/env bash
# Opens the packaged FbStudio.app as a user would: it has to keep running and to answer as an MCP server.
# Usage: tools/publish/mac-smoke.sh <FbStudio-...-osx-....zip>   (a package this Mac can run)
set -euo pipefail
tmp="$(mktemp -d)"
ditto -x -k "$1" "$tmp"
exe="$tmp/FbStudio.app/Contents/MacOS/FbStudio"
file -b "$exe"
open "$tmp/FbStudio.app"                     # like a double click (through LaunchServices)
sleep 20
# By name, not by path: macOS may show /var/folders/… as /private/var/folders/….
if pgrep -f "FbStudio.app/Contents/MacOS/FbStudio" > /dev/null; then
  echo "FbStudio is still running after 20 s"
  pkill -f "FbStudio.app/Contents/MacOS/FbStudio"
else
  echo "FbStudio did not stay open; running it directly to see why:"
  "$exe" > "$tmp/run.log" 2>&1 & pid=$!
  sleep 10; kill "$pid" 2> /dev/null || true
  cat "$tmp/run.log"
  exit 1
fi
"$(dirname "$0")/../mcp-smoke.sh" "$exe"
