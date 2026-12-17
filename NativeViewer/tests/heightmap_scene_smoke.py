"""Check scene heightmap sampling, tree grounding, rejection rollback and rendering."""

import argparse
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid
from xml.etree import ElementTree

from mixed_scene_smoke import HiddenViewer, WIDTH, HEIGHT, look_at, mapped_frame
from playback_smoke import changed


SAMPLE = Path(__file__).with_name("mixed_scene.xml")
SAMPLES = ((-75, 75, 11.5), (0, 0, 19.0), (75, -75, 26.5))


def write_heightmap(path):
    from PIL import Image

    pixels = []
    for row in range(257):
        normalized_row = row / 256
        for column in range(257):
            normalized_x = column / 256
            pixels.append(round((0.6 * normalized_x + 0.4 * normalized_row) * 65535))
    image = Image.new("I;16", (257, 257))
    image.putdata(pixels)
    image.save(path, format="PNG")


def set_heightmap_world(tree, image_name):
    world = tree.getroot().find("world")
    world.attrib.clear()
    world.attrib.update(size="300", heightmap=image_name, minHeight="-6", maxHeight="24")


def check_heights(command, expected):
    for x, z, y in expected:
        result = command("getTerrainHeight", x=x, z=z)
        assert math.isclose(result["y"], y, abs_tol=0.01), (x, z, result, y)


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="heightmap-scene-", dir=output))
    print(f"Heightmap evidence {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)

    heightmap = work / "rise.png"
    write_heightmap(heightmap)
    heightmap_scene = work / "heightmap_scene.xml"
    tree = ElementTree.parse(SAMPLE)
    set_heightmap_world(tree, heightmap.name)
    vegetation = tree.getroot().find("vegetation")
    if vegetation is None:
        vegetation = ElementTree.SubElement(tree.getroot(), "vegetation")
    ElementTree.SubElement(vegetation, "tree", id="pine", type="pine2", x="-60", z="75")
    tree.write(heightmap_scene, encoding="utf-8", xml_declaration=True)

    rgb_image = work / "rgb.png"
    from PIL import Image
    Image.new("RGB", (2, 2), (128, 128, 128)).save(rgb_image, format="PNG")
    invalid = work / "rgb_heightmap_scene.xml"
    tree = ElementTree.parse(heightmap_scene)
    set_heightmap_world(tree, rgb_image.name)
    tree.write(invalid, encoding="utf-8", xml_declaration=True)

    flat = work / "flat_scene.xml"
    flat.write_text('<scene version="1"><world size="300"/></scene>', encoding="utf-8")

    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--scene", str(heightmap_scene),
                          "--camera-mode", "Off", "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        state = viewer.state()
        assert state["hidden"] and Path(state["scene"]["file"]).samefile(heightmap_scene), state["scene"]
        assert Path(state["scene"]["heightmap"]).samefile(heightmap), state["scene"]
        check_heights(command, SAMPLES)
        pine = next((item for item in state["roadTrees"] if item["id"] == "pine"), None)
        assert pine is not None, state["roadTrees"]
        assert math.isclose(pine["position"]["y"], 12.4, abs_tol=0.01), pine

        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label):
                look_at(viewer, (120, 115, -150), (0, 10, 0))
                for _ in range(3):
                    reply = command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / f"{label}.png")
                return image

            heightmap_frame = capture("01-heightmap")

            error = command("loadScene", expected=False, file=str(invalid))
            assert "grayscale PNG" in error["error"], error
            after_rejection = viewer.state()
            assert Path(after_rejection["scene"]["file"]).samefile(heightmap_scene), after_rejection["scene"]
            assert after_rejection["roadTrees"] == state["roadTrees"], after_rejection["roadTrees"]
            check_heights(command, SAMPLES)

            command("loadScene", file=str(flat))
            flat_state = viewer.state()
            assert Path(flat_state["scene"]["file"]).samefile(flat), flat_state["scene"]
            check_heights(command, tuple((x, z, 10.0) for x, z, _ in SAMPLES))
            flat_frame = capture("02-flat")
            pixels_changed = changed(heightmap_frame, flat_frame)
            print("Changed heightmap-to-flat pixels", pixels_changed, flush=True)
            assert pixels_changed > WIDTH * HEIGHT / 100, "Flat terrain did not visibly change the frame"
            command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS heightmap samples, grounded tree, RGB rejection rollback and flat-scene rendering.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
