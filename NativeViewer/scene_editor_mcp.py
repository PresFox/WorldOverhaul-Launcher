"""Refresh an open Scene Editor via stdio MCP or --reload [--pid PID]."""
from __future__ import annotations

import argparse
from contextlib import suppress
import json
import os
from pathlib import Path
import tempfile
import time
from typing import Any
import uuid


# Each editor gets its own private, random directory. An empty marker requests
# one reload. No paths, commands or serialized Python objects reach the editor.
_TEMP = (Path(os.environ["LOCALAPPDATA"]) / "Temp"
         if os.name == "nt" and "LOCALAPPDATA" in os.environ else Path(tempfile.gettempdir()))
_PREFIX = "WO-SceneEditor-"
_STALE = 15


class EditorBridge:
    """Dispatch on Tk's thread. The handler replies through done(result)."""

    def __init__(self, root, reload_callback):
        self.root, self.reload = root, reload_callback
        self.session = tempfile.TemporaryDirectory(prefix=f"{_PREFIX}{os.getpid()}-", dir=_TEMP,
                                                   ignore_cleanup_errors=True)
        self.folder = Path(self.session.name)
        self.next_pulse = 0
        self._poll()

    def close(self):
        self.root.after_cancel(self.timer)
        self.session.cleanup()

    def _poll(self):
        self.timer = self.root.after(200, self._poll)
        with suppress(OSError):
            if time.monotonic() >= self.next_pulse:
                (self.folder / "alive").touch()
                self.next_pulse = time.monotonic() + 3
            request = next(self.folder.glob("*.reload"), None)
            if request is None:
                return
            created = request.stat().st_mtime
            request.unlink()
            if time.time() - created > _STALE:
                return

            def done(result):
                with suppress(OSError):
                    temp = request.with_suffix(".tmp")
                    with temp.open("x", encoding="utf-8") as stream:
                        json.dump(result, stream)
                    temp.replace(request.with_suffix(".json"))

            try:
                self.reload(done)
            except Exception as error:
                done({"ok": False, "error": str(error)})


def _editors():
    active = {}
    for folder in _TEMP.glob(_PREFIX + "*"):
        with suppress(OSError, ValueError):
            if folder.is_symlink() or (os.name != "nt" and folder.stat().st_uid != os.getuid()):
                continue
            stamp = (folder / "alive").stat().st_mtime
            pid = int(folder.name.removeprefix(_PREFIX).split("-", 1)[0])
            if 0 <= time.time() - stamp <= _STALE and (pid not in active or stamp > active[pid][0]):
                active[pid] = stamp, folder
    return {pid: folder for pid, (_, folder) in active.items()}


def reload_scene(editor_pid: int | None = None) -> dict[str, Any]:
    """Reload the current XML from disk without discarding unsaved edits. Supply editor_pid if several editors are open."""
    sessions = _editors()
    if not sessions:
        return {"ok": False, "error": "No active Scene Editor found. Open the scene in the updated editor first."}
    if editor_pid is None and len(sessions) == 1:
        editor_pid = next(iter(sessions))
    if editor_pid not in sessions:
        return {"ok": False, "error": "Choose an active editor_pid.", "editorPids": sorted(sessions)}
    folder = sessions[editor_pid]
    request = folder / (uuid.uuid4().hex + ".reload")
    reply = request.with_suffix(".json")
    try:
        request.touch(exist_ok=False)
        started = time.monotonic()
        while time.monotonic() - started < 120:
            if reply.is_file():
                return dict(json.loads(reply.read_text(encoding="utf-8")), editorPid=editor_pid)
            if not folder.exists():
                return {"ok": False, "error": "The Scene Editor closed during reload."}
            if time.monotonic() - started > _STALE and request.exists():
                return {"ok": False, "error": "The Scene Editor did not accept the request in time."}
            time.sleep(.1)
        return {"ok": False, "error": "Timed out waiting for the editor. The preview may still be loading."}
    except (OSError, ValueError) as error:
        return {"ok": False, "error": str(error)}
    finally:
        with suppress(OSError):
            request.unlink(missing_ok=True)
            reply.unlink(missing_ok=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--reload", action="store_true", help="Request one reload instead of serving MCP")
    parser.add_argument("--pid", type=int, help="Scene Editor process to target with --reload")
    args = parser.parse_args()
    if args.reload:
        result = reload_scene(args.pid)
        print(json.dumps(result))
        return 0 if result["ok"] else 1
    if args.pid is not None:
        parser.error("--pid requires --reload")
    from mcp.server.fastmcp import FastMCP
    server = FastMCP("WorldOverhaul Scene Editor")
    server.tool()(reload_scene)
    server.run(transport="stdio")


if __name__ == "__main__":
    raise SystemExit(main())
