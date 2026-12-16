"""Render moving stock vehicles against disposable viewer state. All sound checks are muted."""
import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import time
import uuid

from playback_smoke import changed
from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer

W, H = 960, 540


def run(exe, root, content, output):
    assert not output.is_relative_to(root) and not output.is_relative_to(content)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(dir=output, prefix="motion-"))
    print(work, flush=True)
    viewer = HiddenViewer(Path(shutil.copy(exe, work)), root, content, "--camera-mode", "Off", "--phase", "day")
    c = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    media = root / "media_soviet"
    infrastructure = content / "config/infrastructure"
    truck = str(media / "vehicles/covered_kmz_5320/script.ini")
    loco = str(media / "dlc3/vehicles/br80/script.ini")
    wagon = str(media / "trains/russian_vagon_box066/script.ini")
    try:
        with mmap.mmap(-1, 64 + W*H*4, tagname=name) as shared:
            c("setFrameStream", name=name, width=W, height=H)

            def capture(label=None):
                r = c("captureEditorFrame")
                image = mapped_frame(shared, r, W, H).convert("RGB")
                if label:
                    image.save(work / (label + ".png"))
                    (work / (label + ".json")).write_text(json.dumps(r, indent=2), encoding="utf-8")
                return r, image

            for rail in (False, True):
                label = "rail" if rail else "road"
                d = "rail_concrete" if rail else "road_asphalt"
                path = infrastructure / (label + "s") / "native" / d / (d + ".ini")
                routes = c("load" + label.title(), definition=str(path), era="mid", length=160)["motionRoutes"]
                assert routes and c("getState")["motionRoutes"] == routes
                assert len(routes) == (1 if rail else 2), routes
                static = {o["id"] for o in c("getState")["modelInstances"]}
                c("setVehicleMotion", expected=False, vehicleScript=truck if rail else loco)
                data = dict(vehicleScript=loco if rail else truck, volume=0, speedKmh=36, route=routes[0]["id"])
                if rail:
                    data["wagons"] = [wagon, wagon]
                state = c("setVehicleMotion", **data)
                print(label, state["vehicleMotion"]["route"], state["effects"]["sound"]["event"], flush=True)
                assert not state["vehicleMotion"]["diagnostics"]
                assert state["playback"]["frame"] == 0 and not state["playback"]["playing"]
                assert len(state["effects"]["emitters"]) == (3 if rail else 1)
                visible = {o["id"] for o in c("getState")["modelInstances"]}
                assert len(visible) < len(static) and not any(
                    x.startswith(("rail_preview_train", "road_traffic_lane_")) for x in visible)
                c("setVehicleMotion", expected=False, **dict(data, speedKmh=-1))
                c("setVehicleMotion", expected=False, **dict(data, route="missing"))
                c("setVehicleMotion", expected=False, **dict(data, wagons=[truck]))
                assert c("getState")["vehicleMotion"] == state["vehicleMotion"]
                c("setEditorCamera", x=-20 if rail else -14, y=15, z=8 if rail else -10,
                  yaw=2.04 if rail else .99, pitch=-.135 if rail else -.235)
                frame = 144 if rail else 228
                c("seek", frame=frame)
                for _ in range(3):
                    capture()
                first, image = capture(label)
                m, fx = first["vehicleMotion"], first["effects"]
                bodies = m["bodies"]
                assert len(bodies) == (3 if rail else 1)
                assert abs(m["distance"] - frame/3) < 1e-5
                assert fx["particleTicks"] == frame*2
                assert fx["sound"]["position"] == bodies[0]["position"]
                assert fx["sound"]["event"] == ("steamlocos_engine_train_steam" if rail else "engine_truck_newer_big_01_engine")
                if rail:
                    assert abs(fx["animation"]["frame"] - (m["distance"]*10.8 % 96)) < .001
                else:
                    assert bodies[0]["runningGear"]
                c("step", frames=12)
                moved, image2 = capture(label + "-moved")
                assert changed(image, image2) > 4000
                for a, b in zip(bodies, moved["vehicleMotion"]["bodies"]):
                    assert abs(b["position"]["z"] - a["position"]["z"] - (4 if rail else -4)) < .001
                    assert abs(b["position"]["z"] - moved["vehicleMotion"]["bodies"][0]["position"]["z"] + b["behind"]) < .001
                assert capture()[0]["vehicleMotion"] == moved["vehicleMotion"]
                c("seek", frame=frame)
                assert capture()[0]["vehicleMotion"] == m
                c("play")
                time.sleep(.10)
                live = capture()[0]
                voice = live["effects"]["sound"]
                assert voice["playing"] and voice["queued"] and voice["muted"], voice
                assert voice["position"] != fx["sound"]["position"]
                c("pause")
                assert not capture()[0]["effects"]["sound"]["playing"]
                c("setVehicleSound", expected=False, soundRole="missing")
                horn = c("setVehicleSound", soundRole="sound_horn")
                assert horn["vehicleMotion"]["distance"] == live["vehicleMotion"]["distance"]
                assert not horn["effects"]["sound"]["loop"] and horn["effects"]["sound"]["event"]
                c("play")
                assert capture()[0]["effects"]["sound"]["playing"]
                c("pause")
                rolling = c("setVehicleSound", soundRole="sound_underlay_rail" if rail else "sound_underlay_asphalt")
                assert rolling["effects"]["sound"]["event"] and rolling["effects"]["sound"]["loop"], rolling
                assert not c("setVehicleSound", soundRole="off")["effects"]["sound"]["event"]
                c("setVehicleSound", soundRole="auto")
                live = capture()[0]
                if rail:
                    c("setFrameStream", name="")
                    c("resize", width=W+16, height=H+16)
                    c("resize", width=W, height=H)
                    c("setFrameStream", name=name, width=W, height=H)
                    restored = capture("restored")[0]
                    assert restored["vehicleMotion"] == live["vehicleMotion"]
                    assert restored["effects"]["animation"] == live["effects"]["animation"]
                c("seek", frame=math.ceil(30*m["duration"])+1)
                stopped = capture()[0]
                assert stopped["vehicleMotion"]["phase"] == "stopped"
                assert not stopped["effects"]["sound"]["playing"]
                c("setVehicleMotion", **data, reverse=True, acceleration=2, braking=2)
                c("seek", frame=30)
                reverse = capture()[0]["vehicleMotion"]
                assert abs(reverse["speedKmh"]-7.2) < .001 and abs(reverse["distance"]-1) < .001
                assert reverse["bodies"][0]["velocity"]["z"] * bodies[0]["velocity"]["z"] < 0
                c("seek", frame=int(30*reverse["duration"])-30)
                braking = capture()[0]["vehicleMotion"]
                assert braking["phase"] == "braking" and not braking["diagnostics"], braking
                if rail:
                    assert braking["soundRole"] == "sound_brake"
                c("clearVehicleMotion")
                cleared = c("getState")
                assert cleared["vehicleMotion"] is None and not cleared["effects"]["sound"]["event"]
                assert static == {o["id"] for o in cleared["modelInstances"]}

            c("clearRail")
            c("setVehicleSound", expected=False, soundRole="auto")
            assert not c("getState")["motionRoutes"]
            # An explicit bend gives the two bogies and trailing car different tangents.
            curve = [dict(x=100*(1-math.cos(i/100)), y=10, z=100*math.sin(i/100))
                     for i in range(-65, 66)]
            c("setVehicleMotion", vehicleScript=str(media / "trains/russian_loco_163/script.ini"),
              wagons=[wagon], speedKmh=36, path=curve, volume=0)
            c("seek", frame=135)
            curved = capture("curve")[0]["vehicleMotion"]
            head, tail = curved["bodies"]
            assert head["runningGear"] and not curved["diagnostics"], curved
            assert abs(head["rotation"]["y"] - tail["rotation"]["y"] - tail["behind"]/100) < .02
            c("setVehicleMotion", vehicleScript=truck, sound=False, repeat=True, speedKmh=36,
              path=[dict(x=0, y=10, z=-10), dict(x=0, y=10, z=0), dict(x=20, y=11, z=0)])
            c("seek", frame=36)
            pose = capture()[0]["vehicleMotion"]["bodies"][0]
            assert pose["velocity"]["x"] > 9 and pose["velocity"]["y"] > 0
            c("resetPlaybackClock")
            assert c("getState")["vehicleMotion"] is None
            c("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("Moving road and rail checks passed.", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("executable", "root", "content", "output"):
        parser.add_argument(arg, type=Path)
    args = parser.parse_args()
    run(args.executable.resolve(), args.root.resolve(), args.content.resolve(), args.output.resolve())
