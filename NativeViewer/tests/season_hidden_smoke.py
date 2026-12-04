"""Hidden seasonal road-prop/tree checks using real tester assets, without desktop input."""
import argparse
import ctypes
import hashlib
import json
import math
from pathlib import Path
import queue
import shutil
import subprocess
import threading


class Viewer:
    def __init__(self, executable, root, road, output, trees=False, content_root=None):
        self.diagnostics = []
        self.messages = queue.Queue()
        self.next_id = 0
        self.output = output
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--game-root", str(root), "--road", str(road),
             "--road-era", "mid", "--road-length", "200", "--camera-mode", "point-orbit",
             "--camera-start", "top", "--width", "900", "--height", "500", "--hidden"]
            + (["--trees"] if trees else []) + (["--content-root", str(content_root)] if content_root else []),
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", bufsize=1, cwd=root,
            creationflags=subprocess.CREATE_NO_WINDOW)
        def stdout():
            for line in self.process.stdout:
                try:
                    self.messages.put(json.loads(line))
                except ValueError:
                    self.messages.put({"fatal": line})
            self.messages.put({"eof": True})
        def stderr():
            self.diagnostics.extend(line.rstrip() for line in self.process.stderr)
        threading.Thread(target=stdout, daemon=True).start()
        threading.Thread(target=stderr, daemon=True).start()
        try:
            ready = self.read(180)
            assert ready.get("event") == "ready", ready
            self.hwnd = int(ready["hwnd"])
            self.assert_hidden()
        except BaseException:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait(timeout=5)
            (self.output / "ipc-stderr.log").write_text("\n".join(self.diagnostics), encoding="utf-8")
            raise

    def assert_hidden(self):
        user32 = ctypes.WinDLL("user32")
        user32.IsWindowVisible.argtypes = [ctypes.c_void_p]
        user32.GetForegroundWindow.restype = ctypes.c_void_p
        assert not user32.IsWindowVisible(self.hwnd), "Viewer unexpectedly visible"
        assert user32.GetForegroundWindow() != self.hwnd, "Viewer unexpectedly foreground"

    def read(self, timeout=60):
        try:
            item = self.messages.get(timeout=timeout)
        except queue.Empty:
            raise TimeoutError(f"Viewer timed out; exit={self.process.poll()}, {self.diagnostics[-8:]}")
        if item.get("eof") or "fatal" in item or item.get("event") == "error":
            raise RuntimeError(f"Viewer failed: {item}; {self.diagnostics[-8:]}")
        return item

    def command(self, name, expected=True, **fields):
        self.next_id += 1
        self.process.stdin.write(json.dumps({"id": self.next_id, "command": name, **fields}) + "\n")
        self.process.stdin.flush()
        while True:
            result = self.read()
            if result.get("id") == self.next_id:
                assert result.get("ok") is expected, result
                self.assert_hidden()
                return result

    def close(self):
        try:
            if self.process.poll() is None:
                self.command("shutdown")
                self.process.wait(timeout=30)
            assert self.process.returncode == 0, self.process.returncode
        finally:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait(timeout=5)
            (self.output / "ipc-stderr.log").write_text("\n".join(self.diagnostics), encoding="utf-8")


def same_camera(a, b):
    return all(abs(a[key] - b[key]) < 1e-5 for key in a)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--road", type=Path, help="Optional isolated road definition using installed catalogue assets")
    parser.add_argument("--content-root", type=Path, help="Runtime root containing the selected road's config directory")
    parser.add_argument("--with-trees", action="store_true")
    parser.add_argument("--capture-frames", type=int, default=360,
                        help="Allow native HDR exposure to settle before capture")
    parser.add_argument("--planter-x", type=float, default=-5.4)
    parser.add_argument("--planter-z", type=float, default=5.0)
    args = parser.parse_args()
    root = args.game_root.resolve(strict=True)
    executable = args.viewer.resolve(strict=True)
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    content_root = args.content_root.resolve(strict=True) if args.content_root else None
    if args.road:
        road = args.road.resolve(strict=True)
    else:
        # The installed avenue references stale pole IDs. Exercise its genuine
        # planter selection in an isolated copy of the current working road.
        source = root / "WorldOverhaul/config/infrastructure/roads/native/road_asphaltside"
        content_root = output / "fixture"
        config = content_root / "config/infrastructure"
        fixture = config / "roads/custom/season_preview_fixture"
        fixture.mkdir(parents=True)
        road = fixture / "season_preview_fixture.ini"
        definition = (source / "road_asphaltside.ini").read_text(encoding="utf-8-sig")
        definition = definition.replace("$INTERNAL_NAME road_asphaltside", "$INTERNAL_NAME season_preview_fixture", 1)
        block = "\n    $MESH\n    $POSITION LEFT\n    $OFFSET 1\n    $PROP_MODEL planters_standard_3\n    $DISTANCE 10\n    $ROTATION 90\n    $MESH_ADD\n"
        assert "\n$LANE_ADD" in definition
        definition = definition.replace("\n$LANE_ADD", block + "\n$LANE_ADD", 1)
        road.write_text(definition, encoding="utf-8")
        for name in ("icon.png", "blueprint.dds"):
            shutil.copy2(source / name, fixture / name)
        installed_config = root / "WorldOverhaul/config/infrastructure"
        shutil.copy2(installed_config / "builder_constants.ini", config / "builder_constants.ini")
        shutil.copytree(installed_config / "_profiles", config / "_profiles")
        # The viewer reads the existing assets through this private junction;
        # its configuration and all generated outputs stay in the Dev fixture.
        quoted = lambda value: "'" + str(value).replace("'", "''") + "'"
        subprocess.run(["powershell", "-NoProfile", "-Command",
                        "New-Item -ItemType Junction -Path " + quoted(content_root / "vfx")
                        + " -Target " + quoted(root / "WorldOverhaul/vfx") + " | Out-Null"],
                       check=True, creationflags=subprocess.CREATE_NO_WINDOW)
    assert road.is_file(), road
    tree_type = None
    if args.with_trees:
        catalogue = json.loads((root / "WorldOverhaul/vfx/core/trees/trees.json").read_text(encoding="utf-8-sig"))
        seasonal = [t for t in catalogue["trees"] if t.get("seasons", {}).get("seasons")]
        tree_type = next((t["internal_name"] for t in seasonal if "birch" in t["internal_name"].lower()), seasonal[0]["internal_name"])
    trees = [{"id": "season-close", "type": tree_type, "position": {"x": 0, "y": 0, "z": 0}},
             {"id": "season-far", "type": tree_type, "position": {"x": 0, "y": 0, "z": 260}}]
    viewer = Viewer(executable, root, road, output, args.with_trees, content_root)
    try:
        initial = viewer.command("getState")
        ground = initial["groundElevation"]
        for tree in trees:
            tree["position"]["y"] = ground
        assert initial["season"] == "harvest", initial
        if args.with_trees:
            viewer.command("replaceTrees", trees=trees)
        for season in ("grow", "harvest", "winter", "grow", "harvest", "winter"):
            viewer.command("setSeason", season=season)
            viewer.command("renderFrame")
            state = viewer.command("getState")
            assert state["season"] == season
            assert same_camera(initial["camera"], state["camera"])
            assert state["roadEra"] == "mid" and state["roadLength"] == 200
        before = viewer.command("getState")
        viewer.command("setSeason", expected=False, season="spring-ish")
        after = viewer.command("getState")
        for key in ("season", "camera", "roadEra", "roadLength", "model", "road"):
            assert after[key] == before[key], (key, before[key], after[key])
        for era in ("old", "mid", "late"):
            viewer.command("setRoadEra", era=era)
            viewer.command("renderFrame")
            state = viewer.command("getState")
            assert state["season"] == "winter" and state["roadEra"] == era
            assert same_camera(before["camera"], state["camera"])
        viewer.command("resize", width=800, height=450)
        viewer.command("renderFrame")
        viewer.command("resetView")
        state = viewer.command("getState")
        assert state["season"] == "winter" and state["roadEra"] == "late"
        assert state["treeCount"] == (2 if args.with_trees else 0)
        # The road terrain is flat at the reported base. Host commands obey the same metre
        # of clearance as camera gestures, including when input is disabled.
        for mode in ("Free", "Off", "Orbit", "ZoomOnly", "PointOrbit"):
            viewer.command("setCameraMode", mode=mode)
            viewer.command("setCamera", x=0, y=-5, z=0, yaw=0, pitch=-.5)
            assert abs(viewer.command("getState")["camera"]["y"] - (ground + 1)) < 1e-5, mode
            viewer.command("moveCamera", up=-20)
            assert abs(viewer.command("getState")["camera"]["y"] - (ground + 1)) < 1e-5, mode
        print("PASS: 1m camera floor for direct position/movement in every mode", flush=True)
        print("PASS: grow/harvest/winter render, invalid rejection, era/reset/resize preservation", flush=True)
    finally:
        viewer.close()

    # The capture path encodes the C3D render target as a PNG.
    # These are evidence for visual review; differing hashes alone do not prove appearance.
    captures = []
    for kind in (["terrain", "planter", "tree"] if args.with_trees else ["terrain", "planter"]):
        for season in ("grow", "harvest", "winter"):
            commands = [{"command": "setSeason", "season": season}]
            if kind == "terrain":
                camera = {"x": 0, "y": 65, "z": 0, "yaw": math.pi / 2, "pitch": -math.pi / 2}
            elif kind == "tree":
                commands.append({"command": "replaceTrees", "trees": trees})
                camera = {"x": 0, "y": 13, "z": -28, "yaw": 0, "pitch": -.18}
            else:
                camera = {"x": args.planter_x, "y": 5, "z": args.planter_z, "yaw": math.pi / 2, "pitch": -math.pi / 2}
            camera["y"] += ground
            commands.append({"command": "setCamera", **camera})
            startup = output / f"{kind}-{season}.jsonl"
            startup.write_text("".join(json.dumps({"id": i + 1, **command}) + "\n" for i, command in enumerate(commands)), encoding="utf-8")
            capture = output / f"{kind}-{season}.png"
            process = subprocess.run(
                [str(executable), "--game-root", str(root), "--road", str(road), "--road-era", "mid",
                 "--road-length", "200", "--hidden", "--frames", str(args.capture_frames), "--width", "700", "--height", "500",
                 "--startup", str(startup), "--capture-frame", str(capture)]
                + (["--trees"] if kind == "tree" else [])
                + (["--content-root", str(content_root)] if content_root else []), cwd=root, capture_output=True, text=True, encoding="utf-8",
                timeout=180, creationflags=subprocess.CREATE_NO_WINDOW)
            (output / f"{kind}-{season}.log").write_text(process.stdout + process.stderr, encoding="utf-8")
            assert process.returncode == 0, (kind, season, process.returncode, process.stderr[-2000:])
            assert capture.is_file() and capture.stat().st_size > 1000, capture
            captures.append({"kind": kind, "season": season, "path": str(capture), "sha256": hashlib.sha256(capture.read_bytes()).hexdigest()})
            print(f"Captured {capture}", flush=True)
    (output / "results.json").write_text(json.dumps({"status": "passed", "tree_type": tree_type, "captures": captures}, indent=2), encoding="utf-8")
    print("PASS: native hidden captures completed; inspect images for seasonal appearance", flush=True)


if __name__ == "__main__":
    main()
