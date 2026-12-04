#!/usr/bin/env bash
set -Eeuo pipefail

HERE="$(cd -- "$(dirname -- "${BASH_SOURCE[0]}")" && pwd)"
LOG="$HERE/manual-updater-$(date +%Y%m%d-%H%M%S).log"
exec > >(tee -a "$LOG") 2>&1
trap 'result=$?; echo "Manual updater failed at line $LINENO (exit $result). Send $LOG"; exit "$result"' ERR
echo "Manual updater diagnostic script revision 3"
command -v python3 >/dev/null
CONTEXT="$(mktemp)"
trap 'rm -f -- "$CONTEXT"' EXIT

echo "Open the launcher normally. Save editor changes and leave its update prompt alone."
echo "This script terminates that launcher only after the updater is ready."
read -r -p "Press Enter when the launcher is open... "
python3 "$HERE/detect-wine.py" --detect "$CONTEXT"
INSTALL="$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["install"])' "$CONTEXT")"
run_wine() { python3 "$HERE/detect-wine.py" --run "$CONTEXT" "$@"; }
[[ -f "$HERE/launcher_identity.exe" ]] || { echo "Extract the complete ZIP first."; exit 1; }

# Reuse package identity from the last successful preflight, but NEVER reuse its
# stale parent PID/start timestamp. JSON is read as data, never evaluated as shell.
REQUEST="$(python3 - "$INSTALL" <<'PY'
import pathlib, sys
files=list((pathlib.Path(sys.argv[1])/'cache/gui_injector').glob('launcher-update-*.ready'))
if not files: raise SystemExit('No previous updater ready file found. Keep the files from the failed update.')
print(max(files,key=lambda p:p.stat().st_mtime))
PY
)"
FIELDS="$(python3 - "$REQUEST" <<'PY'
import json, sys
d=json.load(open(sys.argv[1],encoding='utf-8-sig'))
for key in ['packageRoot','installRoot','manifestSha256','branch','version']:
    value=d[key]
    if not isinstance(value,str) or any(c in value for c in '\r\n\0'): raise SystemExit('Invalid ready file')
    print(value)
PY
)"
mapfile -t VALUES <<< "$FIELDS"
PACKAGE="${VALUES[0]}"
INSTALL_WIN="${VALUES[1]}"
MANIFEST_SHA256="${VALUES[2]}"
BRANCH="${VALUES[3]}"
VERSION="${VALUES[4]}"
READY_NAME="manual-update-$(date +%s)-$$.ready"
READY_WIN="$INSTALL_WIN\\cache\\gui_injector\\$READY_NAME"
READY_LOCAL="$INSTALL/cache/gui_injector/$READY_NAME"

echo "Reading launcher Windows identity using the detected Wine runner..."
if IDENTITY="$(WINEDEBUG=+timestamp,+pid,+tid,+seh,+process,+loaddll run_wine "$HERE/launcher_identity.exe" "$INSTALL_WIN\\worldOverhaul.exe" 2>>"$LOG")"; then
    echo "Identity helper exit status: 0"
else
    result=$?
    echo "Identity helper failed (exit $result). The updater has NOT started."
    printf 'Helper stdout: %s\n' "$IDENTITY"
    echo "Send $LOG"
    exit "$result"
fi
IDENTITY="${IDENTITY//$'\r'/}"
mapfile -t IDS <<< "$IDENTITY"
PARENT_PID="${IDS[0]:-}"
PARENT_START_TICKS="${IDS[1]:-}"
if [[ ${#IDS[@]} != 2 || ! "$PARENT_PID" =~ ^[0-9]+$ || ! "$PARENT_START_TICKS" =~ ^[0-9]+$ ]]; then
    printf 'Identity helper returned invalid output: %s\n' "$IDENTITY"
    echo "The updater has NOT started. Send $LOG"
    exit 1
fi

echo "Starting updater for $VERSION from $PACKAGE; launcher PID $PARENT_PID."
WINEDEBUG=+timestamp,+pid,+tid,+seh,+unwind,+process,+loaddll \
run_wine "$INSTALL/worldoverhaul_updater.exe" \
  --package "$PACKAGE" --install-root "$INSTALL_WIN" \
  --parent-pid "$PARENT_PID" --parent-start-ticks "$PARENT_START_TICKS" \
  --manifest-sha256 "$MANIFEST_SHA256" --branch "$BRANCH" --version "$VERSION" \
  --ready-file "$READY_WIN" >>"$LOG" 2>&1 &
UPDATER_PID=$!
while [[ ! -f "$READY_LOCAL" ]]; do
    if ! kill -0 "$UPDATER_PID" 2>/dev/null; then
        result=0; wait "$UPDATER_PID" || result=$?
        echo "Updater exited before ready (exit $result). See $LOG and logs/updater/updater.log."
        exit 1
    fi
    sleep 0.2
done
echo "Updater is ready. Terminating the verified launcher instance."
WINEDEBUG=-all run_wine "$HERE/launcher_identity.exe" "$INSTALL_WIN\\worldOverhaul.exe" \
    --stop "$PARENT_PID" "$PARENT_START_TICKS" >>"$LOG" 2>&1
echo "Leave this terminal open while the updater applies the files."
result=0; wait "$UPDATER_PID" || result=$?
echo "Wine updater process exit status: $result"
echo "Send $LOG and $INSTALL/logs/updater/updater.log"
exit "$result"
