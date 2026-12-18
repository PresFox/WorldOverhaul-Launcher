"""Exercise two consists, named shots, zoom and synchronized stereo with gameDev media."""
import argparse
import mmap
from pathlib import Path
import shutil
import struct
import tempfile
import uuid
import wave

from mixed_scene_smoke import HiddenViewer, mapped_frame
from playback_smoke import changed


def run(executable, game, output):
    assert not output.is_relative_to(game)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="film-scene-", dir=output))
    print("Evidence", work, flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    w, h = 960, 540
    sample = Path(__file__).with_name("two_trains.xml").resolve()
    viewer = HiddenViewer(isolated, game, game / "WorldOverhaul", "--scene", str(sample),
                          "--camera-mode", "Off", "--width", str(w), "--height", str(h))
    cmd = viewer.command
    try:
        initial = viewer.state()
        assert initial["sceneCamera"] == "pass"
        assert [x["bodyCount"] for x in initial["traffic"]] == [6, 5]
        assert [x["id"] for x in initial["traffic"]] == ["freight", "passenger"]
        cmd("setPlaybackClock", fps=30, frame=30)
        a, b = viewer.state()["traffic"]
        assert abs(a["speedKmh"] - 4.32) < .02 and abs(b["speedKmh"] - 5.4) < .02
        assert a["velocity"]["z"] < 0 < b["velocity"]["z"]
        cmd("seek", frame=360)
        mid = viewer.state()
        assert abs(mid["camera"]["fov"] - 30) < .01
        assert abs(mid["camera"]["x"] + 34) < .01
        cmd("setSceneCamera", expected=False, camera="missing")
        assert viewer.state()["camera"] == mid["camera"]
        cmd("setSceneCamera", camera="chase")
        chase = viewer.state()
        assert chase["camera"]["z"] > chase["traffic"][1]["position"]["z"]
        cmd("step", frames=30)
        advanced = viewer.state()
        assert advanced["camera"]["z"] > chase["camera"]["z"]
        cmd("seek", frame=360)
        assert viewer.state()["camera"] == chase["camera"]
        cmd("setSceneCamera", camera="wide")
        assert viewer.state()["camera"]["x"] == 30.75
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + w*h*4, tagname=name) as shared:
            cmd("setFrameStream", name=name, width=w, height=h)

            def picture(label):
                for _ in range(3):
                    reply = cmd("captureEditorFrame")
                image = mapped_frame(shared, reply, w, h).convert("RGB")
                image.save(work / (label + ".png"))
                return image

            wide = picture("wide")
            cmd("setEditorCamera", fov=14)
            zoom = viewer.state()
            assert zoom["camera"]["fov"] == 14 and not zoom["sceneCamera"]
            cmd("setCamera", expected=False, fov=121)
            assert viewer.state()["camera"] == zoom["camera"]
            close = picture("zoom")
            assert changed(wide, close) > w*h//3
            cmd("setCamera", fov=60)
            assert viewer.state()["camera"]["fov"] == 60
            cmd("setSceneCamera", camera="pass")
            picture("pass")

            def mix(label, freight, passenger):
                path = work / (label + ".wav")
                for actor, enabled in (("freight", freight), ("passenger", passenger)):
                    cmd("setVehicleSound", vehicle=actor, soundRole="auto" if enabled else "off")
                cmd("seek", frame=360)
                cmd("startSceneAudio", file=str(path))
                for i in range(8):
                    if i:
                        cmd("step")
                    reply = cmd("captureEditorFrame")
                    assert reply["playback"]["frame"] == 360+i
                    if i == 0:
                        cmd("captureEditorFrame", expected=False)
                finished = cmd("finishSceneAudio")
                assert finished["frames"] == 8 and finished["samples"] == 12800
                cmd("startSceneAudio", expected=False, file=str(path))
                with wave.open(str(path), "rb") as wav:
                    assert (wav.getframerate(), wav.getnchannels(), wav.getsampwidth()) == (48000, 2, 2)
                    assert wav.getnframes() == 12800
                    return struct.unpack("<25600h", wav.readframes(12800))

            both = mix("both", True, True)
            first = mix("first", True, False)
            second = mix("second", False, True)
            assert max(map(abs, first)) > 100 and max(map(abs, second)) > 100
            assert both == mix("again", True, True)
            assert not any(mix("muted", False, False))
            # Below the soft limiter the combined PCM equals both individual takes.
            clean = [abs(a+b-c) for a,b,c in zip(first, second, both) if max(abs(a),abs(b),abs(a+b)) < 26000]
            assert len(clean) > 20000 and max(clean) <= 1

            # Replay the same freight pass with a stationary camera facing the engine.
            engine = mid["traffic"][0]["position"]
            cmd("setCamera", x=engine["x"], y=engine["y"]+8, z=engine["z"]-160,
                yaw=0, pitch=-.05, fov=60)
            normal = mix("wide_audio", True, False)
            assert viewer.state()["audioZoom"] is True
            cmd("setCamera", fov=14)
            focused = mix("zoom_audio", True, False)
            assert sum(v*v for v in focused) > sum(v*v for v in normal) > 0
            cmd("setCamera", fov=1.89844)
            telephoto = mix("telephoto_audio", True, False)
            assert sum(v*v for v in telephoto) > sum(v*v for v in focused)
            assert max(map(abs, telephoto)) < 32767
            picture("telephoto")
            cmd("setCamera", expected=False, fov=1.89)
            assert not cmd("setAudioZoom", enabled=False)["audioZoom"]
            assert mix("disabled_audio", True, False) == normal
            assert cmd("setAudioZoom", enabled=True)["audioZoom"]
            cmd("setCamera", fov=60)
            assert mix("restored_audio", True, False) == normal
            cmd("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0
    print("PASS two trains, motion, tracking, camera selection, optical and audio zoom, reproducible mix and individual mutes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--"+arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
