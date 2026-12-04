"""Exercise native infrastructure shader profiles without desktop input.

Uses real installed NMF/MTL assets read-only, generated surface strips, the existing
IPC test client, and settled C3D captures. Captures still require human review;
successful frames do not prove visual parity with the game.
"""
import argparse
import copy
import hashlib
import json
from pathlib import Path
import queue
import re
import subprocess
import threading

from season_hidden_smoke import Viewer
from shadow_hidden_smoke import rendered_state


class ProfileViewer(Viewer):
    """Reuse Viewer IPC, hidden-window assertions and cleanup with model startup."""
    def __init__(self, executable, root, output, model, material, profile):
        self.diagnostics = []
        self.messages = queue.Queue()
        self.next_id = 0
        self.output = output
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--game-root", str(root), "--hidden",
             "--camera-mode", "Off", "--width", "900", "--height", "500",
             "--model", str(model), "--material", str(material),
             "--model-shader", profile],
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


def assets_at(root):
    names = {
        "bridge_model": "editor/models/roadbridge_primary.nmf",
        "bridge_material": "editor/models/roadbridge_primary.mtl",
        "lamp_model": "paths/lampa.nmf",
        "lamp_material": "paths/lampa.mtl",
        "sleeper_model": "paths/podval_wood_1.nmf",
        "sleeper_material": "paths/railtrack_podval_wood.mtl",
        "road": "paths/road_inside.mtl",
        "ballast": "paths/railroad_gravel.mtl",
        "rail": "paths/railtrack.mtl",
        "ribbon": "paths/railroad_podvaly.mtl",
        "rail_wire": "paths/rail_wires.mtl",
        "wire": "paths/road_wires.mtl",
    }
    return {key: (root / "media_soviet" / relative).resolve(strict=True)
            for key, relative in names.items()}


def asset_hashes(root, assets):
    paths = set(assets.values())
    for path in tuple(paths):
        if path.suffix.lower() != ".mtl":
            continue
        for line in path.read_text(encoding="utf-8-sig").splitlines():
            match = re.match(r'^\s*(\$TEXTURE(?:_NOMIP)?(?:_MTL)?|\$TEXTURECUBE)\s+\d+\s+(.+?)\s*$', line)
            if not match:
                continue
            token, filename = match.groups()
            target = Path(filename.strip('"'))
            if not target.is_absolute():
                target = (path.parent if token.endswith("_MTL") else root / "media_soviet") / target
            paths.add(target.resolve(strict=True))
    return {str(path): hashlib.sha256(path.read_bytes()).hexdigest() for path in sorted(paths)}


def strip(name, profile, material, x0, z0, width, length, y):
    vertices = []
    for x, z, u, v in ((x0, z0, 0, 0), (x0 + width, z0, 1, 0),
                       (x0 + width, z0 + length, 1, 4), (x0, z0 + length, 0, 4)):
        vertices.append({"x": x, "y": y, "z": z, "u": u, "v": v,
                         "tangentX": 1, "tangentZ": 0})
    return {"id": name, "shaderProfile": profile, "material": str(material),
            "vertices": vertices, "indices": [0, 2, 1, 0, 3, 2]}


def fixture(assets, ground):
    # Separate strips make each native surface profile visible in the capture;
    # this is a renderer fixture, not a substitute rail/bridge geometry builder.
    layers = [strip("ground-road", "road", assets["road"], -18, -9, 5, 24, ground + .03),
              strip("bridge-deck", "bridgeDeck", assets["road"], -10, -9, 5, 24, ground + 3),
              strip("ballast", "railBallast", assets["ballast"], -2, -9, 4, 24, ground + .03),
              strip("rail-profile", "railTrack", assets["rail"], 5, -9, 1, 24, ground + .15),
              strip("rail-ribbon", "railRibbon", assets["ribbon"], 8, -9, 3, 24, ground + .05),
              strip("rail-wire", "railWire", assets["rail_wire"], 14, -9, .2, 24, ground + 7),
              strip("road-wire", "wire", assets["wire"], 17, -9, .2, 24, ground + 7)]
    instances = [
        {"id": "generic-lamp", "model": str(assets["lamp_model"]),
         "material": str(assets["lamp_material"]), "shaderProfile": "generic",
         "position": {"x": -19, "y": ground, "z": 3}},
        {"id": "bridge-structure", "model": str(assets["bridge_model"]),
         "material": str(assets["bridge_material"]), "shaderProfile": "infrastructure",
         "position": {"x": -7.5, "y": ground + 3, "z": 3}},
        {"id": "bridge-mirrored", "model": str(assets["bridge_model"]),
         "material": str(assets["bridge_material"]), "shaderProfile": "infrastructure",
         "position": {"x": -7.5, "y": ground + 3, "z": 12}, "mirrorX": True},
    ]
    for index in range(7):
        instances.append({"id": f"sleeper-{index}", "model": str(assets["sleeper_model"]),
                          "material": str(assets["sleeper_material"]), "shaderProfile": "sleeper",
                          "position": {"x": 0, "y": ground + .08, "z": -5 + index * 1.5}})
    return layers, instances


def scene_signature(state):
    return {key: state[key] for key in
            ("model", "modelShaderProfile", "surfaceLayers", "modelInstances", "road", "camera")}


def rejected_without_change(viewer, command, **fields):
    before = scene_signature(viewer.command("getState"))
    response = viewer.command(command, expected=False, **fields)
    assert response.get("error"), response
    assert scene_signature(rendered_state(viewer)) == before, response


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--road", type=Path, help="Optional installed or isolated road compatibility fixture")
    parser.add_argument("--capture-frames", type=int, default=360)
    args = parser.parse_args()
    root = args.game_root.resolve(strict=True)
    executable = args.viewer.resolve(strict=True)
    output = args.output.resolve()
    development_root = Path(__file__).resolve().parents[4]
    assert output.is_relative_to(development_root / "WorldOverhaul_build"), "Use a development build-output directory"
    assert args.capture_frames >= 120, "Allow native texture streaming and HDR to settle"
    output.mkdir(parents=True, exist_ok=False)
    assets = assets_at(root)
    protected_before = asset_hashes(root, assets)
    evidence = {"status": "incomplete", "runtime": [], "visual_review": "pending"}
    viewer = ProfileViewer(executable, root, output, assets["bridge_model"],
                           assets["bridge_material"], "infrastructure")
    try:
        initial = rendered_state(viewer)
        assert initial["modelShaderProfile"] == "infrastructure", initial
        assert initial["cameraMode"].lower() == "off", initial
        ground = initial["groundElevation"]
        evidence["runtime"].append("infrastructure startup profile rendered")

        for profile, name in (("generic", "lamp"), ("infrastructure", "bridge"), ("sleeper", "sleeper")):
            viewer.command("loadModel", model=str(assets[name + "_model"]),
                           material=str(assets[name + "_material"]), shaderProfile=profile)
            state = rendered_state(viewer)
            assert state["modelShaderProfile"] == profile, state
        rejected_without_change(viewer, "loadModel", model=str(assets["bridge_model"]),
                                material=str(assets["bridge_material"]), shaderProfile="not-a-profile")
        rejected_without_change(viewer, "loadModel", model=str(output / "absent.nmf"),
                                material=str(assets["bridge_material"]), shaderProfile="infrastructure")
        evidence["runtime"].append("all standalone profiles rendered; invalid profile/asset preserved scene")

        if args.road:
            road = args.road.resolve(strict=True)
            viewer.command("clearModel")
            viewer.command("loadRoad", definition=str(road), era="mid", length=60)
            state = rendered_state(viewer)
            assert state["surfaceLayers"] and all(layer["shaderProfile"] == "road" for layer in state["surfaceLayers"]), state
            viewer.command("clearRoad")
            evidence["runtime"].append("existing road loader retained road profile defaults")

        viewer.command("clearModel")
        layers, instances = fixture(assets, ground)
        viewer.command("replaceSurfaceLayers", layers=layers)
        viewer.command("replaceModelInstances", instances=instances)
        camera = {"x": 0, "y": ground + 34, "z": -29, "yaw": 0, "pitch": -.72}
        viewer.command("setCamera", **camera)
        baseline = rendered_state(viewer)
        assert baseline["surfaceLayers"] == [{"id": layer["id"], "shaderProfile": layer["shaderProfile"]} for layer in layers]
        assert [{key: item[key] for key in ("id", "shaderProfile", "scale")} for item in baseline["modelInstances"]] == [
            {"id": item["id"], "shaderProfile": item["shaderProfile"], "scale": 1} for item in instances]

        invalid = copy.deepcopy(layers)
        invalid[0]["shaderProfile"] = "not-a-profile"
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(layers)
        invalid[0]["indices"] = [0, 1, 99]
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(layers)
        invalid[0]["indices"] = [0, 1, 1.5]
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(layers)
        invalid[0]["indices"] = [0, 1]
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(layers)
        invalid[0]["material"] = str(output / "absent.mtl")
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(layers)
        invalid[1]["id"] = invalid[0]["id"]
        rejected_without_change(viewer, "replaceSurfaceLayers", layers=invalid)
        invalid = copy.deepcopy(instances)
        invalid[0]["shaderProfile"] = "not-a-profile"
        rejected_without_change(viewer, "replaceModelInstances", instances=invalid)
        invalid = copy.deepcopy(instances)
        invalid[-1]["model"] = str(output / "absent.nmf")
        rejected_without_change(viewer, "replaceModelInstances", instances=invalid)
        invalid = copy.deepcopy(instances)
        invalid[-1]["mirrorX"] = True
        rejected_without_change(viewer, "replaceModelInstances", instances=invalid)
        evidence["runtime"].append("mixed profiles rendered; malformed surfaces/models rejected atomically")

        for shadows in (False, True):
            viewer.command("setEnvironment", shadows=shadows)
            for season in ("winter", "grow", "harvest"):
                viewer.command("setSeason", season=season)
                state = rendered_state(viewer)
                assert state["season"] == season and state["environment"]["shadows"] is shadows, state
                assert scene_signature(state) == scene_signature(baseline), state
            viewer.command("resize", width=840 if shadows else 920, height=480)
            state = rendered_state(viewer)
            assert scene_signature(state) == scene_signature(baseline), state
            assert state["environment"]["shadows"] is shadows, state
        for hour in (0, 9):
            viewer.command("setTime", hour=hour)
            state = rendered_state(viewer)
            assert state["timeOfDay"] == hour and scene_signature(state) == scene_signature(baseline), state
        evidence["runtime"].append("profiles survived winter/mirrors/shadow toggles, resize and day/night")
        evidence.update(groundElevation=ground, camera=camera)
        print("PASS: shader profile startup, mutation, rejection, season/shadow/time and resize checks", flush=True)
    finally:
        viewer.close()

    captures = []
    for label, season, shadows, hour in (("day", "harvest", True, 9),
                                         ("day-no-shadows", "harvest", False, 9),
                                         ("winter", "winter", True, 9),
                                         ("night", "harvest", True, 0)):
        commands = [{"command": "clearModel"},
                    {"command": "replaceSurfaceLayers", "layers": layers},
                    {"command": "replaceModelInstances", "instances": instances},
                    {"command": "setEnvironment", "shadows": shadows},
                    {"command": "setTime", "hour": hour},
                    {"command": "setSeason", "season": season},
                    {"command": "setCamera", **camera}]
        startup = output / (label + ".jsonl")
        startup.write_text("".join(json.dumps({"id": index + 1, **command}) + "\n"
                                   for index, command in enumerate(commands)), encoding="utf-8")
        capture = output / (label + ".png")
        result = subprocess.run(
            [str(executable), "--game-root", str(root), "--hidden", "--frames", str(args.capture_frames),
             "--width", "1000", "--height", "650", "--camera-mode", "Off",
             "--model", str(assets["sleeper_model"]), "--material", str(assets["sleeper_material"]),
             "--model-shader", "sleeper", "--startup", str(startup), "--capture-frame", str(capture)],
            cwd=root, capture_output=True, text=True, encoding="utf-8", timeout=240,
            creationflags=subprocess.CREATE_NO_WINDOW)
        (output / (label + ".log")).write_text(result.stdout + result.stderr, encoding="utf-8")
        assert result.returncode == 0, (label, result.returncode, result.stderr[-3000:])
        assert capture.is_file() and capture.stat().st_size > 1000, capture
        captures.append({"label": label, "path": str(capture), "frames": args.capture_frames,
                         "sha256": hashlib.sha256(capture.read_bytes()).hexdigest()})
        print(f"Captured {capture}", flush=True)
    protected_after = asset_hashes(root, assets)
    assert protected_after == protected_before, "A source asset changed during the test"
    evidence.update(status="passed", protected_assets=protected_after, captures=captures)
    (output / "results.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
    print("PASS: hidden native frames/captures and protected source asset hashes; visual review remains", flush=True)


if __name__ == "__main__":
    main()
