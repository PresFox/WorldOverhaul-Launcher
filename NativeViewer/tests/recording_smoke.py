"""Verify the live MP4 recorder against standalone C3D. Decoding uses FFmpeg."""
import argparse
import array
import hashlib
import json
import mmap
from pathlib import Path
import shutil
import subprocess
import tempfile
import time
import uuid

from PIL import Image, ImageChops, ImageStat
from mixed_scene_smoke import HiddenViewer, mapped_frame


def streams(path):
    probe = subprocess.check_output(["ffprobe", "-v", "error", "-show_streams", "-of", "json", str(path)])
    return {s["codec_type"]: s for s in json.loads(probe)["streams"]}


def check_clip(path, reference, frames):
    info = streams(path)
    video, audio = info["video"], info["audio"]
    assert video["codec_name"] == "h264" and video["avg_frame_rate"] == "30/1", video
    assert (video["width"], video["height"]) == reference.size
    assert int(video["nb_frames"]) == frames
    assert audio["codec_name"] == "aac" and audio["sample_rate"] == "48000" and audio["channels"] == 2
    # AAC encodes whole 1024-sample groups.
    assert abs(float(audio["duration"]) - frames/30) < .045, audio
    decode = ["ffmpeg", "-v", "error", "-i", str(path)]
    pcm = array.array("h", subprocess.check_output([*decode, "-vn", "-f", "s16le", "-"]))
    assert max(map(abs, pcm)) > 100 and pcm[::2] != pcm[1::2]
    rgb = subprocess.check_output([*decode, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgb24", "-"])
    decoded = Image.frombytes("RGB", reference.size, rgb)
    assert max(ImageStat.Stat(ImageChops.difference(decoded, reference)).mean) < 15


def run(exe, game, output):
    assert not output.is_relative_to(game)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="recording-", dir=output))
    print("Evidence", work, flush=True)
    isolated = work / exe.name
    shutil.copyfile(exe, isolated)
    width, height = 1920, 1080
    sample = Path(__file__).with_name("two_trains.xml").resolve()
    viewer = HiddenViewer(isolated, game, game/"WorldOverhaul", "--scene", str(sample),
                          "--camera-mode", "Off", "--width", str(width), "--height", str(height))
    cmd = viewer.command
    timed, manual, closing = (work / f"{name}.mp4" for name in ("Two trains", "Manual", "Closing"))
    try:
        cmd("setPlaybackClock", fps=120, frame=1200)
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64+width*height*4, tagname=name) as shared:
            cmd("setFrameStream", name=name, width=width, height=height)
            for _ in range(4):
                reply = cmd("captureEditorFrame")
            reference = mapped_frame(shared, reply, width, height).convert("RGB")
            cmd("setFrameStream", name="")
        cmd("startRecording", expected=False, file=str(timed), frames=0)
        cmd("startRecording", expected=False, file="relative.mp4")
        started = time.monotonic()
        cmd("startRecording", file=str(timed), frames=120)
        cmd("seek", expected=False, frame=1)
        cmd("resize", expected=False, width=640, height=480)
        while True:
            take = cmd("ping")["recording"]
            if not take["active"]:
                break
            assert time.monotonic()-started < 60
            time.sleep(.1)
        assert time.monotonic()-started >= 119/30 - .02
        assert take["frames"] == 120 and take["samples"] == 192000 and not take["error"], take
        clock = cmd("getState")["playback"]
        assert clock["fps"] == 120 and clock["frame"] == 1200+119*4 and not clock["playing"]
        check_clip(timed, reference, 120)
        digest = hashlib.sha256(timed.read_bytes()).digest()
        cmd("startRecording", expected=False, file=str(timed))
        assert hashlib.sha256(timed.read_bytes()).digest() == digest
        cmd("play")
        cmd("startRecording", file=str(manual))
        cmd("setSceneCamera", camera="wide")
        time.sleep(.6)
        done = cmd("stopRecording")["recording"]
        assert int(streams(manual)["video"]["nb_frames"]) == done["frames"] > 0
        clock = cmd("getState")["playback"]
        assert clock["fps"] == 120 and clock["playing"] and clock["realtime"]
        cmd("startRecording", file=str(closing))
        time.sleep(.5)
    finally:
        viewer.close()
    assert viewer.process.returncode == 0 and not list(work.glob("*.partial.mp4"))
    assert int(streams(closing)["video"]["nb_frames"]) > 0
    print("PASS 1080p30, stereo AAC, image orientation, timed and manual stops, close, overwrite protection")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--"+arg, required=True, type=Path)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
