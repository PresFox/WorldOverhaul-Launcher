"""Verify the lamp plan's world coordinates and the side photo's authored light."""
import argparse
import mmap
import struct
import uuid
from pathlib import Path

from PIL import ImageStat

from api_smoke import Viewer
from road_surface_editor_smoke import mapped_frame, view


def capture(viewer, command, revision, size, **projection):
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    before = viewer.state()
    with mmap.mmap(-1, 64 + size * size * 4, tagname=name) as shared:
        fields = dict(name=name, size=size, **projection)
        viewer.command(command, expected=False, sceneRevision=revision - 1, **fields)
        assert struct.unpack_from("<q", shared)[0] == 0
        reply = viewer.command(command, sceneRevision=revision, **fields)
        image = mapped_frame(shared, reply, size, size)
    assert view(before) == view(viewer.state())
    return image


def run(executable, root, output):
    output.mkdir(parents=True, exist_ok=True)
    folder = root / "WorldOverhaul/vfx/infrastructure/content/lights/moscow_single_12/mid"
    instance = dict(id="lamp", model=str(folder / "streetlight.nmf"), material=str(folder / "streetlight.mtl"),
                    position=dict(x=0, y=10, z=0))
    marker = dict(id="editor_marker", type="sphere", position=dict(x=-3, y=20, z=0),
                  dimensions=dict(x=2, y=2, z=2), color=dict(r=1, g=0, b=1, a=1))
    glow = dict(id="bulb", style="lampGlow", texture="", position=dict(x=3.05, y=20.7, z=0),
                width=1.5, height=1.5, color=dict(r=1, g=.8, b=.5, a=1), strength=2)
    scene = dict(instances=[instance], primitives=[marker], billboards=[glow], layers=[], preserveView=True)
    plan = dict(centerX=0, centerZ=0, worldWidth=12.8)
    viewer = Viewer(executable, root, "--hidden", "--camera-mode", "Off")
    try:
        revision = viewer.command("replaceAssetScene", **scene)["roadSceneRevision"]
        viewer.command("setTime", hour=0)
        viewer.command("setEditorCamera", x=1.6, y=15.5, z=-19, yaw=0, pitch=0)
        top = capture(viewer, "captureLightTop", revision, 256, **plan)
        top.save(output / "top.png")
        alpha = top.getchannel("A")
        assert alpha.getextrema() == (0, 255), alpha.getextrema()
        box = alpha.getbbox()
        assert 68 <= box[2] - box[0] <= 77 and 5 <= box[3] - box[1] <= 11, box
        side = capture(viewer, "captureLightSide", revision, 512)
        side.save(output / "side.png")

        scene.update(primitives=[], billboards=[])
        revision = viewer.command("replaceAssetScene", **scene)["roadSceneRevision"]
        unlit = capture(viewer, "captureLightSide", revision, 512)
        # This is the bulb's projected position with the authored offset and the
        # camera above. Whole-frame subtraction also picks up the animated sky.
        bulb = (290, 76, 315, 99)
        brightness = [ImageStat.Stat(photo.crop(bulb).convert("L")).mean[0] for photo in (side, unlit)]
        assert brightness[0] > brightness[1] + 30, brightness
        assert top.tobytes() == capture(viewer, "captureLightTop", revision, 256, **plan).tobytes()

        instance["position"].update(x=1, z=2)
        revision = viewer.command("replaceAssetScene", **scene)["roadSceneRevision"]
        moved = capture(viewer, "captureLightTop", revision, 256, **plan).getchannel("A").getbbox()
        assert moved == (box[0] + 20, box[1] + 40, box[2] + 20, box[3] + 40), (box, moved)
        print(f"Top bounds {box}, translated bounds {moved}, mean bulb brightness on/off {brightness}.")
    finally:
        viewer.close()
        (output / "native-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(), args.game_root.resolve(), args.output.resolve())
