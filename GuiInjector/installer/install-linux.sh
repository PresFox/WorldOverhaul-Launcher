#!/usr/bin/env bash
# Release builder embeds the Python helper and exact MSI identity in this file.
set -eu
if ! command -v python3 >/dev/null 2>&1; then
    echo 'WorldOverhaul setup needs Python 3.8 or newer. Install Python 3 using your software manager, then run this script again.' >&2
    exit 1
fi
if ! python3 -c 'import sys; sys.exit(sys.version_info < (3,8))'; then
    echo 'WorldOverhaul setup needs Python 3.8 or newer.' >&2
    exit 1
fi
exec python3 - "$0" "$@" <<'WORLDOVERHAUL_PYTHON'
# @WORLDOVERHAUL_PYTHON@
raise SystemExit('This is the source template. Use install-linux.sh from a release, or generate it with write-linux-helper.ps1.')
WORLDOVERHAUL_PYTHON
