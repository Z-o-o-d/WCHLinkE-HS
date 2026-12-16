#!/usr/bin/env bash
# MSYS2 convenience wrapper for the same independent Windows build as CI.
set -euo pipefail
cd "$(dirname "$0")"
exec pwsh.exe -NoProfile -File ./build-windows.ps1 -Gcc "$(cygpath -m "$(command -v gcc).exe")" "$@"
