"""Check startup, reload and rollback of a mixed NativeViewer scene. Requires Pillow."""

import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid
from xml.etree import ElementTree

from playback_smoke import changed
from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer
from shadow_hidden_smoke import rendered_state


WIDTH, HEIGHT = 1280, 800
SAMPLE = Path(__file__).with_name("mixed_scene.xml")
COUNTS = dict(roads=1, railways=1, junctions=2, crossings=1, buildings=1)


def look_at(viewer, position, target):
    x, y, z = position
    dx, dy, dz = (tx - px for tx, px in zip(target, position))
    viewer.command("setEditorCamera", x=x, y=y, z=z, yaw=math.atan2(dx, dz),
                   pitch=math.atan2(dy, math.hypot(dx, dz)))


def check_scene(state, path, size, season, time, building_x):
    scene = state["scene"]
    assert state["hidden"] and Path(scene["file"]).samefile(path), scene
    assert scene["size"] == size and scene["season"] == state["season"] == season, scene
    assert math.isclose(scene["timeOfDay"], time, abs_tol=.001), scene
    assert math.isclose(state["timeOfDay"], time, abs_tol=.001), state["timeOfDay"]
    assert {key: scene[key] for key in COUNTS} == COUNTS, scene
    routes = state["motionRoutes"]
    road = next((route for route in routes if route["id"].startswith("road1:")), None)
    rail = next((route for route in routes if route["id"].startswith("rail1:")), None)
    assert road and rail, routes
    assert abs(road["end"]["z"] - road["start"]["z"]) > 100, road
    assert abs(rail["end"]["x"] - rail["start"]["x"]) > 100, rail
    shop = next((model for model in state["modelInstances"] if model["id"].startswith("shop:")
                 and Path(model["model"]).name.lower() == "kiosk_food.nmf"), None)
    assert shop is not None, "Missing the CWC food kiosk model"
    assert math.isclose(shop["position"]["x"], building_x, abs_tol=.01), shop
    assert math.isclose(shop["position"]["z"], 13, abs_tol=.01), shop
    assert math.isclose(math.sin(shop["rotation"]["y"]), -1, abs_tol=.01), shop


def verify_vehicle_routes(viewer, capture, media):
    command = viewer.command
    routes = viewer.state()["motionRoutes"]
    for prefix, definition in (("road1:", "vehicles/covered_kmz_5320/script.ini"),
                               ("rail1:", "dlc3/vehicles/br80/script.ini")):
        route = next(route["id"] for route in routes if route["id"].startswith(prefix))
        started = command("setVehicleMotion", vehicleScript=str(media / definition), route=route,
                          volume=0, speedKmh=18)
        motion = started["vehicleMotion"]
        assert motion["route"] == route, motion
        fps = started["playback"]["fps"]
        command("seek", frame=fps)
        moved = viewer.state()["vehicleMotion"]
        assert math.isclose(moved["distance"] - motion["distance"], 5, abs_tol=.01), moved
        assert moved["bodies"][0]["position"] != motion["bodies"][0]["position"], moved
        position = moved["bodies"][0]["position"]
        x, y, z = (position[axis] for axis in "xyz")
        capture("08-road-motion" if prefix == "road1:" else "09-rail-motion",
                (x - 13, y + 9, z - 11), (x, y + 1.5, z))
        command("clearVehicleMotion")
        assert viewer.state()["vehicleMotion"] is None


def check_long_double_track(viewer, work):
    """Keep enough sleepers to exercise both scene assembly and model publication."""
    scene = ElementTree.parse(SAMPLE)
    root = scene.getroot()
    root.find("world").set("size", "2200")
    root.remove(root.find("buildings"))
    net = root.find("infrastructure")
    road, rail = net.find("road").get("definition"), net.find("railway").get("definition")
    net.clear()
    ElementTree.SubElement(net, "road", id="street", definition=road, x="-50", length="150")
    for label, z in (("north", "2.9"), ("south", "-2.9")):
        ElementTree.SubElement(net, "railway", id=label, definition=rail, length="950", yaw="90", x="-475", z=z)
        ElementTree.SubElement(net, "railway", id=label+"_exit", definition=rail, length="950", after=label)
        ElementTree.SubElement(net, "crossing", id=label+"_cut", road="street", railway=label, closed="true")
    path = work / "double-track.xml"
    scene.write(path, encoding="utf-8", xml_declaration=True)
    viewer.command("loadScene", file=str(path))
    state = viewer.state()
    assert state["scene"]["crossings"] == 1 and state["scene"]["crossingPairs"] == 2
    models = state["modelInstances"]
    assert sum(":rail_sleeper_" in item["id"] for item in models) > 4096
    posts = sorted(item["position"]["z"] for item in models if ":crossing_pole_" in item["id"])
    assert len(posts) == 2 and posts[0] < -2.9 and posts[1] > 2.9, posts


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="mixed-scene-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    original = work / SAMPLE.name
    shutil.copyfile(SAMPLE, original)

    updated = work / "mixed_scene_winter.xml"
    tree = ElementTree.parse(original)
    world = tree.getroot().find("world")
    world.attrib.update(size="720", season="winter", timeOfDay="09:15")
    tree.getroot().find("buildings/building").set("x", "22")
    tree.write(updated, encoding="utf-8", xml_declaration=True)
    malformed = work / "mixed_scene_malformed.xml"
    malformed.write_text('<scene version="1"><world size="900" season="grow" timeOfDay="12:00"/>',
                         encoding="utf-8")

    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--scene", str(original),
                          "--camera-mode", "Off", "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        check_scene(viewer.state(), original, 600, "grow", 14.5, 16)
        check_scene(rendered_state(viewer), original, 600, "grow", 14.5, 16)

        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label, position, target):
                look_at(viewer, position, target)
                for _ in range(3):
                    reply = command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / (label + ".png"))
                state = viewer.state()
                (work / (label + ".json")).write_text(json.dumps(state, indent=2), encoding="utf-8")
                return state, image

            overhead = ((0, 440, 0), (0, 10, 0))
            _, grow_image = capture("01-scene-overhead", *overhead)
            crossing_view = ((29, 25, -24), (5, 10, 4))
            capture("02-crossing-and-kiosk", *crossing_view)
            capture("03-signalized-t-junction", (34, 39, -129), (0, 10, -102))
            capture("04-unsignalized-x-junction", (31, 41, 126), (0, 10, 102))

            command("loadScene", file=str(updated))
            check_scene(rendered_state(viewer), updated, 720, "winter", 9.25, 22)
            _, winter_image = capture("05-winter-overhead", *overhead)
            assert changed(grow_image, winter_image) > WIDTH * HEIGHT / 100, "Reload did not change the frame"
            before, _ = capture("06-winter-crossing-and-kiosk", *crossing_view)

            command("loadScene", expected=False, file=str(malformed))
            after = rendered_state(viewer)
            check_scene(after, updated, 720, "winter", 9.25, 22)
            for key in ("scene", "surfaceLayers", "modelInstances", "motionRoutes", "camera"):
                assert before[key] == after[key], key
            capture("07-after-rejected-reload", *crossing_view)
            verify_vehicle_routes(viewer, capture, root / "media_soviet")
            check_scene(viewer.state(), updated, 720, "winter", 9.25, 22)
            command("setFrameStream", name="")
        check_long_double_track(viewer, work)
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS mixed scene frames, winter reload, rollback, vehicle routes and long double-track crossing.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True, help="Isolated installation with WorldOverhaul")
    parser.add_argument("--output", type=Path, required=True, help="Parent directory for captured evidence")
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
