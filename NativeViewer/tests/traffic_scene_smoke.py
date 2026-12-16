"""Render the XML traffic fixture using an isolated copy of NativeViewer."""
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


def run(executable, root, output):
    assert not output.is_relative_to(root)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="traffic-", dir=output))
    print("Traffic evidence", work, flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    scene = Path(__file__).with_name("traffic_scene.xml").resolve()
    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--camera-mode", "Off",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        command("loadScene", file=str(scene))
        state = viewer.state()
        fps = state["playback"]["fps"]
        assert len(state["traffic"]) == 5 and len(state["citizens"]) == 2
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
                return state

            def sample(seconds):
                command("seek", frame=round(seconds*fps))
                state = viewer.state()
                # The particle simulation advances on draw, not on seek.
                for vehicle in state["traffic"]:
                    vehicle["effects"].pop("particleTicks", None)
                return {vehicle["id"]: vehicle for vehicle in state["traffic"]}

            start = sample(0)
            capture("start", (24, 21, -32), (0, 10, -21))
            sample(2)
            pedestrians = capture("walk", (11, 12, 8), (7, 11, 10.5))["citizens"]
            assert math.isclose(pedestrians[0]["position"]["z"], 10.5, abs_tol=.01)
            assert pedestrians[0]["walking"] and not pedestrians[1]["walking"]
            assert pedestrians[1]["position"] == state["citizens"][1]["position"]
            turn = False
            for second in range(1, 31):
                vehicles = sample(second)
                a, b = vehicles["lead"], vehicles["following"]
                assert a["distance"] - a["rear"] - b["distance"] - b["front"] >= 1.49, vehicles
                v = vehicles["turner"]
                if v["indicator"] == "left" and v["flashing"] and not turn:
                    turn = True
                    p = v["position"]
                    capture("indicator", (p["x"]-5, 12, p["z"]+9), (p["x"], 11.6, p["z"]))
                    capture("rear", (p["x"]-5, 12, p["z"]-10), (p["x"], 11.6, p["z"]))
                    assert not sample(second + .65)["turner"]["flashing"]
                    off = viewer.state()["traffic"][0]["position"]
                    capture("indicator-off", (off["x"]-5, 12, off["z"]+9), (off["x"], 11.6, off["z"]))
                if second == 18:
                    capture("junction", (17, 26, -124), (-4, 10, -102))
                if second == 14:
                    capture("crossing", (29, 24, -27), (1, 10, -4))
            assert turn
            last = sample(60)
            print("Final vehicles", last, flush=True)
            assert last["lead"]["waitingFor"] == "level"
            assert last["following"]["waitingFor"] == "lead"
            assert last["train"]["waitingFor"] == "block"
            assert last["yielding"]["waitingFor"] == "city"
            assert last["turner"]["position"]["x"] < -80
            assert last["turner"]["indicator"] == ""
            assert all(0 < v["duration"] < 60 for v in last.values())
            assert math.isclose(last["train"]["position"]["x"] + last["train"]["front"], 34, abs_tol=.01)
            assert all(v["speedKmh"] == 0 for v in last.values())
            capture("signal", (17, 17, -15), (30, 11, 0))
            assert sample(0) == start and sample(60) == last

            command("setSeason", season="winter")
            sample(2)
            winter = capture("winter", (11, 12, 8), (7, 11, 10.5))["citizens"]
            assert any(a["material"] != b["material"] for a, b in zip(winter, pedestrians))

            changed = ElementTree.parse(scene)
            infra = changed.getroot().find("infrastructure")
            infra.find("signal").set("aspect", "green")
            infra.find("crossing").set("closed", "false")
            infra.find("junction").set("green", "side")
            changed.getroot().find("citizens/citizen").set("repeat", "false")
            changed.write(work / "green.xml", encoding="utf-8")
            command("loadScene", file=str(work / "green.xml"))
            green = sample(60)
            assert green["turner"]["waitingFor"] == "city", green
            assert green["train"]["position"]["x"] > 45
            assert green["lead"]["position"]["z"] > 45
            assert green["yielding"]["position"]["z"] > -60
            arrived = capture("green", (29, 24, -27), (1, 10, -4))["citizens"][0]
            assert not arrived["walking"] and math.isclose(arrived["position"]["z"], 24, abs_tol=.01)
            assert arrived["animation"] != pedestrians[0]["animation"]
            capture("arrived", (11, 12, 22), (7, 11, 24))
            sample(2)
            assert viewer.state()["citizens"][0]["walking"]
            command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS crossing queue, red signal, junction turns, blinkers, walking and seasonal changes.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
