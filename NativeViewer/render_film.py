"""Render a NativeViewer scene to MP4 with frame-synchronized vehicle sound."""

import argparse
from collections import deque
import json
import math
import mmap
import os
from pathlib import Path
import queue
import shutil
import struct
import subprocess
import sys
import tempfile
import threading
import time
import uuid


HEADER = 64
COMMAND_TIMEOUT = 120


class ViewerProcess:
    def __init__(self, executable, game_root, scene, width, height):
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--hidden", "--game-root", str(game_root),
             "--scene", str(scene), "--camera-mode", "Off", "--width", str(width),
             "--height", str(height)],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", errors="replace", bufsize=1,
            cwd=str(executable.parent), creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
        self.messages = queue.Queue()
        self.stderr = deque(maxlen=80)
        self.saved = []
        self.next_id = 1
        self.stdout_thread = threading.Thread(target=self._read_stdout, daemon=True)
        self.stderr_thread = threading.Thread(target=self._read_stderr, daemon=True)
        self.stdout_thread.start()
        self.stderr_thread.start()
        try:
            self.wait_for(lambda item: item.get("event") == "ready", COMMAND_TIMEOUT)
        except Exception:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait()
            for stream in (self.process.stdin, self.process.stdout, self.process.stderr):
                if stream:
                    stream.close()
            raise

    def _read_stdout(self):
        try:
            for line in self.process.stdout:
                try:
                    self.messages.put(json.loads(line))
                except ValueError:
                    self.messages.put({"fatal": "Viewer emitted invalid JSON on stdout"})
        finally:
            self.messages.put({"eof": True})

    def _read_stderr(self):
        for line in self.process.stderr:
            self.stderr.append(line.rstrip())

    def wait_for(self, predicate, timeout=COMMAND_TIMEOUT):
        for index, item in enumerate(self.saved):
            if predicate(item):
                return self.saved.pop(index)
        deadline = time.monotonic() + timeout
        while True:
            try:
                item = self.messages.get(timeout=max(.01, deadline - time.monotonic()))
            except queue.Empty as exc:
                raise RuntimeError("Timed out waiting for NativeViewer" + self._diagnostic()) from exc
            if item.get("fatal"):
                raise RuntimeError(item["fatal"] + self._diagnostic())
            if item.get("event") == "error":
                raise RuntimeError("NativeViewer error: " + str(item.get("error", item)) + self._diagnostic())
            if predicate(item):
                return item
            if item.get("eof"):
                raise RuntimeError("NativeViewer exited unexpectedly" + self._diagnostic())
            self.saved.append(item)

    def _diagnostic(self):
        return f" (exit {self.process.poll()}, stderr: {' | '.join(self.stderr)[-1500:]})"

    def command(self, name, /, **fields):
        ident = self.next_id
        self.next_id += 1
        request = {"id": ident, "command": name, **fields}
        try:
            self.process.stdin.write(json.dumps(request, separators=(",", ":")) + "\n")
            self.process.stdin.flush()
        except (BrokenPipeError, OSError) as exc:
            raise RuntimeError("Could not send command to NativeViewer" + self._diagnostic()) from exc
        response = self.wait_for(lambda item: item.get("id") == ident)
        if not response.get("ok"):
            raise RuntimeError(f"NativeViewer rejected {name}: {response.get('error', 'unknown error')}")
        return response

    def close(self):
        if self.process.poll() is None:
            try:
                self.command("shutdown")
            except Exception:
                pass
        try:
            self.process.wait(timeout=8)
        except subprocess.TimeoutExpired:
            self.process.terminate()
            try:
                self.process.wait(timeout=3)
            except subprocess.TimeoutExpired:
                self.process.kill()
                self.process.wait()
        for stream in (self.process.stdin, self.process.stdout, self.process.stderr):
            if stream:
                stream.close()


def capture_frame(mapping, width, height, reply, raw_video):
    seq, mapped_width, mapped_height, stride, mapped_id = struct.unpack_from("<qIII4xq", mapping)
    if seq != reply["frameSequence"] or seq <= 0 or seq % 2 or (mapped_width, mapped_height, stride, mapped_id) != (
            width, height, width * 4, reply["id"]):
        raise RuntimeError("NativeViewer published an invalid or incomplete frame")
    raw_video.write(mapping[HEADER:HEADER + stride * height])


def parse_args(argv=None):
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", required=True, type=Path)
    parser.add_argument("--scene", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--camera", help="Named camera from the scene XML. Defaults to the active scene view.")
    parser.add_argument("--start", type=float, default=0, help="Start time in seconds")
    parser.add_argument("--seconds", type=float, required=True)
    parser.add_argument("--fps", type=int, default=30)
    parser.add_argument("--width", type=int, default=1920)
    parser.add_argument("--height", type=int, default=1080)
    parser.add_argument("--viewer", type=Path)
    parser.add_argument("--silent", action="store_true", help="Render without scene audio")
    parser.add_argument("--no-audio-zoom", action="store_true", help="Keep sound at its physical distance during optical zooms")
    parser.add_argument("--gain-db", type=float, default=0, help="Change the MP4 audio level in dB. The optional WAV keeps the original mix.")
    parser.add_argument("--wav", type=Path, help="Also save the rendered scene soundtrack as a WAV file")
    args = parser.parse_args(argv)
    if not math.isfinite(args.start) or args.start < 0:
        parser.error("--start must be a finite nonnegative number")
    if not math.isfinite(args.seconds) or args.seconds <= 0:
        parser.error("--seconds must be a finite positive number")
    if not 1 <= args.fps <= 120:
        parser.error("--fps must be between 1 and 120")
    if not 16 <= args.width <= 8192 or not 16 <= args.height <= 8192:
        parser.error("--width and --height must be between 16 and 8192")
    if args.width % 2 or args.height % 2:
        parser.error("Use even image dimensions for H.264")
    if args.wav and args.silent:
        parser.error("--wav cannot be used with --silent")
    if not -60 <= args.gain_db <= 36 or (args.silent and args.gain_db):
        parser.error("--gain-db needs audio and a level between -60 and +36 dB")
    return args


def render(args):
    game_root = args.game_root.resolve(strict=True)
    scene = args.scene.resolve(strict=True)
    if not game_root.is_dir() or not scene.is_file():
        raise ValueError("--game-root must name a directory and --scene must name an XML file")
    viewer = (args.viewer.resolve(strict=True) if args.viewer else
              game_root / "WorldOverhaul" / "include" / "WorldOverhaul.NativeViewer.exe")
    if not viewer.is_file():
        raise ValueError(f"NativeViewer executable not found: {viewer}")
    ffmpeg = shutil.which("ffmpeg")
    if not ffmpeg:
        raise ValueError("ffmpeg was not found on PATH")

    output = args.output.resolve()
    wav_output = args.wav.resolve() if args.wav else None
    if output.suffix.lower() != ".mp4":
        raise ValueError("--output must use the .mp4 extension")
    for path in (output, wav_output):
        if path and path.exists():
            raise FileExistsError(f"Refusing to overwrite existing output: {path}")
    if wav_output and wav_output.suffix.lower() != ".wav":
        raise ValueError("--wav must use the .wav extension")
    if not output.parent.is_dir() or (wav_output and not wav_output.parent.is_dir()):
        raise ValueError("Output parent directories must already exist")

    frame_count = round(args.seconds * args.fps)
    if frame_count < 1:
        raise ValueError("Duration is shorter than one frame at the chosen frame rate")
    start_frame = round(args.start * args.fps)

    with tempfile.TemporaryDirectory(prefix="wo-film-", dir=output.parent) as temp_name:
        temp = Path(temp_name)
        audio_wav = temp / "scene-audio.wav"
        video_only = temp / "video-only.mp4"
        muxed_video = temp / "film.mp4"
        mapping_name = "Local\\WO-Building-" + uuid.uuid4().hex
        mapping_size = HEADER + args.width * args.height * 4
        viewer_process = None
        try:
            viewer_process = ViewerProcess(viewer, game_root, scene, args.width, args.height)
            if args.no_audio_zoom and not args.silent:
                viewer_process.command("setAudioZoom", enabled=False)
            with mmap.mmap(-1, mapping_size, tagname=mapping_name) as mapped:
                viewer_process.command("setFrameStream", name=mapping_name,
                                       width=args.width, height=args.height)
                viewer_process.command("setPlaybackClock", fps=args.fps, frame=start_frame)
                if args.camera:
                    viewer_process.command("setSceneCamera", camera=args.camera)
                # Settle the engine's first exposure without advancing the actors or emitting audio.
                for _ in range(4):
                    viewer_process.command("captureEditorFrame")

                if not args.silent:
                    viewer_process.command("startSceneAudio", file=str(audio_wav.resolve()))
                ffmpeg_args = [ffmpeg, "-hide_banner", "-loglevel", "error", "-y",
                               "-f", "rawvideo", "-pixel_format", "bgra", "-video_size",
                               f"{args.width}x{args.height}", "-framerate", str(args.fps),
                               "-i", "-", "-frames:v", str(frame_count), "-an", "-c:v",
                               "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt",
                               "yuv420p", "-movflags", "+faststart", str(video_only)]
                encoder = subprocess.Popen(ffmpeg_args, stdin=subprocess.PIPE,
                                            stdout=subprocess.DEVNULL, stderr=subprocess.PIPE,
                                            creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                ffmpeg_errors = deque(maxlen=80)
                ffmpeg_reader = threading.Thread(
                    target=lambda: ffmpeg_errors.extend(
                        line.decode("utf-8", "replace").rstrip()
                        for line in encoder.stderr), daemon=True)
                ffmpeg_reader.start()
                try:
                    for index in range(frame_count):
                        if index:
                            viewer_process.command("step", frames=1)
                        reply = viewer_process.command("captureEditorFrame")
                        if reply["playback"]["frame"] != start_frame + index:
                            raise RuntimeError("Unexpected frame from NativeViewer")
                        capture_frame(mapped, args.width, args.height, reply, encoder.stdin)
                    encoder.stdin.close()
                    status = encoder.wait(timeout=180)
                    ffmpeg_reader.join(timeout=3)
                    if status:
                        raise RuntimeError("ffmpeg video encoding failed: " + " | ".join(ffmpeg_errors))
                except BaseException:
                    if encoder.poll() is None:
                        encoder.kill()
                    encoder.wait()
                    raise
                if not args.silent:
                    result = viewer_process.command("finishSceneAudio")
                    if result["samples"] != frame_count * 48000 // args.fps:
                        raise RuntimeError("Soundtrack and picture lengths disagree")
            if not args.silent:
                if not audio_wav.is_file() or audio_wav.stat().st_size <= 44:
                    raise RuntimeError("NativeViewer did not produce the scene WAV")
                mux = subprocess.run(
                    [ffmpeg, "-hide_banner", "-loglevel", "error", "-nostdin", "-y",
                     "-i", str(video_only), "-i", str(audio_wav), "-c:v", "copy", "-c:a",
                     "aac", "-b:a", "192k", "-af", f"volume={args.gain_db}dB", "-movflags", "+faststart",
                     str(muxed_video)], capture_output=True, text=True, timeout=180,
                    creationflags=getattr(subprocess, "CREATE_NO_WINDOW", 0))
                if mux.returncode:
                    raise RuntimeError("ffmpeg audio mux failed: " + mux.stderr.strip()[-2000:])
            else:
                shutil.copyfile(video_only, muxed_video)
            if output.exists():
                raise FileExistsError(f"Output appeared during rendering, refusing to replace it: {output}")
            if wav_output:
                with audio_wav.open("rb") as src, wav_output.open("xb") as dst:
                    shutil.copyfileobj(src, dst)
            os.rename(muxed_video, output)
        finally:
            if viewer_process:
                viewer_process.close()
    print(f"Rendered {frame_count} frames to {output}")
    if wav_output:
        print(f"Saved soundtrack to {wav_output}")


def main(argv=None):
    try:
        render(parse_args(argv))
    except (OSError, ValueError, RuntimeError, subprocess.SubprocessError) as exc:
        print(f"render_film: {exc}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
