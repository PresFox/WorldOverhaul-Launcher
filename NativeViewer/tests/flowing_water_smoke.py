"""Exercise native terrain, the component water pass and the playback clock. Requires Pillow."""
import argparse
import json
import mmap
from pathlib import Path
import tempfile
import time
import uuid
from xml.etree import ElementTree as ET

from mixed_scene_smoke import HiddenViewer, mapped_frame
from playback_smoke import changed

EXAMPLE = Path(__file__).resolve().parents[1] / "examples" / "flowing_water.xml"
WIDTH, HEIGHT = 1280, 720


def run(exe, game, output, film):
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="river-", dir=output))
    print("Evidence", work, flush=True)
    draft = ET.parse(EXAMPLE)
    root = draft.getroot()
    root.find("world").set("heightmap", str(EXAMPLE.with_suffix(".png")))
    flow = root.find("flowingWater")
    flow.set("warmup", "0")
    flow.set("speed", "50")
    draft.write(work / "fill.xml", encoding="utf-8")
    root.remove(flow)
    draft.write(work / "dry.xml", encoding="utf-8")

    viewer = HiddenViewer(exe, game, game / "WorldOverhaul", "--camera-mode", "Off",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    cmd = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        cmd("loadScene", file=str(EXAMPLE))
        cmd("setPlaybackClock", fps=30)
        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            cmd("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label, frame):
                cmd("seek", frame=frame)
                for _ in range(4):
                    reply = cmd("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / (label + ".png"))
                status = viewer.state()["flowingWater"]
                print(label, status, flush=True)
                (work / (label + ".json")).write_text(json.dumps(status, indent=2))
                return image, status

            river, steady = capture("valley", 0)
            assert steady["ready"] and steady["cellMetres"] == 2 and steady["simulatedSeconds"] == 500
            assert steady["wetCells"] > 3000
            cmd("setSceneCamera", camera="rapids")
            near, _ = capture("rapids", 0)
            moving, _ = capture("moving", 18)
            assert changed(near, moving, 5) > 500, "Ripples missing"
            replay, state = capture("rewound", 0)
            assert state == steady and changed(near, replay, 5) < changed(near, moving, 5)
            cmd("setTime", hour=18.25)
            capture("evening", 0)
            cmd("loadScene", file=str(work / "dry.xml"))
            dry, disabled = capture("dry", 0)
            assert disabled is None and changed(river, dry) > 10000, "Water not drawn"
            cmd("loadScene", file=str(work / "fill.xml"))
            _, start = capture("start", 0)
            assert start["wetCells"] == 0
            _, early = capture("early", 60)
            _, full = capture("filled", 300)
            assert 0 < early["wetCells"] < full["wetCells"] and full["wetCells"] == steady["wetCells"]
            assert early["simulatedSeconds"] == 100 and full["simulatedSeconds"] == 500
            _, replay = capture("seek", 60)
            assert replay == early
            cmd("seek", frame=20000000, expected=False)
            assert viewer.state()["playback"]["frame"] == 60
            cmd("setEditorCamera", x=0, y=100, z=0, yaw=0, pitch=-1.570796)
            before = cmd("getTerrainHeight", x=0, z=0)["y"]
            assert cmd("digTerrain", x=WIDTH/2, y=HEIGHT/2, radius=18, depth=2)["changed"]
            lower = cmd("getTerrainHeight", x=0, z=0)["y"]
            assert lower < before - 1, (before, lower)
            _, dug = capture("dug", 60)
            assert dug["simulatedSeconds"] == 100
            assert cmd("resetTerrainEdits")["changed"]
            assert abs(cmd("getTerrainHeight", x=0, z=0)["y"] - before) < .01
            cmd("setWater", enabled=True, level=14)
            cmd("setSceneCamera", camera="valley")
            _, coast = capture("coast", 180)
            assert coast["wetCells"] > 0 and viewer.state()["water"]["enabled"]
            cmd("setFrameStream", name="")
        cmd("resize", width=960, height=540)
        cmd("seek", frame=180)
        small = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + 960 * 540 * 4, tagname=small) as shared:
            cmd("setFrameStream", name=small, width=960, height=540)
            reply = cmd("captureEditorFrame")
            mapped_frame(shared, reply, 960, 540).convert("RGB").save(work / "resized.png")
            assert viewer.state()["flowingWater"] == coast
            cmd("setFrameStream", name="")
        cmd("resize", width=WIDTH, height=HEIGHT)
        if film:
            cmd("loadScene", file=str(work / "fill.xml"))
            cmd("setSceneCamera", camera="valley")
            cmd("startRecording", file=str(work / "filling.mp4"), frames=270)
            deadline = time.monotonic() + 120
            while True:
                take = cmd("ping")["recording"]
                if not take["active"]:
                    break
                assert time.monotonic() < deadline
                time.sleep(.15)
            assert take["frames"] == 270 and not take["error"], take
        print("Flowing water smoke passed", flush=True)
    finally:
        viewer.close()
        if viewer.stderr:
            print("\n".join(viewer.stderr[-10:]))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("exe", "game", "output"):
        parser.add_argument("--" + key, required=True, type=Path)
    parser.add_argument("--film", action="store_true")
    args = parser.parse_args()
    run(args.exe.resolve(), args.game.resolve(), args.output.resolve(), args.film)
