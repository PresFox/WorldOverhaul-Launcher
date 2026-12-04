"""Hidden native divider passage acceptance using an isolated content snapshot.

Creates draft text only in the requested evidence directory. Installed assets,
catalogues and definitions are never written; only this test's helper is closed.
"""
import argparse
import json
import math
from pathlib import Path
import re

from road_users_hidden_smoke import HiddenViewer, capture, hashes, same_view
from road_crossings_hidden_smoke import bounds


STATIONS = (-200 / 6, 200 / 6)
HALF_WIDTH = 3.0
PASSAGE_HALF_LENGTH = .5
CLEARANCE = .15


def passage_layers(state):
    return [p for p in state["surfaceLayers"] if p["id"].startswith("road_divider_passage_")]


def content_objects(state):
    return [p for p in state["modelInstances"] if p["id"].startswith("road_object_")]


def kind(actor):
    path = actor["model"].replace("\\", "/").lower()
    if "/tree_holes/" in path:
        return "tree_hole"
    if "/barriers/" in path:
        return "barrier"
    if "/lights/" in path:
        return "light"
    raise AssertionError(("Unexpected fixture accessory", actor))


def footprint(actor):
    p = actor["position"]
    if kind(actor) == "light":
        # Only the supporting base blocks the walk, not the overhead arm.
        return p["x"] - .3, p["x"] + .3, p["z"] - .3, p["z"] + .3
    return bounds(actor)


def blocks_passage(actor):
    x0, x1, z0, z1 = footprint(actor)
    return any(x0 < HALF_WIDTH + CLEARANCE and x1 + CLEARANCE > -HALF_WIDTH and
               z0 < station + PASSAGE_HALF_LENGTH + CLEARANCE and
               z1 + CLEARANCE > station - PASSAGE_HALF_LENGTH for station in STATIONS)


def placement_key(actor):
    return (kind(actor), *(round(actor["position"][a], 3) for a in ("x", "z")),
            round(actor["rotation"]["y"], 3))


def fixture_layout(crossing):
    def lane(width, supports, surface, direction="BOTH", objects="", divider=False):
        return (f"{'$LANE_SPECIAL_DIVIDER' if divider else '$LANE'}\n$WIDTH {width}\n"
                f"$DIRECTION {direction}\n$SURFACE {surface}\n$SUPPORTS {supports}\n"
                f"$CROSSING {crossing}\n{objects}$LANE_ADD\n")

    # The two long spacings deliberately put a tree/hole and lamp exactly on
    # each crossing. The first row also leaves a far-end item to prove that
    # exclusion is local. Five-metre barriers straddle crossings despite their
    # origins lying outside the crossing band; origin-only checks must fail.
    objects = ("$MESH\n$POSITION LEFT\n$OFFSET 0.5\n$BARRIER_MODEL jersey_barrier_6\n"
               "$DISTANCE 5\n$ROTATION 0\n$MESH_ADD\n")
    for spacing in ("133.333333", "266.666667"):
        objects += ("$TREE\n$POSITION CENTER\n$OFFSET 0\n$TREE_TYPE afghan_leaved1a\n"
                    "$TREE_HOLE_MODEL tree_hole_native_5\n"
                    f"$DISTANCE {spacing}\n$SIZE 1\n$GROWTH 0\n$TREE_ADD\n")
        objects += ("$LIGHTS\n$POSITION RIGHT\n$OFFSET 0.4\n$LIGHT_MODEL side_1\n"
                    f"$DISTANCE {spacing}\n$LIGHTS_ADD\n")
    return ("$ROAD_LAYOUT_START\n" +
            lane(1.8, "PEDESTRIANS", "sidewalk_lane_alt_hex_18") +
            lane(4.6, "ROAD_VEHICLES", "asphalt_lane_2", "B_TO_A") +
            lane(6, "NONE", "grass_shoulder_11", "NONE", objects, True) +
            lane(4.6, "ROAD_VEHICLES", "asphalt_lane_2", "A_TO_B") +
            lane(1.8, "PEDESTRIANS", "sidewalk_lane_alt_hex_18") +
            "$ROAD_LAYOUT_END")


def check_pairing(state):
    holes = [p for p in content_objects(state) if kind(p) == "tree_hole"]
    trees = state["roadTrees"]
    assert trees and len(trees) == len(holes), (len(trees), len(holes))
    tree_positions = sorted((round(t["position"]["x"], 3), round(t["position"]["z"], 3)) for t in trees)
    hole_positions = sorted((round(t["position"]["x"], 3), round(t["position"]["z"], 3)) for t in holes)
    assert tree_positions == hole_positions, (tree_positions, hole_positions)


def compare_on_off(on, off):
    assert len(passage_layers(on)) == 2, passage_layers(on)
    assert not passage_layers(off), passage_layers(off)
    assert {p["id"] for p in passage_layers(on)} == {
        "road_divider_passage_0_lane_2", "road_divider_passage_1_lane_2"}
    check_pairing(on)
    check_pairing(off)
    blocked = [actor for actor in content_objects(off) if blocks_passage(actor)]
    assert {kind(p) for p in blocked} == {"tree_hole", "barrier", "light"}, blocked
    assert any(abs(p["position"]["z"] - z) > PASSAGE_HALF_LENGTH + CLEARANCE
               for p in blocked if kind(p) == "barrier" for z in STATIONS
               if abs(p["position"]["z"] - z) < 3), "Need a barrier overlapping with origin outside the walk"
    assert not any(blocks_passage(p) for p in content_objects(on)), "A surviving object blocks the passage"
    kept_keys = {placement_key(p) for p in content_objects(on)}
    safe_keys = {placement_key(p) for p in content_objects(off) if not blocks_passage(p)}
    assert kept_keys == safe_keys, (kept_keys - safe_keys, safe_keys - kept_keys)
    assert all(any(kind(p) == category for p in content_objects(on))
               for category in ("tree_hole", "barrier", "light")), "Distant objects were unnecessarily removed"
    return {"on_objects": len(content_objects(on)), "off_objects": len(content_objects(off)),
            "removed": [{"kind": kind(p), "position": p["position"], "bounds": footprint(p)} for p in blocked],
            "on_trees": on["roadTreeCount"], "off_trees": off["roadTreeCount"]}


def run(viewer_path, game, content, output):
    output.mkdir(parents=True, exist_ok=True)
    before = hashes(content)
    source = content / "config/infrastructure/roads/custom/road_asphaltside_test_white/road_asphaltside_test_white.ini"
    original = source.read_text(encoding="utf-8-sig")
    drafts = {}
    for key, crossing in (("on", "PEDESTRIANS"), ("off", "NONE")):
        draft = output / (key + ".ini")
        text, count = re.subn(r"\$ROAD_LAYOUT_START\b.*?\$ROAD_LAYOUT_END\b", fixture_layout(crossing), original, flags=re.S)
        assert count == 1
        draft.write_text(text, encoding="utf-8")
        drafts[key] = draft
    receipt = {"viewer": str(viewer_path), "source": str(source), "states": {}, "comparisons": {}, "captures": []}
    viewer = None
    try:
        viewer = HiddenViewer(viewer_path, game, content, "--camera-mode", "CenterOrbit")
        assert viewer.state()["hidden"]

        def load(key, era="mid", preserve=True):
            viewer.command("loadRoad", definition=str(drafts[key]), sourceDefinition=str(source), era=era,
                           length=200, preserveView=preserve)
            return viewer.state()

        load("off", preserve=False)
        viewer.command("setTime", hour=12)
        viewer.command("setSeason", season="grow")
        viewer.command("setPreviewFog", enabled=True)
        previous = viewer.state()
        for era in ("old", "mid", "late"):
            off = load("off", era)
            same_view(previous, off)
            on = load("on", era)
            same_view(off, on)
            receipt["comparisons"][era] = compare_on_off(on, off)
            receipt["states"][era + "_off"] = off
            receipt["states"][era + "_on"] = on
            viewer.command("setSeason", season="winter")
            winter = viewer.state()
            assert [placement_key(p) for p in content_objects(on)] == [placement_key(p) for p in content_objects(winter)]
            assert winter["roadTrees"] == on["roadTrees"]
            assert len(passage_layers(winter)) == 2
            viewer.command("setSeason", season="grow")
            previous = viewer.state()
        viewer.command("resize", width=1280, height=720)
        resized = viewer.state()
        same_view(previous, resized)
        assert resized["roadTrees"] == previous["roadTrees"]
        assert [placement_key(p) for p in content_objects(resized)] == [placement_key(p) for p in content_objects(previous)]
        assert len(passage_layers(resized)) == 2
        receipt["states"]["resized"] = resized
        restored = load("off", "late")
        same_view(resized, restored)
        compare_on_off(resized, restored)
        viewer.close()
        viewer = None
        settings = [{"command": "setTime", "hour": 12}, {"command": "setSeason", "season": "grow"}]
        load_command = {"command": "loadRoad", "definition": str(drafts["on"]), "sourceDefinition": str(source), "era": "mid", "length": 200}
        top = {"command": "setCamera", "x": 0, "y": 90, "z": 0, "yaw": math.pi / 2, "pitch": -math.pi / 2}
        close = {"command": "setCamera", "x": 0, "y": 32, "z": STATIONS[1], "yaw": math.pi / 2, "pitch": -math.pi / 2}
        for name, command, camera in (("divider_passages_overhead", load_command, top),
                                     ("divider_passage_detail", load_command, close),
                                     ("divider_passages_off", {**load_command, "definition": str(drafts["off"])}, close)):
            receipt["captures"].append(capture(viewer_path, game, content, source, output, name, [command, camera, *settings]))
        receipt["passed"] = True
    finally:
        if viewer:
            viewer.close()
        receipt["content_preserved"] = hashes(content) == before
        (output / "receipt.json").write_text(json.dumps(receipt, indent=2), encoding="utf-8")
    assert receipt["content_preserved"]
    print(json.dumps({key: receipt[key] for key in ("passed", "content_preserved", "comparisons", "captures")}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for name in ("viewer", "game-root", "content-root", "output"):
        parser.add_argument("--" + name, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.content_root.resolve(), args.output.resolve())
