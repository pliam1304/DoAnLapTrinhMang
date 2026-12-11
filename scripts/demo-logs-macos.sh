#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
if [[ "${1:-}" == "view" ]]; then
    directory="${2:?Pass log directory printed by the server launcher}"
    group="${3:-heartbeat}"
    case "$group" in startup|discovery|connection|heartbeat|commands|stream|auth) ;; *) echo 'Unknown log group' >&2; exit 2;; esac
    exec tail -n 40 -F "$directory/$group.log"
fi
export PHONGMAY_DEMO_LOG_DIR="$(mktemp -d "${TMPDIR:-/tmp}/phongmay-demo.XXXXXX")"
export PHONGMAY_SECURITY_PROFILE=dev PHONGMAY_BIND_HOST=127.0.0.1
export PHONGMAY_ALLOW_REAL_SHUTDOWN=false PHONGMAY_ALLOW_OS_CAPTURE=false
export PHONGMAY_DEFAULT_SIMULATED_COUNT=3
echo "Log directory: $PHONGMAY_DEMO_LOG_DIR"
echo "One server only. Other terminals: bash scripts/demo-logs-macos.sh view '$PHONGMAY_DEMO_LOG_DIR' heartbeat"
if [[ "${1:-}" == "--open-terminals" ]]; then
    for group in startup discovery connection heartbeat commands stream auth; do
        touch "$PHONGMAY_DEMO_LOG_DIR/$group.log"
        # Pass paths as argv; never interpolate source or secrets into AppleScript.
        osascript - "$PWD/scripts/demo-logs-macos.sh" "$PHONGMAY_DEMO_LOG_DIR" "$group" <<'APPLESCRIPT'
on run argv
    tell application "Terminal"
        do script "bash " & quoted form of (item 1 of argv) & " view " & quoted form of (item 2 of argv) & " " & quoted form of (item 3 of argv)
    end tell
end run
APPLESCRIPT
    done
fi
dotnet run --project src/QuanLyPhongMay.Server/QuanLyPhongMay.Server.csproj --no-launch-profile
