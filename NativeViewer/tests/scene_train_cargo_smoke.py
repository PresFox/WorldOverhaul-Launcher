"""Compare a moving XML freight train with the same five wagons empty. Requires Pillow."""
import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid
import xml.etree.ElementTree as ET

from footpath_icon_hidden_smoke import project_to_crop
from mixed_scene_smoke import HiddenViewer, mapped_frame
from playback_smoke import changed


WIDTH, HEIGHT = 1920, 1080


def write_scene(path, loaded):
    scene = ET.parse(Path(__file__).with_name("loaded_train.xml"))
    train = scene.find("vehicles/vehicle")
    train.attrib.update(volume="0", particles="false")
    if not loaded:
        train.set("fill", "0")
        for car in train.findall("wagon"):
            if car.get("cargo"):
                car.set("fill", "0")
    scene.write(path, encoding="utf-8", xml_declaration=True)


def take(viewer, shared, work, loaded):
    label = "loaded" if loaded else "empty"
    scene = work / (label + ".xml")
    write_scene(scene, loaded)
    cmd = viewer.command
    cmd("loadScene", file=str(scene))
    cmd("setPlaybackClock", fps=30, frame=0)
    start = viewer.state()["vehicleMotion"]["bodies"]
    cmd("seek", frame=150)
    state = viewer.state()
    actor, = state["traffic"]
    assert actor["id"] == "freight" and actor["bodyCount"] == 6 and actor["speedKmh"] > 0, actor
    bodies = state["vehicleMotion"]["bodies"]
    cars = [b for b in bodies if b["kind"] == "body"]
    assert len(cars) == 6
    for _ in range(3):
        frame = cmd("captureEditorFrame")
    image = mapped_frame(shared, frame, WIDTH, HEIGHT).convert("RGB")
    image.save(work / (label + ".png"))
    motion = frame["vehicleMotion"]
    (work / (label + ".json")).write_text(json.dumps(motion, indent=2), encoding="utf-8")
    assert frame["playback"]["frame"] == 150 and motion["bodies"] == bodies
    dz = cars[0]["position"]["z"] - start[0]["position"]["z"]
    assert abs(dz) > 5, "Train stayed at the start"
    for before, after in zip(start, bodies, strict=True):
        assert after["visible"] and math.isclose(after["position"]["z"] - before["position"]["z"], dz, abs_tol=.002)
    loads = [b for b in bodies if b["kind"] == "cargo"]
    expected = [("gravel", 1)] * 2 + [("coal", .5)] * 2 if loaded else []
    assert actor["loadCount"] == len(expected), actor
    assert [(b["cargo"], b["fill"]) for b in loads] == expected, loads
    for wagon, load in zip(cars[1:], loads):
        assert bodies[load["parent"]] == wagon, load
        assert Path(load["model"]).name == load["cargo"] + "_vehicle.nmf", load
        assert load["position"]["y"] > wagon["position"]["y"], load
    return image, frame["camera"], cars, loads


def run(executable, game, output):
    assert not output.is_relative_to(game)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="train-cargo-", dir=output))
    print("Evidence", work, flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    viewer = HiddenViewer(isolated, game, game / "WorldOverhaul", "--camera-mode", "Off",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)
            loaded, camera, cars, loads = take(viewer, shared, work, True)
            empty, same_camera, empty_cars, _ = take(viewer, shared, work, False)
            viewer.command("setFrameStream", name="")
        assert same_camera == camera
        assert [b["position"] for b in cars] == [b["position"] for b in empty_cars]
        # Compare each moving bed independently. Undo the helper's square centre crop.
        for load in loads:
            px, py = project_to_crop(load["position"], camera, WIDTH, HEIGHT, HEIGHT)
            px, py = round(px) + (WIDTH - HEIGHT) // 2, round(py)
            assert 75 < px < WIDTH - 75 and 35 < py < HEIGHT - 35, (px, py)
            box = px - 75, py - 35, px + 75, py + 35
            pixels = changed(loaded.crop(box), empty.crop(box), threshold=10)
            assert pixels >= 60, (load["cargo"], load["parent"], pixels)
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0
    print("PASS two full gravel wagons, two half coal wagons and an empty wagon in motion.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
