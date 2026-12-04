"""Hidden native water/preset integration checks; never focuses the desktop.

Terrain heights are probed through the existing one-metre camera floor. This
checks the native collision result, not merely the requested preset name.
Captures require visual review for water, shorelines and reflections.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import queue
import subprocess
import threading

from season_hidden_smoke import Viewer
from shadow_hidden_smoke import rendered_state
from shader_profiles_hidden_smoke import asset_hashes


class WaterViewer(Viewer):
    """Reuse the existing IPC and hidden-window checks with terrain-only startup."""
    def __init__(self, executable, root, output, extra=()):
        self.diagnostics = []
        self.messages = queue.Queue()
        self.next_id = 0
        self.output = output
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--game-root", str(root), "--hidden",
             "--camera-mode", "Off", "--width", "900", "--height", "500", *extra],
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
            (output / "ipc-stderr.log").write_text("\n".join(self.diagnostics), encoding="utf-8")
            raise


def protected_hashes(root):
    media = root / "media_soviet"
    paths = {path for path in (media / "waterriver").rglob("*") if path.is_file()}
    assert paths, "Native waterriver resources are missing"
    paths.update((media / "shaders_d3d11" / name).resolve(strict=True)
                 for name in ("default_water.inix", "default_terrain.inix"))
    result = {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in sorted(paths)}
    # Native initializer 1404F3C30 pairs high3 with eletric_low2.mtl.
    result.update(asset_hashes(root, {
        "model": (media / "editor/models/eletric_high3.nmf").resolve(strict=True),
        "material": (media / "editor/models/eletric_low2.mtl").resolve(strict=True),
    }))
    return result


def reflection_instance(root):
    # The native pylon is roughly 24 m wide and 22 m tall. The coast reaches
    # its level 10 m bank at x=-20; its origin here sits on that bank. A camera
    # over the water sees both the real pylon and its reflected silhouette.
    return {"id": "shore-pylon", "shaderProfile": "infrastructure",
            "model": str((root / "media_soviet/editor/models/eletric_high3.nmf").resolve(strict=True)),
            "material": str((root / "media_soviet/editor/models/eletric_low2.mtl").resolve(strict=True)),
            "position": {"x": -23, "y": 10, "z": 0}}


def state_signature(state):
    return {key: state[key] for key in
            ("terrainPreset", "water", "camera", "season", "environment")}


def rejected_without_change(viewer, command, **fields):
    before = state_signature(viewer.command("getState"))
    result = viewer.command(command, expected=False, **fields)
    assert result.get("error"), result
    assert state_signature(rendered_state(viewer)) == before, result


def rejected_overflow(viewer):
    # 1e999 is syntactically a JSON number but cannot be a finite native float.
    # Parsing may reject before recovering the command ID, hence accepting null.
    before = state_signature(viewer.command("getState"))
    viewer.next_id += 1
    identifier = viewer.next_id
    viewer.process.stdin.write('{"id":%d,"command":"setWater","enabled":false,"level":1e999}\n' % identifier)
    viewer.process.stdin.flush()
    response = viewer.read()
    assert response.get("id") in (None, identifier) and response.get("ok") is False, response
    assert response.get("error"), response
    assert state_signature(rendered_state(viewer)) == before, response


def height_at(viewer, x, z):
    viewer.command("setCamera", x=x, y=-100, z=z, yaw=0, pitch=0)
    state = viewer.command("getState")
    assert abs(state["camera"]["x"] - x) < .001 and abs(state["camera"]["z"] - z) < .001, state
    height = state["camera"]["y"] - 1
    assert math.isfinite(height), state
    return height


def verify_heights(viewer, preset):
    locations = {"centre": (0, 0), "west": (-100, 0), "east": (100, 0),
                 "north": (0, 100), "south": (0, -100)}
    heights = {name: height_at(viewer, *point) for name, point in locations.items()}
    if preset == "flat":
        assert all(abs(height - 10) < .25 for height in heights.values()), heights
    elif preset == "river":
        assert all(abs(heights[name] + 4) < .25 for name in ("centre", "north", "south")), heights
        assert all(abs(heights[name] - 10) < .25 for name in ("west", "east")), heights
        heights["west_shore"] = height_at(viewer, -30, 0)
        heights["east_shore"] = height_at(viewer, 30, 0)
        assert abs(heights["west_shore"]) < 1 and abs(heights["east_shore"]) < 1, heights
    else:
        assert abs(heights["west"] - 10) < .25 and abs(heights["east"] + 6) < .25, heights
        assert all(abs(heights[name]) < 1 for name in ("centre", "north", "south")), heights
    return heights


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--capture-frames", type=int, default=240)
    args = parser.parse_args()
    executable = args.viewer.resolve(strict=True)
    root = args.game_root.resolve(strict=True)
    output = args.output.resolve()
    development_root = Path(__file__).resolve().parents[4]
    assert output.is_relative_to(development_root / "WorldOverhaul_build"), "Use development verification output"
    assert args.capture_frames >= 200, "Allow native water/terrain and HDR to settle"
    output.mkdir(parents=True, exist_ok=False)
    before_hashes = protected_hashes(root)
    evidence = {"status": "incomplete", "visual_review": "pending", "runtime": [], "heights": {}}
    viewer = WaterViewer(executable, root, output)
    try:
        initial = rendered_state(viewer)
        assert initial["terrainPreset"] == "flat", initial
        assert initial["water"]["enabled"] is False and initial["water"]["level"] == 0, initial
        evidence["heights"]["flat"] = verify_heights(viewer, "flat")
        evidence["runtime"].append("default Flat starts at land10 with water disabled")

        for preset in ("river", "coast", "flat"):
            viewer.command("setTerrainPreset", preset=preset)
            state = rendered_state(viewer)
            assert state["terrainPreset"] == preset, state
            assert state["water"]["enabled"] is (preset != "flat") and state["water"]["level"] == 0, state
            evidence["heights"][preset] = verify_heights(viewer, preset)
        evidence["runtime"].append("all presets rendered and native collision heights matched terrain shapes")

        rejected_without_change(viewer, "setTerrainPreset", preset="mountains")
        rejected_without_change(viewer, "setWater", enabled=True, level=1000000)
        rejected_without_change(viewer, "setWater", enabled=True, level="nan")
        rejected_overflow(viewer)
        evidence["runtime"].append("invalid preset and non-finite/out-of-range water levels rejected atomically")

        viewer.command("setTerrainPreset", preset="river")
        camera = {"x": -80, "y": 65, "z": -100, "yaw": .65, "pitch": -.48}
        viewer.command("setCamera", **camera)
        camera = viewer.command("getState")["camera"]
        for enabled in (False, True):
            viewer.command("setWater", enabled=enabled, level=1.25)
            state = rendered_state(viewer)
            assert state["water"] == {"enabled": enabled, "level": 1.25}, state
            viewer.command("resize", width=840 if enabled else 920, height=480)
            state = rendered_state(viewer)
            assert state["water"] == {"enabled": enabled, "level": 1.25}, state
            assert state["terrainPreset"] == "river" and state["camera"] == camera, state
        for season, hour in (("winter", 0), ("grow", 9), ("harvest", 15)):
            viewer.command("setSeason", season=season)
            viewer.command("setTime", hour=hour)
            state = rendered_state(viewer)
            assert state["season"] == season and state["timeOfDay"] == hour, state
            assert state["water"] == {"enabled": True, "level": 1.25} and state["terrainPreset"] == "river", state
        viewer.command("setTerrainPreset", preset="coast")
        state = rendered_state(viewer)
        assert state["water"] == {"enabled": True, "level": 0}, state
        evidence["runtime"].append("water overrides survived resize/season/time; preset change restored defaults")
        viewer.command("replaceModelInstances", instances=[reflection_instance(root)])
        state = rendered_state(viewer)
        assert [{key: item[key] for key in ("id", "shaderProfile", "scale")} for item in state["modelInstances"]] == [
            {"id": "shore-pylon", "shaderProfile": "infrastructure", "scale": 1}], state
        evidence["runtime"].append("native pylon rendered with water enabled; reflected appearance requires capture review")
        print("PASS: terrain heights, water API, rejected commands, resize and season/time state", flush=True)
    finally:
        viewer.close()

    # Exercise startup override ordering separately from runtime commands.
    for label, preset, enabled, flags in (
            ("startup", "river", True, ("--terrain", "river", "--water", "--water-level", "1.25")),
            ("startup-disabled", "coast", False, ("--terrain", "coast", "--water-level", "1.25", "--no-water"))):
        startup_output = output / label
        startup_output.mkdir()
        viewer = WaterViewer(executable, root, startup_output, flags)
        try:
            state = rendered_state(viewer)
            assert state["terrainPreset"] == preset and state["water"] == {"enabled": enabled, "level": 1.25}, state
            viewer.command("resize", width=800, height=450)
            state = rendered_state(viewer)
            assert state["terrainPreset"] == preset and state["water"] == {"enabled": enabled, "level": 1.25}, state
            evidence["runtime"].append(f"{label} preset/water/level override survived native device recreation")
        finally:
            viewer.close()

    captures = []
    views = (("flat", "flat", "harvest", 9), ("river", "river", "harvest", 9),
             ("coast", "coast", "harvest", 9), ("coast-night", "coast", "harvest", 0),
             ("river-winter", "river", "winter", 9),
             ("coast-pylon-reflection", "coast", "harvest", 9))
    for label, preset, season, hour in views:
        camera = {"x": -90, "y": 65, "z": -120, "yaw": .6, "pitch": -.43}
        commands = [{"command": "setSeason", "season": season},
                    {"command": "setTime", "hour": hour}]
        if label == "coast-pylon-reflection":
            camera = {"x": 55, "y": 14, "z": -45, "yaw": math.atan2(-78, 45), "pitch": -.13}
            instance = reflection_instance(root)
            commands.append({"command": "replaceModelInstances", "instances": [instance]})
            evidence["reflection_fixture"] = {"instance": instance, "camera": camera,
                                               "review": "Check real pylon above the bank and inverted silhouette on water"}
        commands.append({"command": "setCamera", **camera})
        startup = output / (label + ".jsonl")
        startup.write_text("".join(json.dumps({"id": index + 1, **command}) + "\n"
                                   for index, command in enumerate(commands)), encoding="utf-8")
        capture = output / (label + ".png")
        result = subprocess.run(
            [str(executable), "--game-root", str(root), "--hidden", "--frames", str(args.capture_frames),
             "--terrain", preset, "--width", "1000", "--height", "650", "--camera-mode", "Off",
             "--startup", str(startup), "--capture-frame", str(capture)],
            cwd=root, capture_output=True, text=True, encoding="utf-8", timeout=240,
            creationflags=subprocess.CREATE_NO_WINDOW)
        (output / (label + ".log")).write_text(result.stdout + result.stderr, encoding="utf-8")
        assert result.returncode == 0, (label, result.returncode, result.stderr[-3000:])
        assert capture.is_file() and capture.stat().st_size > 1000, capture
        captures.append({"label": label, "path": str(capture), "frames": args.capture_frames,
                         "sha256": hashlib.sha256(capture.read_bytes()).hexdigest()})
        print(f"Captured {capture}", flush=True)
    after_hashes = protected_hashes(root)
    assert after_hashes == before_hashes, "Native water resources changed during test"
    evidence.update(status="passed", captures=captures, protected_assets=after_hashes)
    (output / "results.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
    print("PASS: hidden water captures complete; inspect native water, shoreline and reflection appearance", flush=True)


if __name__ == "__main__":
    main()
