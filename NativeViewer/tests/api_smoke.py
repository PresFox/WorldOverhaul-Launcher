"""Isolated native-viewer API/runtime smoke. Never launches the game.

Usage: python api_smoke.py --viewer <built exe> --game-root <_Dev root>
The test only terminates helper processes that it starts itself.
"""
import argparse
import ctypes
import json
import math
from pathlib import Path
import queue
import subprocess
import threading
import tempfile
import time


class Viewer:
    def __init__(self, executable, root, *extra):
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--game-root", str(root), "--width", "640", "--height", "480", *extra],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", bufsize=1, cwd=executable.parent)
        self.messages = queue.Queue()
        self.stderr = []
        self.saved = []
        self.next_id = 1
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=self._errors, daemon=True).start()
        try:
            self.ready = self.wait(lambda m: m.get("event") == "ready", 45)
            self.hwnd = int(self.ready["hwnd"])
        except Exception:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait(timeout=5)
            raise

    def _read(self):
        try:
            for line in self.process.stdout:
                try:
                    self.messages.put(json.loads(line))
                except ValueError:
                    self.messages.put({"fatal": "Non-JSON stdout: " + line})
        finally:
            self.messages.put({"eof": True})

    def _errors(self):
        for line in self.process.stderr:
            self.stderr.append(line.rstrip())

    def wait(self, predicate, timeout=15):
        for index, item in enumerate(self.saved):
            if predicate(item):
                return self.saved.pop(index)
        deadline = time.monotonic() + timeout
        while True:
            try:
                item = self.messages.get(timeout=max(.001, deadline - time.monotonic()))
            except queue.Empty:
                raise AssertionError(f"Timed out; exit={self.process.poll()}, stderr={self.stderr[-8:]}")
            if "fatal" in item or item.get("event") == "error":
                raise AssertionError(item)
            if predicate(item):
                return item
            if item.get("eof"):
                raise AssertionError(f"Unexpected EOF; exit={self.process.poll()}, stderr={self.stderr[-8:]}")
            self.saved.append(item)

    def command(self, command, expected=True, **fields):
        ident = self.next_id
        self.next_id += 1
        self.send({"id": ident, "command": command, **fields})
        result = self.wait(lambda m: m.get("id") == ident)
        assert result.get("ok") is expected, result
        if not expected:
            assert result.get("error"), result
        return result

    def send(self, message):
        self.process.stdin.write(json.dumps(message) + "\n")
        self.process.stdin.flush()

    def state(self):
        return self.command("getState")

    def post(self, message, wparam=0, lparam=0):
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        post = user32.PostMessageW
        post.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_ssize_t]
        post.restype = ctypes.c_int
        assert post(self.hwnd, message, wparam, lparam), ctypes.get_last_error()

    def focus(self):
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        user32.SetForegroundWindow.argtypes = [ctypes.c_void_p]
        user32.SetFocus.argtypes = [ctypes.c_void_p]
        user32.ShowWindow.argtypes = [ctypes.c_void_p, ctypes.c_int]
        user32.BringWindowToTop.argtypes = [ctypes.c_void_p]
        user32.GetForegroundWindow.restype = ctypes.c_void_p
        user32.GetWindowThreadProcessId.argtypes = [ctypes.c_void_p, ctypes.c_void_p]
        user32.GetWindowThreadProcessId.restype = ctypes.c_uint
        user32.AttachThreadInput.argtypes = [ctypes.c_uint, ctypes.c_uint, ctypes.c_int]
        current = kernel32.GetCurrentThreadId()
        attached = []
        try:
            for thread in {user32.GetWindowThreadProcessId(user32.GetForegroundWindow(), None),
                           user32.GetWindowThreadProcessId(self.hwnd, None)}:
                if thread and thread != current and user32.AttachThreadInput(current, thread, True):
                    attached.append(thread)
            user32.ShowWindow(self.hwnd, 9)  # Restore the exact owned helper.
            user32.BringWindowToTop(self.hwnd)
            user32.SetForegroundWindow(self.hwnd)
            user32.SetFocus(self.hwnd)
            time.sleep(.15)
        finally:
            for thread in reversed(attached):
                user32.AttachThreadInput(current, thread, False)
        assert user32.GetForegroundWindow() == self.hwnd, "Cannot focus test viewer for keyboard test"

    def hold(self, key, seconds=.25):
        self.post(0x100, ord(key))  # WM_KEYDOWN
        time.sleep(seconds)
        self.post(0x101, ord(key))  # WM_KEYUP
        time.sleep(.1)

    def middle_drag(self):
        self.post(0x207, 0x10, (240 << 16) | 320)
        self.post(0x200, 0x10, (220 << 16) | 350)
        self.post(0x208, 0, (220 << 16) | 350)
        time.sleep(.15)

    def click(self, x=320, y=240, drag=False):
        user32 = ctypes.WinDLL("user32", use_last_error=True)
        post = user32.PostMessageW
        post.argtypes = [ctypes.c_void_p, ctypes.c_uint, ctypes.c_size_t, ctypes.c_ssize_t]
        post.restype = ctypes.c_int
        def message(kind, px, py, flags=0):
            assert post(self.hwnd, kind, flags, (py << 16) | px), ctypes.get_last_error()
        message(0x201, x, y, 1)  # WM_LBUTTONDOWN
        if drag:
            message(0x200, x + 20, y, 1)
        message(0x202, x + (20 if drag else 0), y)

    def ensure_no_click(self, seconds=.3):
        deadline = time.monotonic() + seconds
        assert not any(m.get("event") == "click" for m in self.saved), self.saved
        while time.monotonic() < deadline:
            try:
                item = self.messages.get(timeout=max(.001, deadline - time.monotonic()))
            except queue.Empty:
                break
            assert item.get("event") != "click", item
            assert not item.get("eof"), item
            self.saved.append(item)

    def close(self):
        if self.process.poll() is None:
            try:
                self.command("shutdown")
                self.process.wait(timeout=10)
            except Exception:
                self.process.kill()
                self.process.wait(timeout=5)
        for stream in (self.process.stdin, self.process.stdout, self.process.stderr):
            try:
                stream.close()
            except Exception:
                pass


def primitive(ident, kind="sphere", z=0):
    return {"id": ident, "type": kind, "position": {"x": 0, "y": 10, "z": z},
            "rotation": {"x": 0, "y": 0, "z": 0}, "dimensions": {"x": 2, "y": 2, "z": 2},
            "color": {"r": 1, "g": .8, "b": 0, "a": 1}, "visible": True, "pickable": True}


def run(executable, root, clicks):
    model = root / "media_soviet/paths/lampa.nmf"
    material = model.with_suffix(".mtl")
    assert model.is_file() and material.is_file(), "Native lamp test fixture missing"
    viewer = None
    try:
        viewer = Viewer(executable, root, "--model", str(model), "--material", str(material),
                        "--camera-mode", "Orbit", "--interactive")
        state = viewer.state()
        assert state["cameraMode"] == "Orbit" and state["interactive"] is True, state
        assert state["model"] and state["primitiveCount"] == 0, state
        viewer.command("ping")
        for mode in ("Off", "Free", "Orbit"):
            viewer.command("setCameraMode", mode=mode)
            assert viewer.state()["cameraMode"] == mode
        # Real window messages exercise focus/input handling, not just API state.
        viewer.focus()
        viewer.command("setCameraMode", mode="Off")
        viewer.command("setCamera", x=0, y=20, z=-20, yaw=0, pitch=-.3)
        camera = viewer.state()["camera"]
        viewer.hold("W")
        viewer.middle_drag()
        assert viewer.state()["camera"] == camera, "Off accepted input"
        viewer.command("setCameraMode", mode="Free")
        viewer.hold("W")
        moved = viewer.state()["camera"]
        assert moved["z"] > camera["z"] and moved["y"] == camera["y"], (camera, moved)
        viewer.middle_drag()
        rotated = viewer.state()["camera"]
        assert rotated["yaw"] != moved["yaw"] and rotated["pitch"] != moved["pitch"], rotated
        viewer.post(0x100, ord("W"))
        time.sleep(.15)
        viewer.post(0x8)  # WM_KILLFOCUS must clear held keys even without a key-up.
        time.sleep(.1)
        stopped = viewer.state()["camera"]
        time.sleep(.25)
        assert viewer.state()["camera"] == stopped, "Held key survived focus loss"
        viewer.focus()
        viewer.command("setCameraMode", mode="Orbit")
        viewer.hold("W", 1.6)
        high = viewer.state()["camera"]
        assert -math.radians(70) - 1e-5 <= high["pitch"] <= 0, high
        viewer.hold("W", .3)
        assert abs(viewer.state()["camera"]["pitch"] - high["pitch"]) < 1e-5, "Orbit upper cap failed"
        viewer.hold("S", 1.6)
        low = viewer.state()["camera"]
        assert -math.radians(70) - 1e-5 <= low["pitch"] <= 1e-5, low
        assert low["y"] >= .2, low  # Additional native terrain-height checks live in controller tests.
        before = viewer.state()
        viewer.command("setCameraMode", expected=False, mode="Invalid")
        viewer.command("loadModel", expected=False, model=str(root / "missing.nmf"), material=str(material))
        after = viewer.state()
        assert after["model"] == before["model"] and after["cameraMode"] == before["cameraMode"]
        viewer.command("unknown-command", expected=False)
        for amount in (0, .5, 1, 0):
            viewer.command("setDaylight", value=amount)
            assert abs(viewer.state()["daylight"] - amount) < 1e-5
        viewer.command("setDaylight", expected=False, value=2)
        assert viewer.state()["daylight"] == 0
        viewer.command("setCameraMode", mode="Off")
        viewer.command("setCamera", x=0, y=10, z=-10, yaw=0, pitch=0)
        marker = primitive("front")
        viewer.command("addPrimitive", primitive=marker)
        viewer.command("addPrimitive", expected=False, primitive=marker)
        viewer.command("addPrimitive", primitive=primitive("back", "box", 4))
        assert viewer.state()["primitiveCount"] == 2
        viewer.command("updatePrimitive", primitive={**marker, "color": {"r": 0, "g": 1, "b": 0, "a": 1}})
        viewer.command("updatePrimitive", expected=False, primitive=primitive("absent"))
        preserved = viewer.state()
        viewer.command("resize", width=800, height=600)
        resized = viewer.state()
        for key in ("camera", "cameraMode", "model", "primitiveCount", "daylight", "interactive"):
            assert resized[key] == preserved[key], (key, preserved[key], resized[key])
        assert resized["width"] == 800 and resized["height"] == 600
        viewer.command("resize", width=640, height=480)
        viewer.command("resize", expected=False, width=0, height=480)
        if clicks:
            viewer.command("clearModel")
            viewer.command("setEnvironment", terrain=False)
            viewer.click()
            hit = viewer.wait(lambda m: m.get("event") == "click")
            assert hit["hitKind"] == "primitive" and hit["objectId"] == "front", hit
            assert hit["worldPosition"] is not None and hit["button"] == "left", hit
            viewer.command("updatePrimitive", primitive={**marker, "visible": False})
            viewer.click()
            hit = viewer.wait(lambda m: m.get("event") == "click")
            assert hit["objectId"] == "back", hit
            viewer.command("removePrimitive", objectId="back")
            viewer.click()
            hit = viewer.wait(lambda m: m.get("event") == "click")
            assert hit["hitKind"] == "empty" and hit["worldPosition"] is None, hit
            viewer.click(drag=True)
            viewer.ensure_no_click()
            viewer.command("setInteractive", enabled=False)
            viewer.click()
            viewer.ensure_no_click()
        else:
            viewer.command("removePrimitive", objectId="back")
        viewer.command("removePrimitive", objectId="front")
        assert viewer.state()["primitiveCount"] == 0
        viewer.command("shutdown")
        assert viewer.process.wait(timeout=10) == 0
    finally:
        if viewer:
            viewer.close()
    # Startup JSONL is applied before ready, including explicit camera and mode.
    startup_path = None
    viewer = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", suffix=".jsonl", prefix="viewer-test-",
                                         dir=executable.parent, delete=False, encoding="utf-8") as startup:
            startup_path = Path(startup.name)
            for command in ({"id": 700, "command": "setCameraMode", "mode": "Off"},
                            {"id": 701, "command": "setCamera", "x": 4, "y": 22, "z": -8, "yaw": .1, "pitch": -.2},
                            {"id": 702, "command": "setInteractive", "enabled": True}):
                startup.write(json.dumps(command) + "\n")
        viewer = Viewer(executable, root, "--startup", str(startup_path))
        state = viewer.state()
        assert state["cameraMode"] == "Off" and state["interactive"] is True, state
        assert state["camera"]["x"] == 4 and state["camera"]["y"] == 22, state
        assert all(viewer.wait(lambda m, ident=i: m.get("id") == ident)["ok"] for i in (700, 701, 702))
    finally:
        if viewer:
            viewer.close()
        if startup_path:
            startup_path.unlink(missing_ok=True)
    # Separate lifecycle: stdin EOF must terminate the process cleanly.
    viewer = None
    try:
        viewer = Viewer(executable, root)
        viewer.send({"id": 999, "command": "ping"})
        viewer.process.stdin.close()
        reply = viewer.wait(lambda m: m.get("id") == 999)
        assert reply["ok"] is True
        assert viewer.process.wait(timeout=10) == 0
    finally:
        if viewer:
            viewer.close()
    print("PASS: startup/JSONL, keyboard/focus/modes, model preservation, daylight, primitives, resize, "
          + ("clicks, " if clicks else "") + "shutdown and EOF")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", required=True, type=Path)
    parser.add_argument("--game-root", required=True, type=Path)
    parser.add_argument("--skip-clicks", action="store_true", help="Skip Windows message-based picking assertions")
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), not args.skip_clicks)
