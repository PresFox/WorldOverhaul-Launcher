"""Verify depth-tested scene primitives and always-visible editor guides at night."""
import argparse
import mmap
import uuid
from pathlib import Path

from PIL import ImageChops

from api_smoke import Viewer
from road_surface_editor_smoke import mapped_frame, view


def bright_pixels(image):
    return sum(image.convert("L").histogram()[160:])


def run(executable, root, output):
    output.mkdir(parents=True, exist_ok=True)
    viewer = Viewer(executable, root, "--hidden", "--camera-mode", "Off")
    try:
        ground = viewer.state()["groundElevation"]
        viewer.command("setTime", hour=0)
        viewer.command("setEditorCamera", x=0, y=ground + 17, z=0, yaw=0, pitch=-1.5707963)
        initial = viewer.state()
        width, height = initial["width"], initial["height"]
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        axes = [dict(id="axis-" + axis, type="box", dimensions=size, pickable=False,
                     color=dict(r=1, g=1, b=1, a=1), position=dict(x=0, y=ground-1, z=0))
                for axis, size in (("x", dict(x=8, y=.12, z=.12)), ("z", dict(x=.12, y=.12, z=8)))]
        for axis in axes:
            viewer.command("addPrimitive", primitive=axis)
        with mmap.mmap(-1, 64 + width * height * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=width, height=height)

            def photograph(label):
                image = mapped_frame(shared, viewer.command("captureEditorFrame"), width, height)
                image.save(output / (label + ".png"))
                return image.convert("RGB")

            ordinary = photograph("depth-default")
            for axis in axes:
                raised = dict(axis, position=dict(x=0, y=ground + 1, z=0))
                viewer.command("updatePrimitive", primitive=raised)
            above_ground = photograph("visible-above-ground")
            for axis in axes:
                viewer.command("updatePrimitive", primitive=dict(axis, depthTest=False))
            overlay = photograph("depth-off")
            for axis in axes:
                viewer.command("updatePrimitive", primitive=dict(axis, depthTest=True))
            restored = photograph("depth-on")
            for axis in axes:
                viewer.command("removePrimitive", objectId=axis["id"])
            cleared = photograph("cleared")
            viewer.command("setFrameStream", name="")

        assert view(initial) == view(viewer.state())
        assert viewer.state()["primitiveCount"] == initial["primitiveCount"]
        # HDR exposure can evolve between editor frames. Compare the bright
        # guide pixels in the projected horizontal and vertical bars separately.
        cx, cy = width // 2, height // 2
        for region in [(cx-90, cy-3, cx+90, cy+4), (cx-3, cy-90, cx+4, cy+90)]:
            assert bright_pixels(above_ground.crop(region)) > 170, region
            counts = [bright_pixels(im.crop(region)) for im in (ordinary, overlay, restored, cleared)]
            assert counts[1] > 170, (region, counts)
            assert max(counts[0], counts[2], counts[3]) < 10, (region, counts)
        # Check that rendering a guide did not disable depth testing on
        # subsequent frames or whiten unrelated parts of the scene.
        corner = (0, 0, 60, 60)
        assert bright_pixels(ImageChops.difference(ordinary.crop(corner), overlay.crop(corner))) == 0
        print("Both buried axes render only with depthTest=false. Camera, environment and scene restored.")
    finally:
        viewer.close()
        (output / "native-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
