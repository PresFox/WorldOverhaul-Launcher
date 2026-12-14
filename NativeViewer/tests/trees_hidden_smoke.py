"""Hidden native C3D tree lifecycle smoke; never launches the game executable."""
import argparse
import ctypes
import json
from pathlib import Path
import queue
import subprocess
import threading
import time


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--pause-before-render", type=Path)
    parser.add_argument("--test-visibility", action="store_true", help="Explicitly show the helper; omitted smoke runs stay hidden")
    args = parser.parse_args()
    root = args.game_root.resolve(strict=True)
    process = subprocess.Popen(
        [str(args.viewer.resolve()), "--stdio", "--game-root", str(root), "--width", "640", "--height", "480", "--hidden", "--trees"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        text=True, encoding="utf-8", bufsize=1, cwd=root)
    messages = queue.Queue()
    diagnostics = []
    def read_stdout():
        for line in process.stdout:
            try:
                messages.put(json.loads(line))
            except ValueError:
                messages.put({"fatal": line})
        messages.put({"eof": True})
    def read_stderr():
        diagnostics.extend(line.rstrip() for line in process.stderr)
    threading.Thread(target=read_stdout, daemon=True).start()
    threading.Thread(target=read_stderr, daemon=True).start()
    next_id = 0
    def read(timeout=120):
        try:
            item = messages.get(timeout=timeout)
        except queue.Empty:
            raise TimeoutError(f"viewer timed out, exit={process.poll()}")
        if "fatal" in item or item.get("eof"):
            raise RuntimeError(f"viewer exited {process.poll()}: {diagnostics[-8:]} {item}")
        if item.get("event") == "error":
            raise RuntimeError(item)
        return item
    def command(name, expected=True, **fields):
        nonlocal next_id
        next_id += 1
        process.stdin.write(json.dumps({"id": next_id, "command": name, **fields}) + "\n")
        process.stdin.flush()
        print(f"sent {name} id={next_id}", flush=True)
        while True:
            item = read(60)
            if item.get("id") == next_id:
                if item.get("ok") is not expected:
                    raise RuntimeError(item.get("error", f"unexpected result: {item}"))
                if not expected:
                    assert item.get("error"), item
                    print(f"rejected {name}", flush=True)
                    return item
                if not item.get("ok"):
                    raise RuntimeError(item.get("error"))
                print(f"done {name} id={next_id}", flush=True)
                return item
            if item.get("event") == "error":
                raise RuntimeError(item)
    try:
        ready = read()
        print("ready", flush=True)
        assert ready.get("event") == "ready", ready
        hwnd = int(ready["hwnd"])
        visible = ctypes.WinDLL("user32", use_last_error=True).IsWindowVisible
        visible.argtypes = [ctypes.c_void_p]
        visible.restype = ctypes.c_int
        assert not visible(hwnd), "--hidden created a visible native viewer window"
        print("hidden hwnd verified", flush=True)
        state = command("getState")
        catalogue = root / "WorldOverhaul/vfx/core/trees/trees.json"
        expected = json.loads(catalogue.read_text(encoding="utf-8-sig"))["trees"]
        assert state["hidden"] and state["treeTypeCount"] == len(expected) and state["treeCount"] == 0, state
        types = command("listTreeTypes")["types"]
        assert len(types) == len(expected) >= 2 and types[0]["id"] > 0, types[:2]
        assert {(item["id"], item["type"]) for item in types} == {
            (item["id"], item["internal_name"]) for item in expected}
        first_type = types[0]["type"]
        trees = [
            {"id": "smoke-a", "type": first_type, "position": {"x": 0, "y": 0, "z": 0}},
            {"id": "smoke-b", "type": types[1]["id"], "position": {"x": 4, "y": 0, "z": 0}},
        ]
        assert command("replaceTrees", trees=trees)["treeCount"] == 2
        rejected = command("replaceTrees", expected=False, trees=[{**trees[0], "type": "missing-tree-type"}])
        assert rejected.get("error"), rejected
        assert command("getState")["treeCount"] == 2
        command("clearTrees")
        assert command("getState")["treeCount"] == 0
        command("replaceTrees", trees=trees)
        command("resize", width=800, height=600)
        state = command("getState")
        assert state["treeCount"] == 2 and state["width"] == 800 and state["height"] == 600, state
        if args.pause_before_render is not None:
            gate = args.pause_before_render.resolve()
            gate.unlink(missing_ok=True)
            print(f"paused before render; create {gate} to continue", flush=True)
            deadline = time.monotonic() + 120
            while not gate.exists():
                if time.monotonic() >= deadline:
                    raise TimeoutError("debugger render gate timed out")
                time.sleep(.1)
            gate.unlink(missing_ok=True)
        frames = state["renderedFrames"]
        command("renderFrame")
        state = command("getState")
        assert state["renderedFrames"] > frames and state["hidden"], state
        if args.test_visibility:
            command("setVisible", visible=True)
            assert visible(hwnd), "setVisible(true) did not reveal the helper"
        command("setVisible", visible=False)
        assert not visible(hwnd), "setVisible(false) did not hide the helper"
        command("shutdown")
        process.wait(timeout=30)
        assert process.returncode == 0, process.returncode
        print(f"PASS: hidden startup, {len(types)} catalogue types, replace/reject/clear/re-add, resize restore, explicit frame, hide, shutdown")
    finally:
        if process.poll() is None:
            process.kill()
            process.wait(timeout=5)


if __name__ == "__main__":
    main()
