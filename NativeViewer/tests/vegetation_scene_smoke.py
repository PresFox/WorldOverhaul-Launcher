"""Render scenic road vegetation and check determinism, seasons and reload rollback."""

import argparse
import json
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid
from xml.etree import ElementTree

from mixed_scene_smoke import HiddenViewer, WIDTH, HEIGHT, look_at, mapped_frame
from playback_smoke import changed


SAMPLE = Path(__file__).with_name("vegetation_scene.xml")


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="vegetation-scene-", dir=output))
    print(f"Vegetation evidence {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    original = work / SAMPLE.name
    shutil.copyfile(SAMPLE, original)
    tree = ElementTree.parse(original)
    winter = work / "vegetation_scene_winter.xml"
    tree.find("world").set("season", "winter")
    tree.write(winter, encoding="utf-8", xml_declaration=True)
    bare = work / "vegetation_scene_bare.xml"
    tree = ElementTree.parse(original)
    tree.getroot().remove(tree.getroot().find("vegetation"))
    tree.write(bare, encoding="utf-8", xml_declaration=True)
    mown = work / "vegetation_scene_mown.xml"
    tree = ElementTree.parse(original)
    tree.find("vegetation").remove(tree.find("vegetation/grass"))
    tree.write(mown, encoding="utf-8", xml_declaration=True)
    invalid = work / "vegetation_scene_invalid.xml"
    tree = ElementTree.parse(original)
    tree.find("vegetation/tree").set("type", "__invalid_tree_type__")
    tree.write(invalid, encoding="utf-8", xml_declaration=True)
    garden = work / "vegetation_only.xml"
    garden.write_text('<scene><world size="96"/><vegetation>'
                      '<tree id="single" type="pine1" x="6" z="7"/>'
                      '<grass id="lawn" radius="12" density="0.9" seed="41"/>'
                      '</vegetation></scene>', encoding="utf-8")

    viewer = HiddenViewer(isolated, root, root / "WorldOverhaul", "--scene", str(original),
                          "--camera-mode", "Off", "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        state = viewer.state()
        assert state["hidden"] and Path(state["scene"]["file"]).samefile(original), state["scene"]
        trees = state["roadTrees"]
        assert state["scene"]["trees"] == len(trees) == 47, len(trees)
        assert {item["id"] for item in trees} >= {"named_pine", "named_topol", "pine_grove:1", "mixed_grove:1"}
        assert {item["type"] for item in state["roadTrees"]} == {"pine1", "pine2", "strom", "topol"}
        assert state["scene"]["grassPatches"] == 1
        assert len(state["traffic"]) == 1 and state["traffic"][0]["id"] == "road_kmz"

        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label, scene_file, position, target):
                # Set a fixed clock before each render so particle animation does
                # not masquerade as a vegetation difference.
                command("seek", frame=270)
                look_at(viewer, position, target)
                for _ in range(3):
                    reply = command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / f"{label}.png")
                sampled = viewer.state()
                assert Path(sampled["scene"]["file"]).samefile(scene_file)
                (work / f"{label}.json").write_text(json.dumps(sampled, indent=2), encoding="utf-8")
                return image, sampled

            overview = ((13, 61, -60), (-16, 10, -5))
            low_grass = ((-27, 12.2, 0), (-16.5, 11.4, -15))
            capture("01-road-and-groves", original, *overview)
            grass, _ = capture("02-low-foreground-grass", original, *low_grass)
            capture("02b-roadside", original, (-10, 11.6, -33), (-19, 11.5, -6))
            capture("02c-roadside", original, (-13, 12.5, 2), (-19, 11.3, -17))
            command("loadScene", file=str(mown))
            no_grass, bare_state = capture("03-same-camera-without-grass", mown, *low_grass)
            assert bare_state["scene"]["grassPatches"] == 0
            lower = (0, HEIGHT * 3 // 4, WIDTH, HEIGHT)
            pixels = changed(grass.crop(lower), no_grass.crop(lower), threshold=10)
            print("Changed foreground pixels", pixels, flush=True)
            assert pixels > 3000, pixels

            command("loadScene", file=str(original))
            _, replay_state = capture("04-deterministic-reload", original, *overview)
            assert replay_state["roadTrees"] == trees, "Tree placement changed on reload"
            command("loadScene", file=str(winter))
            winter_image, winter_state = capture("05-winter", winter, *low_grass)
            assert winter_state["scene"]["season"] == "winter", winter_state["scene"]
            command("setSeason", season="harvest")
            harvest, _ = capture("06-harvest", winter, *low_grass)
            assert changed(grass, winter_image) > 50000 and changed(grass, harvest) > 10000

            before = viewer.state()
            error = command("loadScene", expected=False, file=str(invalid))
            assert "__invalid_tree_type__" in error["error"], error
            after = viewer.state()
            for key in ("scene", "roadTrees", "modelInstances", "traffic", "camera"):
                assert before[key] == after[key], key
            command("loadScene", file=str(bare))
            cleared = viewer.state()
            assert cleared["scene"]["trees"] == cleared["scene"]["grassPatches"] == 0
            assert cleared["roadTrees"] == [], cleared["roadTrees"]
            command("loadScene", file=str(garden))
            _, only = capture("07-vegetation-only", garden, (0, 13, -19), (1, 11, 0))
            assert only["scene"]["trees"] == only["scene"]["grassPatches"] == 1
            assert only["roadTrees"][0]["position"] == {"x": 6, "y": 10, "z": 7}
            assert only["scene"]["roads"] == only["scene"]["railways"] == 0

            # A flat world and level camera keep all ground shadows below the
            # horizon. This catches missing distant foliage even if shadows draw.
            skyline = work / "skyline.xml"
            skyline.write_text('<scene><world size="2400" season="grow" timeOfDay="12:00"/>'
                               '<vegetation><tree id="offscreen" type="pine1" x="-900" z="-920"/>'
                               '</vegetation></scene>', encoding="utf-8")
            command("loadScene", file=str(skyline))
            command("setCamera", fov=10)
            row = [{"id": f"tree{i}", "type": "topol" if i % 2 else "pine1",
                    "position": {"x": (i - 5) * 7, "y": 0, "z": 500}} for i in range(11)]
            sky = (WIDTH // 4, HEIGHT // 4, WIDTH * 3 // 4, HEIGHT // 2 - 5)
            for distance in (300, 600, 1000):
                eye, target = (0, 12, 500 - distance), (0, 12, 500)
                clear, _ = capture(f"sky-{distance}", skyline, eye, target)
                command("replaceTrees", trees=row)
                wooded, _ = capture(f"trees-{distance}", skyline, eye, target)
                pixels = changed(clear.crop(sky), wooded.crop(sky), threshold=40)
                print(f"Foliage at {distance} m: {pixels} sky pixels changed", flush=True)
                assert pixels > 800, (distance, pixels)
                command("clearTrees")
            command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS vegetation placement, grove count, deterministic reload, green grass, seasons, clearing and invalid rollback.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
