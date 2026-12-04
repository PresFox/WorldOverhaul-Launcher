"""Bounded hidden C3D evidence for the T/yield and X/signal road preview.

All drafts, logs and captures are private outputs. Installed assets are read only.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import subprocess

from road_users_hidden_smoke import HiddenViewer, citizens, same_view


def check_scene(state):
    assert state["roadJunctionScene"] is True
    layers = [x["id"] for x in state["surfaceLayers"]]
    for prefix in ("road_side_t_", "road_side_cross_left_", "road_side_cross_right_",
                   "road_junction_t_", "road_junction_cross_"):
        assert any(x.startswith(prefix) for x in layers), prefix
    models = [x for x in state["modelInstances"] if "road_junction_" in x["id"]]
    assert sum("_priority_" in x["id"] for x in models) == 6
    assert sum("_signal_" in x["id"] for x in models) >= 12
    assert any(x["meshPart"] >= 0 for x in models if "_signal_" in x["id"])
    assert len(citizens(state)) >= 20, len(citizens(state))
    assert sum("_crossing_" in x["id"] and "citizen" in x["id"] for x in state["modelInstances"]) >= 8, "Missing people on zebra crossings"
    assert sum(x["id"].startswith("road_side_t_road_traffic_") and "citizen" not in x["id"] for x in state["modelInstances"]) >= 2, "Missing incoming T traffic"
    return models


def capture(exe, game, content, road, output, name, commands, era="mid"):
    startup, image = output / (name + ".jsonl"), output / (name + ".png")
    startup.write_text("".join(json.dumps({"id": i + 1, **cmd}) + "\n"
                               for i, cmd in enumerate(commands)), encoding="utf-8")
    args = [str(exe), "--hidden", "--game-root", str(game), "--content-root", str(content),
            "--road", str(road), "--road-junctions", "--road-era", era,
            "--camera-mode", "Off", "--camera-start", "top", "--width", "1400", "--height", "700",
            "--frames", "120", "--startup", str(startup), "--capture-frame", str(image)]
    process = subprocess.Popen(args, cwd=exe.parent, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        stdout, stderr = process.communicate(timeout=120)
    except subprocess.TimeoutExpired:
        process.kill()
        process.communicate()
        raise
    (output / (name + ".stdout.txt")).write_bytes(stdout)
    (output / (name + ".stderr.txt")).write_bytes(stderr)
    assert process.returncode == 0 and image.is_file() and image.stat().st_size > 20000, (name, process.returncode)
    return str(image)


def run(exe, game, content, output):
    output.mkdir(parents=True, exist_ok=True)
    road = content / "config/infrastructure/roads/custom/road_asphaltside_test_white/road_asphaltside_test_white.ini"
    original = road.read_bytes()
    widened = output / "widened.ini"
    widened.write_text(original.decode("utf-8-sig").replace("$WIDTH 1.8", "$WIDTH 4.8"), encoding="utf-8")
    load = {"definition": str(road), "era": "mid", "length": 200, "junctionScene": True}
    result = {"states": {}, "captures": [], "helper_sha256": hashlib.sha256(exe.read_bytes()).hexdigest()}
    viewer = HiddenViewer(exe, game, content, "--camera-mode", "Off", "--camera-start", "top")
    try:
        viewer.command("loadRoad", **load)
        viewer.command("setSeason", season="grow")
        initial = viewer.state()
        result["states"]["initial"] = initial
        check_scene(initial)
        print("Initial native T/X, priority/signals and citizens passed", flush=True)
        for era in ("old", "late", "mid"):
            before = viewer.state()
            viewer.command("setRoadEra", era=era)
            after = viewer.state()
            same_view(before, after)
            check_scene(after)
            result["states"][era] = after
        viewer.command("setSeason", season="winter")
        winter = viewer.state()
        assert citizens(winter) != citizens(initial)
        check_scene(winter)
        viewer.command("setSeason", season="grow")
        viewer.command("loadRoad", definition=str(widened), sourceDefinition=str(road), era="mid", length=200, junctionScene=True)
        wide = viewer.state()
        check_scene(wide)
        assert wide["roadSurfaceBounds"]["maximum"]["x"] > initial["roadSurfaceBounds"]["maximum"]["x"]
        initial_positions = {x["id"]: x["position"] for x in initial["modelInstances"] if "_signal_" in x["id"]}
        wide_positions = {x["id"]: x["position"] for x in wide["modelInstances"] if "_signal_" in x["id"]}
        assert initial_positions != wide_positions, "Signal placement did not respond to width change"
        result["states"]["widened"] = wide
        before = viewer.state()
        viewer.command("loadRoad", expected=False, definition=str(output / "missing.ini"), era="mid", length=200, junctionScene=True)
        after = viewer.state()
        for key in ("modelInstances", "surfaceLayers", "roadSurfaceBounds", "camera", "roadJunctionScene"):
            assert before[key] == after[key], key
        viewer.command("resize", width=1280, height=720)
        resized = viewer.state()
        check_scene(resized)
        same_view(before, resized)
        result["states"]["resized"] = resized
        print("Era, season, width rebuild, rejected load and resize passed", flush=True)
    finally:
        viewer.close()
        (output / "runtime-result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    top = lambda z, height: {"command": "setCamera", "x": 0, "y": height, "z": z,
                            "yaw": -math.pi / 2, "pitch": -math.pi / 2}
    grow = {"command": "setSeason", "season": "grow"}
    for name, commands in (
        ("junctions-top", [grow]),
        ("t-close", [grow, top(-200/6, 43)]),
        ("x-close", [grow, top(200/6, 43)]),
        ("x-oblique", [grow, {"command": "setCamera", "x": 26, "y": 26, "z": 9,
                              "yaw": -math.pi/4, "pitch": -.42}]),
        ("widened-top", [{"command": "loadRoad", "definition": str(widened), "sourceDefinition": str(road),
                          "era": "mid", "length": 200, "junctionScene": True}, grow]),
        ("x-winter-night", [{"command": "setSeason", "season": "winter"}, {"command": "setTime", "hour": 23}, top(200/6, 43)])):
        result["captures"].append(capture(exe, game, content, road, output, name, commands))
        print("Captured", name, flush=True)
    assert road.read_bytes() == original
    result["passed"] = True
    (output / "runtime-result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps({"passed": True, "citizens": len(citizens(initial)), "captures": result["captures"]}))


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    for name in ("viewer", "game-root", "content-root", "output"):
        p.add_argument("--" + name, required=True, type=Path)
    a = p.parse_args()
    run(a.viewer.resolve(), a.game_root.resolve(), a.content_root.resolve(), a.output.resolve())
