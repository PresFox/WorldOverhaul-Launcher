"""Verify cached road edits over IPC with no visible window or desktop input."""
import argparse
import ctypes
import hashlib
import math
from pathlib import Path
import re
import tempfile

from api_smoke import Viewer


def same_camera(a, b):
    return all(abs(a[key] - b[key]) < 1e-5 for key in a)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--content-root", type=Path, required=True)
    parser.add_argument("--road", type=Path, required=True)
    args = parser.parse_args()
    source = args.road.resolve(strict=True)
    source_bytes = source.read_bytes()
    original_hash = hashlib.sha256(source_bytes).hexdigest()
    user32 = ctypes.WinDLL("user32")
    user32.IsWindowVisible.argtypes = [ctypes.c_void_p]
    user32.GetForegroundWindow.restype = ctypes.c_void_p
    with tempfile.TemporaryDirectory(prefix="native-road-draft-") as cache:
        draft = Path(cache) / "draft.ini"
        draft.write_bytes(source_bytes)
        viewer = Viewer(args.viewer.resolve(), args.game_root.resolve(),
            "--content-root", str(args.content_root.resolve()), "--hidden",
            "--camera-start", "top", "--camera-mode", "point-orbit")
        try:
            assert not user32.IsWindowVisible(viewer.hwnd)
            assert user32.GetForegroundWindow() != viewer.hwnd
            before = viewer.state()
            viewer.command("loadRoad", definition=str(draft), sourceDefinition=str(source),
                preserveView=True, length=200)
            loaded = viewer.state()
            assert loaded["roadSourceDefinition"] == str(source), loaded
            assert loaded["road"] == str(draft), loaded
            assert abs(loaded["camera"]["pitch"] + math.pi / 2) < 1e-5
            assert not same_camera(before["camera"], loaded["camera"]), "First road did not frame"

            # A width change would normally refit the camera. No setCamera
            # override is used, so this specifically verifies preserveView.
            text = source_bytes.decode("utf-8-sig")
            edited, count = re.subn(r"(?m)(^\s*\$WIDTH\s+)([0-9.]+)",
                lambda match: match[1] + str(float(match[2]) + 2), text, count=1)
            assert count == 1, "Road fixture has no lane width"
            edited_bytes = edited.encode("utf-8")
            draft.write_bytes(edited_bytes)
            viewer.command("loadRoad", definition=str(draft), sourceDefinition=str(source),
                preserveView=True, length=240)
            reloaded = viewer.state()
            assert same_camera(loaded["camera"], reloaded["camera"]), "Edit reset the camera"
            assert reloaded["roadLength"] == 240
            for era in ("old", "mid", "late", "default"):
                viewer.command("setRoadEra", era=era)
                state = viewer.state()
                assert state["roadEra"] == era
                assert state["road"] == str(draft) and state["roadSourceDefinition"] == str(source)
                assert same_camera(loaded["camera"], state["camera"]), "Era reset the camera"
            viewer.command("resetView")
            assert not same_camera(loaded["camera"], viewer.state()["camera"]), "Reset did not use edited width"
            viewer.command("loadRoad", expected=False, definition=str(draft),
                sourceDefinition=str(Path(cache) / "outside.ini"), preserveView=True)
            assert viewer.state()["road"] == str(draft), "Rejected source replaced the road"
            viewer.command("clearRoad")
            assert viewer.state()["roadSourceDefinition"] == ""
            assert not user32.IsWindowVisible(viewer.hwnd)
            assert user32.GetForegroundWindow() != viewer.hwnd
            assert hashlib.sha256(source.read_bytes()).hexdigest() == original_hash
            assert draft.read_bytes() == edited_bytes
            print("PASS cached source resolution, first frame, edit/era camera preservation, reset, rejection, hidden lifecycle")
        finally:
            viewer.close()


if __name__ == "__main__":
    main()
