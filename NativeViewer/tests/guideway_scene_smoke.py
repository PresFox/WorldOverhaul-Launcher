"""Verify the development guideways, complete trainsets and isolated maglev hum in C3D."""
import argparse
import math
import mmap
from pathlib import Path
import shutil
import struct
import tempfile
import uuid
import wave
from xml.etree import ElementTree as ET

from mixed_scene_smoke import HiddenViewer, look_at, mapped_frame
from road_users_hidden_smoke import mesh_bounds


def check_sloped_guideways(viewer, sample, work):
    root = ET.parse(sample).getroot()
    xml = work / "slopes.xml"
    west = root.find("infrastructure/railway[@id='west']")
    west.set("endHeight", "31.75")
    root.find("infrastructure/railway[@id='west_exit']").set("endHeight", "11.75")
    root.find("infrastructure/railway[@id='sweep']").set("endHeight", "31")
    uphill = 21.75 / 200
    downhill = -20 / 200
    maglev_grade = 16 / 800

    def west_lift(z):
        return (z + 200) * uphill if z <= 0 else 21.75 + z * downhill

    def maglev_lift(position):
        station = 760 * math.atan2(position["z"], position["x"] + 789)
        return (station + 400) * maglev_grade

    def load():
        ET.ElementTree(root).write(xml)
        viewer.command("loadScene", file=str(xml))

    def sample_train(frame, *, reverse=False, climbing=True):
        viewer.command("setPlaybackClock", fps=30, frame=frame)
        state = viewer.state()
        train = next(actor for actor in state["traffic"] if actor["id"] == "alweg")
        position = train["position"]
        z = position["z"]
        on_west = climbing != reverse
        assert (-190 < z < -15 if on_west else 15 < z < 190), train
        assert train["speedKmh"] > 30 and (train["velocity"]["z"] < 0) == reverse, train
        assert math.isclose(position["y"], 18.66 + west_lift(z), abs_tol=.003), train
        travel_grade = (uphill if on_west else downhill) * (-1 if reverse else 1)
        assert math.isclose(train["rotation"]["x"], -math.atan(travel_grade), abs_tol=.002), train
        return state

    load()
    state = sample_train(300)
    sample_train(500, climbing=False)
    maglev = next(actor for actor in state["traffic"] if actor["id"] == "transrapid")
    assert maglev["speedKmh"] > 30 and maglev["velocity"]["y"] > 0, maglev
    assert math.isclose(maglev["position"]["y"], 24.44 + maglev_lift(maglev["position"]), abs_tol=.025), maglev
    assert math.isclose(maglev["rotation"]["x"], -math.atan(maglev_grade), abs_tol=.002), maglev
    towers = [m for m in state["modelInstances"] if m["id"].startswith(("west:monorail_tower_", "west_exit:monorail_tower_"))]
    supports = [m for m in state["modelInstances"] if m["id"].startswith("sweep:rail_structure_pillar_")]
    assert len(towers) == 8 and len(supports) == 18, (len(towers), len(supports))
    for model in towers:
        p, scale = model["position"], model["axisScale"]["y"]
        assert math.isclose(p["y"], 10, abs_tol=.001), model
        assert math.isclose(p["y"] + scale * 10, 18.25 + west_lift(p["z"]), abs_tol=.001), model
    for model in supports:
        p, scale = model["position"], model["axisScale"]["y"]
        lo, hi = mesh_bounds(model["model"])
        assert math.isclose(p["y"] + lo[1] * scale, 10, abs_tol=.001), model
        assert math.isclose(p["y"] + hi[1] * scale, 22.92 + maglev_lift(p), abs_tol=.001), model

    root.find("vehicles/vehicle[@id='alweg']").attrib.update({"from": "west_exit", "to": "west"})
    load()
    sample_train(300, reverse=True)
    sample_train(500, reverse=True, climbing=False)

    # Both endpoint heights fit the definition, but a 25 m rise over 200 m exceeds 12%.
    west.set("endHeight", "35")
    ET.ElementTree(root).write(xml)
    rejected = viewer.command("loadScene", file=str(xml), expected=False)
    assert "west:" in rejected["error"] and "grade limit" in rejected["error"], rejected


def run(executable, game, output):
    assert not output.is_relative_to(game)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="guideways-", dir=output))
    print("Evidence", work, flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    sample = Path(__file__).with_name("guideway_scene.xml").resolve()
    viewer = HiddenViewer(isolated, game, game / "WorldOverhaul", "--scene", str(sample), "--camera-mode", "Off")
    cmd = viewer.command
    try:
        cmd("setPlaybackClock", fps=30, frame=375)
        state = viewer.state()
        assert state["scene"]["raisedRailways"] == 4 and state["scene"]["crossings"] == 0
        assert state["scene"]["buildings"] == 2 and state["sceneCamera"] == "overpass"
        actors = {v["id"]: v for v in state["traffic"]}
        assert {k: v["bodyCount"] for k, v in actors.items()} == {
            "alweg": 2, "eps": 6, "transrapid": 5, "freight": 5, "truck": 1}
        assert all(v["speedKmh"] > 30 and not v["waitingFor"] for v in actors.values())
        assert actors["alweg"]["position"]["z"] > 0 > actors["eps"]["position"]["z"]
        assert actors["alweg"]["route"] == "west:rail_track_0->west_exit:rail_track_0"
        assert actors["transrapid"]["soundRole"] == "sound_underlay_rail"
        for key, y in (("alweg", 18.66), ("eps", 18.66), ("transrapid", 24.44), ("freight", 10.38)):
            assert abs(actors[key]["position"]["y"] - y) < .001
        models = state["modelInstances"]
        towers = [m for m in models if ":monorail_tower_" in m["id"]]
        supports = [m for m in models if ":rail_structure_pillar_" in m["id"]]
        assert len(towers) == 16 and len(supports) == 18, (len(towers), len(supports))
        for tower in towers:
            p = tower["position"]
            assert abs(abs(p["x"]) - 3) < .001 and abs(p["y"] + tower["axisScale"]["y"] * 10 - 18.25) < .001
        for support in supports:
            p, scale = support["position"], support["axisScale"]["y"]
            lo, hi = mesh_bounds(support["model"])
            assert abs(p["y"] + lo[1] * scale - 10) < .001
            assert abs(p["y"] + hi[1] * scale - 22.92) < .001
            assert abs(math.hypot(p["x"] + 789, p["z"]) - 760) < .01
        w, h = 960, 540
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + w*h*4, tagname=name) as shared:
            cmd("setFrameStream", name=name, width=w, height=h)

            def picture(label):
                for _ in range(4):
                    frame = cmd("captureEditorFrame")
                mapped_frame(shared, frame, w, h).convert("RGB").save(work / (label + ".png"))

            picture("overpass")
            for camera in ("monorail", "maglev"):
                cmd("setSceneCamera", camera=camera)
                assert viewer.state()["sceneCamera"] == camera
                picture(camera)
            for actor in actors:
                if actor != "transrapid":
                    cmd("setVehicleSound", vehicle=actor, soundRole="off")
            cmd("seek", frame=375)
            wav = work / "transrapid.wav"
            cmd("startSceneAudio", file=str(wav))
            for frame in range(12):
                if frame:
                    cmd("step")
                cmd("captureEditorFrame")
            cmd("finishSceneAudio")
            with wave.open(str(wav), "rb") as sound:
                assert sound.getnframes() == 19200 and sound.getnchannels() == 2
                peak = max(map(abs, struct.unpack("<38400h", sound.readframes(19200))))
                print("Transrapid only, PCM peak", peak, flush=True)
                assert peak > 10
            look_at(viewer, (5, 16, 23), (-29, 17, 32))
            cmd("setEditorCamera", fov=38)
            picture("support")

            # Cross two elevated lines at different heights. A manually clear
            # span in the centre joins the automatic supports on its approach.
            root = ET.parse(sample).getroot()
            infra = root.find("infrastructure")
            mono, maglev = [infra.find(f"railway[@id='{key}']").get("definition") for key in ("west", "sweep")]
            xml = work / "crossing.xml"
            scene = ET.fromstring('<scene><world/><infrastructure/></scene>')
            network = scene.find("infrastructure")
            low = ET.SubElement(network, "railway", id="low", definition=mono, length="180", height="11.75")
            ET.SubElement(network, "signal", id="block", railway="low", station="45", aspect="red")
            ET.SubElement(network, "railway", id="lead", definition=maglev, length="200", height="20", yaw="90", x="-140")
            ET.SubElement(network, "railway", id="across", definition=maglev, length="80", after="lead", pillars="none")
            ET.SubElement(network, "railway", id="away", definition=maglev, length="240", after="across", curve="30")
            vehicles = ET.SubElement(scene, "vehicles")
            for key, route in (("eps", "low"), ("transrapid", "lead")):
                vehicle = root.find(f"vehicles/vehicle[@id='{key}']")
                vehicle.set("from", route)
                vehicle.set("offset", "0")
                if key == "transrapid":
                    vehicle.set("to", "away")
                vehicles.append(vehicle)
            ET.ElementTree(scene).write(xml)
            cmd("loadScene", file=str(xml))
            cmd("setPlaybackClock", fps=30, frame=600)
            second = viewer.state()
            pillars = [m["id"] for m in second["modelInstances"] if ":rail_structure_pillar_" in m["id"]]
            assert len(pillars) > 5 and not any(i.startswith("across:") for i in pillars)
            assert not any(":monorail_tower_" in m["id"] for m in second["modelInstances"])
            assert second["traffic"][0]["waitingFor"] == "block"
            assert second["traffic"][1]["position"]["x"] > 40
            for value in ("8", None):
                if value:
                    low.set("height", value)
                else:
                    del low.attrib["height"]
                ET.ElementTree(scene).write(xml)
                error = cmd("loadScene", file=str(xml), expected=False)
                assert "height" in error["error"] and viewer.state()["scene"]["raisedRailways"] == 4
            cmd("setFrameStream", name="")
        check_sloped_guideways(viewer, sample, work)
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0
    print("PASS guideways, grades, support placement, height checks, crossing, tracking, red signal and Workshop audio")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--"+arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
