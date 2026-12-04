"""Check the border island through the hidden Building Editor frame transport."""
import argparse
import math
import mmap
import struct
import uuid
from pathlib import Path

from PIL import Image, ImageChops
from api_smoke import Viewer


def run(executable, root):
    viewer = Viewer(executable, root, "--hidden", "--camera-mode", "Off", "--terrain", "building-border")
    try:
        viewer.command("setCamera", x=0, y=270, z=-35, yaw=0, pitch=-math.pi / 2 + 1e-6)
        width, height = 640, 480
        tag = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + width * height * 4, tagname=tag) as shared:
            viewer.command("setFrameStream", name=tag, width=width, height=height)

            def frame():
                reply = viewer.command("captureEditorFrame")
                sequence, w, h, stride, request = struct.unpack_from("<qIII4xq", shared)
                assert (sequence, w, h, stride, request) == (reply["frameSequence"], width, height, 4 * width, reply["id"])
                return Image.frombytes("RGB", (w, h), shared[64:], "raw", "BGRX")

            border = frame()
            state = viewer.state()
            assert state["groundElevation"] == 50 and state["water"]["enabled"]
            assert state["modelInstances"] == [] and state["surfaceLayers"] == []
            viewer.command("setTerrainPreset", preset="building-plain")
            plain = frame()
            def changes(a, b):
                return ImageChops.difference(a, b).convert("L").point(lambda x: 255 if x > 15 else 0)

            difference = changes(plain, border)
            # At this top-down pose, the stripe crosses the upper part of
            # the frame and the emblem is below it. Wrong triangle winding
            # culls both even though all the public scene state looks correct.
            assert difference.crop((0, 120, width, 180)).histogram()[255] > 1000, "Missing border stripe"
            assert difference.crop((240, 260, 400, 425)).histogram()[255] > 2000, "Missing Soviet emblem"
            assert difference.crop((0, 0, width, 90)).histogram()[255] < 20, "Unrelated terrain changed"

            viewer.command("setTerrainPreset", preset="building-border")
            viewer.command("replaceAssetScene", instances=[], layers=[], primitives=[], billboards=[], preserveView=True)
            # Allow native postprocessing to vary a few hundred pixels between frames.
            assert changes(frame(), border).histogram()[255] < 1000, "Replacing the building removed border scenery"
            assert viewer.command("digTerrain", x=width // 2, y=150, radius=22, depth=15)["changed"]
            assert changes(frame(), border).histogram()[255] > 1000, "Dig did not change the visible ground"
            assert viewer.command("resetTerrainEdits")["changed"]
            assert changes(frame(), border).histogram()[255] < 1000, "Reset did not restore grounded border graphics"
    finally:
        viewer.close()


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve())
