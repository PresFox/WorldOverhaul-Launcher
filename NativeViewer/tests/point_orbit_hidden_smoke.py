"""Exercise PointOrbit through a hidden native child HWND; never controls the desktop."""
import argparse
import ctypes
from ctypes import wintypes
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
    args = parser.parse_args()
    root = args.game_root.resolve(strict=True)
    road = root / "WorldOverhaul/config/infrastructure/roads/native/road_asphaltside/road_asphaltside.ini"
    user32 = ctypes.WinDLL("user32", use_last_error=True)
    user32.CreateWindowExW.argtypes = [wintypes.DWORD, wintypes.LPCWSTR, wintypes.LPCWSTR,
        wintypes.DWORD, ctypes.c_int, ctypes.c_int, ctypes.c_int, ctypes.c_int,
        wintypes.HWND, wintypes.HMENU, wintypes.HINSTANCE, ctypes.c_void_p]
    user32.CreateWindowExW.restype = wintypes.HWND
    user32.GetForegroundWindow.restype = wintypes.HWND
    user32.IsWindowVisible.argtypes = [wintypes.HWND]
    user32.PostMessageW.argtypes = [wintypes.HWND, wintypes.UINT, wintypes.WPARAM, wintypes.LPARAM]
    user32.GetMessageW.argtypes = [ctypes.POINTER(wintypes.MSG), wintypes.HWND, wintypes.UINT, wintypes.UINT]
    user32.TranslateMessage.argtypes = [ctypes.POINTER(wintypes.MSG)]
    user32.DispatchMessageW.argtypes = [ctypes.POINTER(wintypes.MSG)]
    user32.DispatchMessageW.restype = wintypes.LPARAM
    foreground = user32.GetForegroundWindow()
    observed_foregrounds = {foreground}
    parents = queue.Queue()

    def parent_thread():
        # No WS_VISIBLE, ShowWindow, activation, or global input is used.
        parent = user32.CreateWindowExW(0, "STATIC", "Hidden PointOrbit test host", 0,
            0, 0, 1100, 350, None, None, None, None)
        parents.put(parent)
        if not parent:
            return
        msg = wintypes.MSG()
        while user32.GetMessageW(ctypes.byref(msg), None, 0, 0) > 0:
            user32.TranslateMessage(ctypes.byref(msg))
            user32.DispatchMessageW(ctypes.byref(msg))

    threading.Thread(target=parent_thread, daemon=True).start()
    parent = parents.get(timeout=10)
    assert parent, "Cannot create hidden test host"
    assert not user32.IsWindowVisible(parent)
    process = subprocess.Popen([str(args.viewer.resolve()), "--stdio", "--game-root", str(root),
        "--parent-hwnd", str(parent), "--width", "1100", "--height", "350", "--hidden",
        "--interactive", "--road", str(road), "--camera-start", "top", "--camera-mode", "point-orbit"],
        stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
        text=True, encoding="utf-8", bufsize=1, cwd=root)
    messages, events, diagnostics = queue.Queue(), [], []

    def stdout_reader():
        for line in process.stdout:
            try:
                messages.put(json.loads(line))
            except ValueError:
                messages.put({"fatal": line})
        messages.put({"eof": True})

    def stderr_reader():
        diagnostics.extend(line.rstrip() for line in process.stderr)

    threading.Thread(target=stdout_reader, daemon=True).start()
    threading.Thread(target=stderr_reader, daemon=True).start()
    next_id = 0

    def read():
        item = messages.get(timeout=60)
        if item.get("fatal") or item.get("eof") or item.get("event") == "error":
            raise RuntimeError(f"{item}; exit={process.poll()}; {diagnostics[-8:]}")
        return item

    def command(name, **fields):
        nonlocal next_id
        next_id += 1
        process.stdin.write(json.dumps({"id": next_id, "command": name, **fields}) + "\n")
        process.stdin.flush()
        while True:
            item = read()
            if item.get("id") == next_id:
                assert item.get("ok"), item
                return item
            events.append(item)

    def post(message, wparam=0, x=0, y=0):
        assert user32.PostMessageW(hwnd, message, wparam, (y << 16) | (x & 0xffff))
        time.sleep(.08)
        current_foreground = user32.GetForegroundWindow()
        observed_foregrounds.add(current_foreground)
        assert current_foreground not in (hwnd, parent), "Hidden test window became foreground"
        assert not user32.IsWindowVisible(hwnd), "Viewer unexpectedly became visible"

    def state():
        return command("getState")["camera"]

    def unchanged(before, after):
        return all(abs(before[key] - after[key]) < 1e-5 for key in before)

    try:
        ready = read()
        assert ready.get("event") == "ready", ready
        hwnd = int(ready["hwnd"])
        assert not user32.IsWindowVisible(hwnd)
        assert command("getState")["cameraMode"] == "PointOrbit"
        command("renderFrame")
        initial = state()
        post(0x201, 1, 500, 130)  # WM_LBUTTONDOWN
        assert unchanged(initial, state()), "Press changed camera"
        post(0x200, 1, 502, 132)  # movement below click threshold
        post(0x202, 0, 502, 132)
        assert unchanged(initial, state()), "Ordinary click changed camera"
        clicks = [e for e in events if e.get("event") == "click"]
        assert len(clicks) == 1, events
        print("PASS: click selection without camera movement", flush=True)

        # A visible unpickable object must block selection behind it while its
        # physical surface remains a valid orbit pivot.
        hit = clicks[0]["worldPosition"]
        assert hit is not None, clicks
        command("addPrimitive", primitive={"id": "orbit-blocker", "type": "box",
            "position": {"x": hit["x"], "y": hit["y"] + 3, "z": hit["z"]},
            "dimensions": {"x": 8, "y": 4, "z": 8},
            "color": {"r": 1, "g": 0, "b": 0, "a": 1},
            "visible": True, "pickable": False})
        command("renderFrame")
        events.clear()
        post(0x201, 1, 502, 132)
        post(0x202, 0, 502, 132)
        state()
        blocked = [e for e in events if e.get("event") == "click"]
        assert len(blocked) == 1 and blocked[0]["hitKind"] == "empty", blocked
        assert blocked[0]["objectId"] is None and blocked[0]["worldPosition"] is None, blocked
        events.clear()
        post(0x201, 1, 502, 132)
        post(0x200, 1, 530, 160)
        assert not unchanged(initial, state()), "Unpickable visible surface did not support orbit"
        post(0x202, 0, 530, 160)
        state()
        assert not [e for e in events if e.get("event") == "click"], events
        command("removePrimitive", objectId="orbit-blocker")
        command("setCamera", **initial)
        print("PASS: visible unpickable blocker prevents selection behind it and supports orbit", flush=True)

        events.clear()
        post(0x201, 1, 500, 130)
        post(0x200, 1, 560, 190)
        rotated = state()
        if unchanged(initial, rotated):
            raise RuntimeError("Hidden child did not receive active camera input. Do not bypass focus guard; live gesture remains unverified.")
        post(0x202, 0, 560, 190)
        state()
        assert not [e for e in events if e.get("event") == "click"], events
        print("PASS: left drag rotates and suppresses click", flush=True)
        post(0x100, ord("W"))
        post(0x100, ord("A"))
        assert unchanged(rotated, state()), "WASD moved PointOrbit camera"
        post(0x101, ord("W"))
        post(0x101, ord("A"))
        post(0x20A, 120 << 16)
        zoomed = state()
        assert not unchanged(rotated, zoomed), "Wheel did not zoom"
        print("PASS: WASD disabled and wheel zoom active", flush=True)

        for cancellation in (0x8, 0x215):  # WM_KILLFOCUS, WM_CAPTURECHANGED
            before = state()
            post(0x201, 1, 500, 130)
            post(cancellation)
            post(0x200, 1, 570, 195)
            post(0x202, 0, 570, 195)
            assert unchanged(before, state()), "Cancelled drag changed camera"
        before = state()
        post(0x201, 1, 500, 130)
        command("setCameraMode", mode="Off")
        post(0x200, 1, 570, 195)
        post(0x202, 0, 570, 195)
        assert unchanged(before, state()), "Mode change retained a drag"
        command("setCameraMode", mode="point-orbit")
        command("resize", width=800, height=600)
        assert unchanged(before, state()), "Resize changed camera"
        command("renderFrame")
        print("PASS: focus/capture/mode cancellation and resize", flush=True)
        command("resetView")
        reset = command("getState")
        assert unchanged(initial, reset["camera"]), "Reset did not restore the initial top-road view"
        assert reset["cameraMode"] == "PointOrbit", "Reset changed camera mode"
        manual = {"x": 2.5, "y": 77, "z": -4, "yaw": .4, "pitch": -.3}
        command("setCamera", **manual)
        for era in ("old", "mid", "late"):
            command("setRoadEra", era=era)
            era_state = command("getState")
            assert unchanged(manual, era_state["camera"]), f"Era {era} changed manual camera"
            assert era_state["cameraMode"] == "PointOrbit", f"Era {era} changed camera mode"
            assert era_state["roadEra"] == era and era_state["roadLength"] == 200, era_state
        print("PASS: resetView restores framing and era changes preserve manual camera", flush=True)
        command("shutdown")
        process.wait(timeout=30)
        assert process.returncode == 0, process.returncode
        assert user32.GetForegroundWindow() not in (hwnd, parent)
        print("PASS: hidden PointOrbit input smoke; test windows never foreground; "
              f"{len(observed_foregrounds) - 1} other foreground window(s) observed; exit 0", flush=True)
    finally:
        if process.poll() is None:
            process.kill()
            process.wait(timeout=5)
        user32.PostMessageW(parent, 0x10, 0, 0)


if __name__ == "__main__":
    main()
