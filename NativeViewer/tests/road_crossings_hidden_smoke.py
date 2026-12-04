"""Hidden native crossing acceptance. Writes only private draft/evidence files."""
import argparse
import json
import math
from pathlib import Path
import re

from road_users_hidden_smoke import HiddenViewer, capture, hashes, identity_positions, mesh_bounds, same_view


def crossing_people(state):
    return [p for p in state["modelInstances"] if "_crossing_" in p["id"]]


def crossing_layers(state):
    return [p for p in state["surfaceLayers"] if p["id"].startswith("road_crossing_")]


def bounds(actor):
    low, high = mesh_bounds(actor["model"])
    yaw, scale, p = actor["rotation"]["y"], actor["scale"], actor["position"]
    points = []
    for x in (low[0], high[0]):
        for z in (low[2], high[2]):
            px = x * scale * (-1 if actor.get("mirrorX") else 1)
            pz = z * scale
            points.append((p["x"] + math.cos(yaw)*px + math.sin(yaw)*pz,
                           p["z"] - math.sin(yaw)*px + math.cos(yaw)*pz))
    return min(x for x, z in points), max(x for x, z in points), min(z for x, z in points), max(z for x, z in points)


def run(viewer_path, game, content, output):
    output.mkdir(parents=True, exist_ok=True)
    before = hashes(content)
    source = content / "config/infrastructure/roads/custom/road_asphaltside_test_white/road_asphaltside_test_white.ini"
    text = source.read_text(encoding="utf-8-sig")
    drafts = {}
    for key, replacement in (("on", "$CROSSING PEDESTRIANS"), ("off", "$CROSSING NONE"), ("default", "")):
        draft = output / (key + ".ini")
        draft.write_text(re.sub(r"(?m)^\s*\$CROSSING[^\r\n]*", replacement, text), encoding="utf-8")
        drafts[key] = draft
    receipt = {"viewer": str(viewer_path), "source": str(source), "states": {}, "captures": []}
    viewer = None
    try:
        viewer = HiddenViewer(viewer_path, game, content, "--camera-mode", "CenterOrbit")
        assert viewer.state()["hidden"]
        def load(key, preserve=True):
            viewer.command("loadRoad", definition=str(drafts[key]), sourceDefinition=str(source), era="mid", length=200, preserveView=preserve)
            return viewer.state()
        load("on", False)
        viewer.command("setTime", hour=12)
        viewer.command("setSeason", season="grow")
        viewer.command("setPreviewFog", enabled=True)
        on = viewer.state()
        receipt["states"]["on"] = on
        assert len(crossing_layers(on)) == 4, crossing_layers(on)
        assert len(crossing_people(on)) == 4, crossing_people(on)
        stations = (-200/6, 200/6)
        for person in crossing_people(on):
            position = identity_positions(on)[person["id"]]
            assert min(abs(position[2]-z) for z in stations) < .002, position
            assert abs(math.cos(person["rotation"]["y"])) < 1e-4, person
        vehicles = [p for p in on["modelInstances"] if p["shaderProfile"] == "vehicle"]
        assert len(vehicles) >= 4, on["roadUserDiagnostics"]
        for vehicle in vehicles:
            x0, x1, z0, z1 = bounds(vehicle)
            sign = 1 if math.cos(vehicle["rotation"]["y"]) > 0 else -1
            z = (z0+z1)/2
            station = min(stations, key=lambda c: abs(z-c))
            assert (station-(z1 if sign > 0 else z0))*sign > 1, vehicle
            for person in crossing_people(on):
                px0, px1, pz0, pz1 = bounds(person)
                assert not (px0 < x1 and px1 > x0 and pz0 < z1 and pz1 > z0), (vehicle["id"], person["id"])
        off = load("off")
        same_view(on, off)
        assert not crossing_layers(off) and not crossing_people(off)
        receipt["states"]["off"] = off
        default = load("default")
        same_view(on, default)
        assert len(crossing_layers(default)) == 4 and len(crossing_people(default)) == 4
        for era in ("old", "mid", "late"):
            prior = viewer.state()
            viewer.command("setRoadEra", era=era)
            state = viewer.state()
            same_view(prior, state)
            assert len(crossing_people(state)) == 4 and len(crossing_layers(state)) == 4
            viewer.command("setSeason", season="winter")
            winter = viewer.state()
            assert identity_positions(state) == identity_positions(winter)
            receipt["states"][era + "_winter"] = winter
            viewer.command("setSeason", season="grow")
        viewer.close()
        viewer = None
        load_command = {"command": "loadRoad", "definition": str(drafts["on"]), "sourceDefinition": str(source), "era": "mid", "length": 200}
        top = {"command": "setCamera", "x": 0, "y": 85, "z": 0, "yaw": math.pi/2, "pitch": -math.pi/2}
        settings = [{"command": "setTime", "hour": 12}, {"command": "setSeason", "season": "grow"}]
        receipt["captures"].append(capture(viewer_path, game, content, source, output, "crossings_overhead", [load_command, top, *settings]))
        close = {"command": "setCamera", "x": 0, "y": 29, "z": 200/6, "yaw": math.pi/2, "pitch": -math.pi/2}
        receipt["captures"].append(capture(viewer_path, game, content, source, output, "crossing_detail", [load_command, close, *settings]))
        load_command = {**load_command, "definition": str(drafts["off"])}
        receipt["captures"].append(capture(viewer_path, game, content, source, output, "crossings_off", [load_command, top, *settings]))
        receipt["passed"] = True
    finally:
        if viewer:
            viewer.close()
        receipt["content_preserved"] = hashes(content) == before
        (output / "receipt.json").write_text(json.dumps(receipt, indent=2), encoding="utf-8")
    assert receipt["content_preserved"]
    print(json.dumps({"passed": receipt["passed"], "content_preserved": receipt["content_preserved"], "captures": receipt["captures"]}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for key in ("viewer", "game-root", "content-root", "output"):
        parser.add_argument("--" + key, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.content_root.resolve(), args.output.resolve())
