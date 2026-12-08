"""Verify the road surface editor's live sample and one-shot native preview."""
import argparse
import math
import mmap
from pathlib import Path
import struct
import tempfile
import uuid

from PIL import Image, ImageChops

from api_smoke import Viewer


SIZE = 512
EDITOR_WIDTH, EDITOR_HEIGHT = 720, 280


def set_diffuse(material, filename):
    material.write_text(
        "$SUBMATERIAL sample\n"
        f"$TEXTURE_MTL 0 {filename}\n"
        "$TEXTURE 1 paths/blankspecular.dds\n$TEXTURE 2 paths/blankbump.dds\n"
        "$DIFFUSECOLOR 1 1 1 1\n$AMBIENTCOLOR 1 1 1 1\n"
        "$SPECULARCOLOR 0 0 0 1\n$SPECULARPOWER 8\n$END\n",
        encoding="ascii",
    )


def check_sample(state, material):
    sample = state["roadSurfacePreview"]
    assert Path(sample["material"]) == material, sample
    assert math.isclose(sample["widthMeters"], 9.2, abs_tol=.001), sample
    assert math.isclose(sample["lengthMeters"], 120, abs_tol=.001), sample
    lanes = sample["lanes"]
    assert len(lanes) == 2, sample
    for lane, center, rotation in zip(lanes, (-2.3, 2.3), (0, 180)):
        assert lane["kind"] == "lane" and Path(lane["material"]).name == material.name, lane
        assert math.isclose(lane["widthMeters"], 4.6, abs_tol=.001), lane
        assert math.isclose(lane["centerOffsetMeters"], center, abs_tol=.001), lane
        assert lane["textureRotationDegrees"] == rotation, lane
    assert len(state["surfaceLayers"]) == 2, state["surfaceLayers"]
    assert all(layer["shaderProfile"] == "road" for layer in state["surfaceLayers"]), state["surfaceLayers"]


def view(state):
    return {key: state[key] for key in ("camera", "cameraMode", "timeOfDay", "season", "environment")}


def mapped_frame(mapping, reply, width, height):
    seq, w, h, stride, request_id = struct.unpack_from("<qIII4xq", mapping)
    assert seq == reply["frameSequence"] and seq > 0 and seq % 2 == 0, reply
    assert (w, h, stride, request_id) == (width, height, 4 * width, reply["id"]), reply
    return Image.frombytes("RGBA", (width, height), mapping[64:], "raw", "BGRA")


def capture(viewer, state, stale_revision=None):
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    with mmap.mmap(-1, 64 + SIZE * SIZE * 4, tagname=name) as shared:
        if stale_revision is not None:
            viewer.command("captureRoadSurfacePreview", expected=False, name=name, size=SIZE,
                           sceneRevision=stale_revision)
            assert struct.unpack_from("<q", shared)[0] == 0, "A stale capture published pixels"
        reply = viewer.command("captureRoadSurfacePreview", name=name, size=SIZE,
                               sceneRevision=state["roadSceneRevision"])
        image = mapped_frame(shared, reply, SIZE, SIZE)
    after = viewer.state()
    assert (after["width"], after["height"]) == (state["width"], state["height"])
    assert view(after) == view(state), "Capturing changed the editor view"
    assert after["roadSceneRevision"] == state["roadSceneRevision"]
    camera = reply["captureCamera"]
    assert all(math.isfinite(camera[key]) for key in ("x", "y", "z", "yaw", "pitch")), camera
    return image, camera


def check_square_history(executable, game_root, material, expected):
    viewer = Viewer(executable, game_root, "--hidden", "--width", str(SIZE), "--height", str(SIZE),
                    "--road-surface-preview", str(material))
    try:
        initial = viewer.state()
        assert (initial["width"], initial["height"]) == (SIZE, SIZE)
        fresh, _ = capture(viewer, initial)
        assert fresh.tobytes() == expected.tobytes(), "Initial square and edited wide previews differ"

        # Render the edited scene at night to give the live renderer a different HDR history.
        set_diffuse(material, "red.png")
        viewer.command("setRoadSurfacePreview", material=str(material), preserveView=True)
        viewer.command("setTime", hour=23)
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + SIZE * SIZE * 4, tagname=name) as editor:
            viewer.command("setFrameStream", name=name, width=SIZE, height=SIZE)
            for _ in range(3):
                mapped_frame(editor, viewer.command("captureEditorFrame"), SIZE, SIZE)
            viewer.command("setFrameStream", name="")
        set_diffuse(material, "blue.png")
        viewer.command("setRoadSurfacePreview", material=str(material), preserveView=True)
        edited, _ = capture(viewer, viewer.state())
        assert edited.tobytes() == fresh.tobytes(), "Square capture depends on previous material or lighting"

        viewer.command("clearRoad")
        cleared = viewer.state()
        assert cleared["roadSurfacePreview"] is None and not cleared["surfaceLayers"], cleared
        with mmap.mmap(-1, 64 + SIZE * SIZE * 4, tagname=name) as unused:
            viewer.command("captureRoadSurfacePreview", expected=False, name=name, size=SIZE,
                           sceneRevision=cleared["roadSceneRevision"])
            assert unused[:] == bytes(len(unused)), "A non-surface scene published a preview"
    finally:
        viewer.close()


def run(executable, game_root):
    with tempfile.TemporaryDirectory(prefix="road-surface-preview-") as directory:
        material = Path(directory) / "draft.mtl"
        for name, color in (("red.png", (225, 15, 15)), ("blue.png", (15, 15, 225))):
            Image.new("RGB", (64, 64), color).save(material.parent / name)
        set_diffuse(material, "red.png")
        viewer = Viewer(executable, game_root, "--hidden", "--width", str(EDITOR_WIDTH), "--height", str(EDITOR_HEIGHT),
                        "--road-surface-preview", str(material))
        try:
            initial = viewer.state()
            assert (initial["width"], initial["height"]) == (EDITOR_WIDTH, EDITOR_HEIGHT)
            check_sample(initial, material)
            name = "Local\\WO-Building-" + uuid.uuid4().hex
            with mmap.mmap(-1, 64 + EDITOR_WIDTH * EDITOR_HEIGHT * 4, tagname=name) as editor:
                viewer.command("setFrameStream", name=name, width=EDITOR_WIDTH, height=EDITOR_HEIGHT)
                viewer.command("setCamera", x=8, y=18, z=-25, yaw=-.3, pitch=-.25)
                viewer.command("setTime", hour=15)
                live = viewer.state()
                assert live["camera"] != initial["camera"]
                mapped_frame(editor, viewer.command("captureEditorFrame"), EDITOR_WIDTH, EDITOR_HEIGHT)
                red, pose = capture(viewer, live)
                assert pose != live["camera"], "The saved preview used the editor's test pose"

                set_diffuse(material, "blue.png")
                refreshed = viewer.command("setRoadSurfacePreview", material=str(material), preserveView=True)
                current = viewer.state()
                check_sample(current, material)
                assert current["roadSceneRevision"] == refreshed["roadSceneRevision"] > live["roadSceneRevision"]
                assert view(current) == view(live), "Refreshing the draft reset the editor view"
                blue, second_pose = capture(viewer, current, stale_revision=live["roadSceneRevision"])
                mapped_frame(editor, viewer.command("captureEditorFrame"), EDITOR_WIDTH, EDITOR_HEIGHT)
                viewer.command("setFrameStream", name="")
            assert second_pose == pose, "The canonical photo composition changed on refresh"
            # Compare the same pixels on both renders. Terrain, sky and exposure changes
            # alone cannot turn a red road sample into a blue one at the same location.
            red_mask = ImageChops.subtract(red.getchannel("R"), red.getchannel("B"))
            blue_mask = ImageChops.subtract(blue.getchannel("B"), blue.getchannel("R"))
            road_mask = ImageChops.darker(red_mask, blue_mask)
            changed = sum(road_mask.histogram()[17:])
            assert changed > SIZE * SIZE * .005, f"Only {changed} pixels switched from red to blue"

            viewer.command("setRoadSurfacePreview", expected=False, material=str(material.with_name("missing.mtl")),
                           preserveView=False)
            retained = viewer.state()
            for key in ("roadSceneRevision", "roadSurfacePreview", "surfaceLayers"):
                assert retained[key] == current[key], f"Rejected material replaced {key}"
            assert view(retained) == view(current), "Rejecting an invalid material changed the editor view"
            saved, _ = capture(viewer, retained)
            saved_blue = ImageChops.subtract(saved.getchannel("B"), saved.getchannel("R"))
            retained_pixels = sum(ImageChops.darker(road_mask, saved_blue).histogram()[17:])
            assert retained_pixels >= .8 * changed, "The rejected draft removed the previously visible sample"
        finally:
            viewer.close()
        check_square_history(executable, game_root, material, blue)
    print("PASS road surface CLI, two-lane layout, in-place material refresh, camera and clock preservation, "
          "stale and cleared scene rejection, byte-identical square previews and invalid draft rollback")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True))
