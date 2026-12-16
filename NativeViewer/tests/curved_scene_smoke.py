"""Render and exercise tangent-aligned curved road and electrified rail arcs."""

import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid
from xml.etree import ElementTree

from mixed_scene_smoke import HiddenViewer, WIDTH, HEIGHT, look_at, mapped_frame


SCENE = Path(__file__).with_name("curved_scene.xml")
CURVE_DEGREES = 65.0
LENGTH = 140.0
RADIUS = LENGTH / math.radians(CURVE_DEGREES)


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="curved-scene-", dir=output))
    print(f"Curved-scene evidence {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    scene = SCENE.resolve(strict=True)
    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--scene", str(scene),
                         "--camera-mode", "Off", "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    shared_name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        state = viewer.state()
        assert state["hidden"] and Path(state["scene"]["file"]).samefile(scene), state["scene"]
        assert state["scene"]["roads"] == 2 and state["scene"]["railways"] == 2, state["scene"]
        assert state["scene"]["signals"] == 1 and state["scene"]["vehicles"] == 2, state["scene"]
        assert {vehicle["id"] for vehicle in state["traffic"]} == {"road_kmz", "rail_br80"}, state["traffic"]
        routes = state["motionRoutes"]
        fps = state["playback"]["fps"]
        road = next(route for route in routes if route["id"] == "road_in:road_lane_1_ab")
        rail = next(route for route in routes if route["id"] == "rail_in:rail_track_0")

        def endpoint_gap(a, b):
            return math.dist((a["x"], a["y"], a["z"]), (b["x"], b["y"], b["z"]))

        def verify_sleepers(scene_state):
            sleepers = [item["position"] for item in scene_state["modelInstances"]
                        if ":rail_sleeper_" in item["id"]]
            assert len(sleepers) > 10
            # The concrete profile has a pitch of 83 cm, also across the join.
            gaps = [endpoint_gap(a, b) for a, b in zip(sleepers, sleepers[1:])]
            assert all(abs(gap - .83) < .001 for gap in gaps), (min(gaps), max(gaps))
            return sleepers

        verify_sleepers(state)
        road_next = next(route for route in routes if route["id"] == "road_out:road_lane_1_ab")
        rail_next = next(route for route in routes if route["id"] == "rail_out:rail_track_0")
        assert endpoint_gap(road["end"], road_next["start"]) < .001, (road, road_next)
        assert endpoint_gap(rail["end"], rail_next["start"]) < .001, (rail, rail_next)
        masts = [item["position"] for item in state["modelInstances"] if ":rail_mast_" in item["id"]]
        assert len(masts) > 4
        assert all(endpoint_gap(a, b) > .01 for i, a in enumerate(masts) for b in masts[:i])
        post = next(item for item in state["modelInstances"] if item["id"] == "rail_in:curve_signal")
        assert math.isclose(post["rotation"]["y"], math.pi + 22 / RADIUS, abs_tol=.0001)

        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=shared_name) as shared:
            command("setFrameStream", name=shared_name, width=WIDTH, height=HEIGHT)

            def sample(seconds):
                command("seek", frame=round(seconds * fps))
                sampled = viewer.state()
                # Steam particles advance when a frame is drawn, including a
                # repeated seek at the same playback time.
                for vehicle in sampled["traffic"]:
                    vehicle["effects"].pop("particleTicks", None)
                return {item["id"]: item for item in sampled["traffic"]}

            def capture(label, position, target):
                look_at(viewer, position, target)
                for _ in range(3):
                    reply = command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / f"{label}.png")
                sampled = viewer.state()
                (work / f"{label}.json").write_text(json.dumps(sampled, indent=2), encoding="utf-8")
                return sampled

            start = sample(0)
            moving = sample(11)
            capture("01-s-curve-overview", (186, 175, 66), (19, 10, 66))
            capture("02-road-curve", (-5, 21, 17), (-18, 11, -7))
            capture("03-electrified-rail-signal", (42, 18, 3), (24, 12, 21))
            capture("04-both-vehicles-on-the-arc", (12, 52, 48), (2, 10, -16))
            rewind = sample(0)
            assert rewind == start, "Seeking back to frame zero did not reproduce the initial state"
            for vehicle_id in ("road_kmz", "rail_br80"):
                before, after = start[vehicle_id], moving[vehicle_id]
                travelled = after["distance"] - before["distance"]
                assert travelled > 20, (vehicle_id, travelled, before, after)
                p0, p1 = before["position"], after["position"]
                # The truck travels 2.3 m inside the centreline. At frame zero
                # each model's rear is on the endpoint, its origin further in.
                radius = RADIUS - (2.3 if vehicle_id == "road_kmz" else 0)
                start_yaw = -math.radians(CURVE_DEGREES / 2) + before["distance"] / radius
                dx = p1["x"] - p0["x"]
                dz = p1["z"] - p0["z"]
                lateral = dx * math.cos(start_yaw) - dz * math.sin(start_yaw)
                expected = radius * (1 - math.cos(travelled / radius))
                assert lateral > 1, (vehicle_id, lateral, travelled)
                assert math.isclose(lateral, expected, abs_tol=.01), (vehicle_id, lateral, expected, travelled)

            stopped = sample(30)
            train = stopped["rail_br80"]
            assert train["waitingFor"] == "curve_signal", train
            assert train["speedKmh"] == 0, train
            assert abs(train["distance"] + train["front"] - (LENGTH / 2 + 22 - 2)) < .01, train
            capture("05-br80-at-red-signal", (38, 17, 9), (21, 12, 17))
            assert sample(30) == stopped, "Paused red-signal playback was not stable"

            green_scene = work / "curved_scene_green.xml"
            tree = ElementTree.parse(scene)
            tree.getroot().find("infrastructure/signal").set("aspect", "green")
            tree.write(green_scene, encoding="utf-8", xml_declaration=True)
            command("loadScene", file=str(green_scene))
            passed = sample(45)
            assert passed["rail_br80"]["waitingFor"] != "curve_signal", passed["rail_br80"]
            assert passed["rail_br80"]["position"]["z"] > 150, passed["rail_br80"]
            capture("06-br80-past-green-signal", (43, 22, 170), (45, 10, 192))
            assert sample(0)["rail_br80"]["position"] != passed["rail_br80"]["position"]
            # Reverse approach, with an independent stopping station on the second arc.
            reverse_scene = work / "curved_scene_reverse.xml"
            tree.find("infrastructure/signal").attrib.update(railway="rail_out", reverse="true",
                                                              station="-33", aspect="red")
            for vehicle in tree.findall("vehicles/vehicle"):
                name = vehicle.get("from").split("_")[0]
                vehicle.set("from", name + "_out")
                vehicle.set("to", name + "_in")
            tree.write(reverse_scene, encoding="utf-8", xml_declaration=True)
            command("loadScene", file=str(reverse_scene))
            reverse = sample(50)
            train = reverse["rail_br80"]
            assert train["waitingFor"] == "curve_signal" and train["speedKmh"] == 0
            assert abs(train["distance"] + train["front"] - (LENGTH / 2 + 33 - 2)) < .01, train
            assert reverse["road_kmz"]["position"]["z"] < -50
            capture("07-reverse-stop", (30, 18, 106), (55, 12, 105))

            # Dense sampling on a rotated bend, followed by a straight with a
            # different length. The 0.5 m sample step must not shift sleepers.
            tight_scene = work / "curved_scene_tight.xml"
            tight = ElementTree.Element("scene")
            ElementTree.SubElement(tight, "world")
            network = ElementTree.SubElement(tight, "infrastructure")
            for kind in ("road", "railway"):
                definition = tree.find("infrastructure/" + kind).get("definition")
                ElementTree.SubElement(network, kind, id=kind, definition=definition,
                                       length="60", yaw="45", curve="120", z="0" if kind == "road" else "-54")
                ElementTree.SubElement(network, kind, id=kind + "_exit", definition=definition,
                                       length="43", after=kind)
            ElementTree.ElementTree(tight).write(tight_scene, encoding="utf-8", xml_declaration=True)
            command("loadScene", file=str(tight_scene))
            rotated = capture("08-tight-bend", (32, 111, -71), (32, 10, -37))
            sleepers = verify_sleepers(rotated)
            paths = {route["id"]: route for route in rotated["motionRoutes"]}
            for kind, lane in (("railway", "rail_track_0"), ("road", "road_lane_1_ab")):
                a, b = paths[kind + ":" + lane], paths[kind + "_exit:" + lane]
                assert endpoint_gap(a["end"], b["start"]) < .001
            first = paths["railway:rail_track_0"]["start"]
            assert abs(math.hypot(first["x"] - sleepers[0]["x"], first["z"] - sleepers[0]["z"]) - .83) < .001
            command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS S-bends, rotated curve to straight, sleeper spacing, both directions, red and green signals, seek and replay.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
