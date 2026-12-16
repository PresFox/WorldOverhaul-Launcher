"""Exercise concurrent, muted traffic effects in hidden C3D frames."""

import argparse
from contextlib import contextmanager
import json
import mmap
from pathlib import Path
import shutil
import tempfile
import time
import uuid
from xml.etree import ElementTree

from mixed_scene_smoke import HiddenViewer, WIDTH, HEIGHT, look_at, mapped_frame


TRUCK_EVENT = "engine_truck_newer_big_01_engine"
TRAIN_EVENT = "steamlocos_engine_train_steam"


def write_scene(path, suppress_effects=False):
    tree = ElementTree.parse(Path(__file__).with_name("traffic_scene.xml"))
    for vehicle in tree.findall("vehicles/vehicle"):
        vehicle.set("volume", "0")
    tree.find("vehicles/vehicle[@id='turner']").attrib.update(soundRole="off", particles="false")
    tree.find("vehicles/vehicle[@id='train']").set("animation", "false" if suppress_effects else "true")
    tree.find("vehicles/vehicle[@id='following']").set("particles", "false" if suppress_effects else "true")
    tree.write(path, encoding="utf-8", xml_declaration=True)


def actors(state, expected=("turner", "yielding", "lead", "following", "train")):
    result = {entry["id"]: entry for entry in state["traffic"]}
    assert set(result) == set(expected), result.keys()
    for actor in result.values():
        sound = actor["effects"]["sound"]
        if sound["playing"] or sound["queued"]:
            assert sound["muted"], (actor["id"], sound)
    return result


def voice(actor):
    return actor["effects"]["sound"]


def playing(actor, event):
    sound = voice(actor)
    return sound["event"] == event and sound["playing"] and sound["queued"]


@contextmanager
def frames(viewer, work, width, height, expected_ids=None):
    command = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    with mmap.mmap(-1, 64 + width * height * 4, tagname=name) as shared:
        command("setFrameStream", name=name, width=width, height=height)

        def capture(label=None):
            reply = command("captureEditorFrame")
            entries = actors(reply, expected_ids) if expected_ids else actors(reply)
            if label:
                image = mapped_frame(shared, reply, width, height).convert("RGB")
                image.save(work / (label + ".png"))
                (work / (label + ".json")).write_text(json.dumps(reply, indent=2), encoding="utf-8")
            return entries

        try:
            yield capture
        finally:
            command("setFrameStream", name="")


def wait_for_voices(capture, expected):
    deadline = time.monotonic() + 6
    while True:
        entries = capture()
        if all(playing(entries[ident], event) for ident, event in expected.items()):
            return entries
        if time.monotonic() >= deadline:
            raise AssertionError({ident: voice(entries[ident]) for ident in expected})
        time.sleep(.025)


def frame_vehicle(viewer, vehicle):
    x, y, z = (vehicle["position"][axis] for axis in "xyz")
    look_at(viewer, (x + 14, y + 8, z - 11), (x, y + 1.6, z))


def verify_effects(viewer, capture, scene, reduced_scene):
    command = viewer.command
    fps = viewer.state()["playback"]["fps"]

    def seek(seconds):
        command("seek", frame=round(seconds * fps))

    command("pause")
    seek(.5)
    start = capture()
    seek(2)
    frame_vehicle(viewer, actors(viewer.state())["following"])
    moved = capture("01-truck-and-exhaust")
    following = moved["following"]
    assert following["position"] != start["following"]["position"]
    assert following["effects"]["emitters"] == ["vehicle_medium"], following
    assert following["effects"]["particleTicks"] > start["following"]["effects"]["particleTicks"]
    assert not moved["turner"]["effects"].get("emitters") and not voice(moved["turner"])["event"]
    assert "trainsteam_black" in moved["train"]["effects"]["emitters"], moved["train"]
    train_start = start["train"]["effects"]["animation"]
    train_moved = moved["train"]["effects"]["animation"]
    assert Path(train_moved["path"]).name.lower() == "wheels.naf", train_moved
    assert train_start["frameCount"] == train_moved["frameCount"] == 96, train_moved
    assert train_start["frame"] != train_moved["frame"], (train_start, train_moved)
    frame_vehicle(viewer, moved["train"])
    capture("02-train-wheels-and-steam")
    state = actors(viewer.state())
    assert state["following"]["effects"] == following["effects"]
    assert state["train"]["effects"] == moved["train"]["effects"]

    seek(.5)
    command("play", realtime=True)
    expected = dict(following=TRUCK_EVENT, lead=TRUCK_EVENT, train=TRAIN_EVENT)
    live = wait_for_voices(capture, expected)
    assert voice(live["following"])["position"] != voice(live["lead"])["position"]
    command("pause")
    paused = capture("03-paused-traffic")
    assert all(not voice(actor)["playing"] for actor in paused.values()), paused
    command("setVehicleSound", expected=False, vehicle="unknown", soundRole="off")
    command("setVehicleSound", expected=False, vehicle="following", soundRole="not-a-role")
    assert voice(actors(viewer.state())["following"])["event"] == TRUCK_EVENT

    command("setVehicleSound", vehicle="following", soundRole="off", volume=0)
    seek(.5)
    command("play", realtime=True)
    still_playing = {ident: event for ident, event in expected.items() if ident != "following"}
    off = wait_for_voices(capture, still_playing)
    follower = voice(off["following"])
    assert not follower["event"] and not follower["queued"] and not follower["playing"], follower
    command("setVehicleSound", vehicle="following", soundRole="auto", volume=0)
    wait_for_voices(capture, expected)
    command("pause")

    seek(6)
    capture()
    seek(2)
    rewind = capture()
    assert rewind["following"]["position"] == following["position"]
    assert rewind["following"]["effects"]["particleTicks"] == following["effects"]["particleTicks"]
    assert rewind["train"]["effects"]["animation"] == train_moved

    command("setVehicleSound", vehicle="following", soundRole="off", volume=0)
    command("loadScene", file=str(reduced_scene))
    command("pause")
    seek(2)
    reduced = capture("04-reloaded-effect-overrides")
    assert reduced["following"]["position"] == following["position"]
    assert not reduced["following"]["effects"].get("emitters"), reduced["following"]
    assert reduced["lead"]["effects"]["emitters"] == ["vehicle_medium"], reduced["lead"]
    assert not reduced["train"]["effects"].get("animation"), reduced["train"]
    assert "trainsteam_black" in reduced["train"]["effects"]["emitters"], reduced["train"]
    command("play", realtime=True)
    wait_for_voices(capture, expected)
    command("pause")

    command("loadScene", file=str(scene))
    command("pause")
    seek(2)
    reloaded = capture()
    assert reloaded["following"]["effects"]["emitters"] == ["vehicle_medium"]
    assert reloaded["train"]["effects"]["animation"] == train_moved

    command("setSeason", season="winter")
    seek(2)
    frame_vehicle(viewer, moved["train"])
    winter = capture("05-winter-train")
    assert winter["following"]["effects"]["emitters"] == ["vehicle_medium"]
    assert winter["train"]["effects"]["animation"] == train_moved
    return winter


def verify_capacity(viewer, work, width, height):
    # Two instances of one animated mesh must maintain different sample frames.
    tree = ElementTree.parse(Path(__file__).with_name("traffic_scene.xml"))
    network = tree.find("infrastructure")
    rail = network.find("railway").get("definition")
    road = network.find("road").get("definition")
    network.clear()
    ElementTree.SubElement(network, "road", id="main", definition=road, length="480", x="-18")
    vehicles = tree.find("vehicles")
    train = vehicles.find("vehicle[@id='train']").get("script")
    truck = vehicles.find("vehicle[@id='lead']").get("script")
    vehicles.clear()
    expected = {}
    for i in range(22):
        ident = f"truck{i}"
        ElementTree.SubElement(vehicles, "vehicle", id=ident, script=truck, offset=str(i * 16),
                               speedKmh="36", volume="0", **{"from": "main:road_lane_1_ab"})
        expected[ident] = TRUCK_EVENT
    for ident, x, speed in (("slow", "0", "9"), ("fast", "9", "40")):
        ElementTree.SubElement(network, "railway", id=ident+"Line", definition=rail, length="480", x=x)
        ElementTree.SubElement(vehicles, "vehicle", id=ident, script=train, speedKmh=speed,
                               volume="0", **{"from": ident+"Line"})
        expected[ident] = TRAIN_EVENT
    path = work / "capacity.xml"
    tree.write(path, encoding="utf-8", xml_declaration=True)
    command = viewer.command
    command("loadScene", file=str(path))
    command("seek", frame=round(8 * viewer.state()["playback"]["fps"]))
    with frames(viewer, work, width, height, expected) as capture:
        # Look down both tracks so that each chimney and its smoke are visible.
        look_at(viewer, (0, 19, -191), (4, 14, -220))
        command("play", realtime=True)
        wait_for_voices(capture, expected)
        entries = capture("07-full-traffic")
        command("pause")
        assert all(playing(entries[key], event) for key, event in expected.items())
        assert all(voice(entry)["position"] == entry["position"] for entry in entries.values())
        assert sum(len(entry["effects"]["emitters"]) for entry in entries.values()) == 28
        slow, fast = (entries[key]["effects"]["animation"] for key in ("slow", "fast"))
        assert slow["path"] == fast["path"] and slow["frame"] != fast["frame"]
    command("clearVehicleMotion")
    assert not viewer.state()["traffic"]


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="actor-effects-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    scene = work / "actor_effects.xml"
    write_scene(scene)
    reduced_scene = work / "actor_effects_reduced.xml"
    write_scene(reduced_scene, suppress_effects=True)
    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--camera-mode", "Off",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    try:
        command("loadScene", file=str(scene))
        with frames(viewer, work, WIDTH, HEIGHT) as capture:
            winter = verify_effects(viewer, capture, scene, reduced_scene)

        command("resize", width=WIDTH + 16, height=HEIGHT + 16)
        with frames(viewer, work, WIDTH + 16, HEIGHT + 16) as capture:
            resized = capture("06-resized-train")
            assert resized["following"]["position"] == winter["following"]["position"]
            assert resized["following"]["effects"]["emitters"] == ["vehicle_medium"]
            assert resized["train"]["effects"]["animation"] == winter["train"]["effects"]["animation"]
            command("play", realtime=True)
            wait_for_voices(capture, dict(following=TRUCK_EVENT, lead=TRUCK_EVENT, train=TRAIN_EVENT))
            command("pause")
        verify_capacity(viewer, work, WIDTH + 16, HEIGHT + 16)
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS 24 muted voices, independent selection, 28 emitters, two BR 80 animations, replay and resize.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True, help="Isolated installation with WorldOverhaul")
    parser.add_argument("--output", type=Path, required=True, help="Parent directory for captured evidence")
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
