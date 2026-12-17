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
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0
    print("PASS guideways, support placement, height checks, crossing, tracking, red signal and Workshop audio")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--"+arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
