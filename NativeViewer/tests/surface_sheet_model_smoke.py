"""Verify model-sheet framing, source paths, and distinct authored submaterials."""
import argparse
from itertools import groupby
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

from PIL import Image, ImageChops, ImageStat

from surface_sheet_smoke import (COLUMNS, difference, invoke, read_metadata, tile_origin,
                                verify_frame_metadata, verify_material)
from surface_sheet_uv_smoke import verify_texture_row, write_quadrants


POSES = (
    ("Front", (0, 1)), ("Front right", (1, 1)), ("Right", (1, 0)),
    ("Rear right", (1, -1)), ("Back", (0, -1)), ("Rear left", (-1, -1)),
    ("Left", (-1, 0)), ("Front left", (-1, 1)),
    ("Roof 45°", None), ("Roof 90°", None), ("Right", (1, 0)),
)
DAY_RIGHT, ROOF_45, ROOF_90, NIGHT_RIGHT = 2, 8, 9, 10


def photos(sheet):
    with Image.open(sheet) as image:
        x, y = tile_origin(4, 2)
        assert image.format == "PNG" and image.size == (x + 640 + 24, y + 400 + 42 + 24), (
            image.format, image.size)
        # The final cell holds all eleven HDR samples and the two phase labels.
        table = image.crop((x, y + 40, x + 640, y + 442)).convert("L")
        _, ink_rows = table.point(lambda value: 255 if value >= 135 else 0).getprojection()
        assert sum(1 for present, _ in groupby(ink_rows) if present) >= len(POSES) + 2, "Missing luminance rows"
        tiles = []
        for index in range(len(POSES)):
            row, column = divmod(index, COLUMNS)
            x, y = tile_origin(row + 1, column)
            tiles.append(image.crop((x, y, x + 640, y + 400)).convert("RGB"))
        return tiles


def material(work, name, bindings):
    mtl = work / (name + ".mtl")
    mtl.write_text("".join(
        f"$SUBMATERIAL {slot}\n$TEXTURE_MTL 0 {texture.name}\n$DIFFUSECOLOR 1 1 1 1\n"
        "$AMBIENTCOLOR 1 1 1 1\n$SPECULARCOLOR 0 0 0 1\n"
        for slot, texture in bindings) + "$END\n", encoding="ascii")
    return mtl


def override_mask(red, blue, threshold):
    red_change = ImageChops.subtract(red.getchannel("R"), blue.getchannel("R"))
    blue_change = ImageChops.subtract(blue.getchannel("B"), red.getchannel("B"))
    return ImageChops.darker(red_change, blue_change).point(lambda value: 255 if value >= threshold else 0)


def capture(viewer, model, mtl, name, work, root, env, *, submaterials, relative=False):
    model_arg, material_arg = (model.name, mtl.name) if relative else (model, mtl)
    path = invoke(viewer, ["--model", model_arg, material_arg, "--output", name, "--game-root", root], work, env)
    assert path == work / name, path
    manifest = read_metadata(path)
    assert manifest["schemaVersion"] == 1 and manifest["image"] == path.name, manifest
    assert Path(manifest["model"]).is_absolute() and Path(manifest["model"]).resolve() == model, manifest
    assert manifest["modelShaderProfile"] == "generic" and manifest["mirrorX"] is False
    verify_material(manifest["material"], mtl, submaterials, required_slots=(0,))
    frames = manifest["frames"]
    verify_poses(frames)
    return path, frames


def verify_poses(frames):
    assert len(frames) == len(POSES), len(frames)
    for index, (frame, (pose, direction)) in enumerate(zip(frames, POSES)):
        row, column = divmod(index, COLUMNS)
        assert (frame["sheetRow"], frame["sheetColumn"], frame["pose"]) == (row + 1, column, pose), frame
        verify_frame_metadata(frame, "night" if index == NIGHT_RIGHT else "day")
        assert frame["season"] == "grow" and frame["era"] == "mid", frame
        assert "streetlights" not in frame and "adaptedLuminanceMultiplier" not in frame["post"], frame
        camera = frame["camera"]
        x, z = camera["x"], camera["z"]
        radius = math.hypot(x, z)
        if direction is not None:
            length = math.hypot(*direction)
            assert radius > 0, (pose, camera)
            expected_x, expected_z = (axis / length for axis in direction)
            assert math.isclose(x / radius, expected_x, abs_tol=.001), (pose, camera, direction)
            assert math.isclose(z / radius, expected_z, abs_tol=.001), (pose, camera, direction)
            assert math.isclose(math.sin(camera["yawRadians"]), -expected_x, abs_tol=.001), (pose, camera)
            assert math.isclose(math.cos(camera["yawRadians"]), -expected_z, abs_tol=.001), (pose, camera)
        else:
            elevation = 45 if index == ROOF_45 else 90
            assert math.isclose(math.degrees(camera["pitchRadians"]), -elevation, abs_tol=.01), (pose, camera)
            assert (radius > 1 if index == ROOF_45 else radius < .001), (pose, camera)
    assert frames[DAY_RIGHT]["camera"] == frames[NIGHT_RIGHT]["camera"], "Day and night must share the right view."
    assert all(math.isclose(frame["camera"]["y"], frames[0]["camera"]["y"], abs_tol=.001)
               for frame in frames[:8]), "The compass views must share the same eye height."


def verify_failures(viewer, model, mtl, work, root, env):
    malformed = work / "malformed.nmf"
    malformed.write_bytes(b"Invalid NMF.")
    truncated = work / "truncated.nmf"
    truncated.write_bytes(model.read_bytes()[:512])
    empty = work / "empty.nmf"
    empty.write_bytes(struct.pack("<8sIII", b"fromObj\0", 0, 0, 20))
    cases = {
        "missing-model-file": ["--model", work / "missing.nmf", mtl],
        "missing-material-file": ["--model", model, work / "missing.mtl"],
        "swapped-extensions": ["--model", mtl, model],
        "missing-material-argument": ["--model", model],
        "malformed-model": ["--model", malformed, mtl],
        "truncated-model": ["--model", truncated, mtl],
        "empty-model": ["--model", empty, mtl],
        "ambiguous-mode": ["--model", model, mtl, "--road", mtl],
        "sheet-with-stdio": ["--model", model, mtl, "--stdio"],
        "retired-cube-mode": ["--cube", mtl],
        "road-with-vehicle-profile": ["--road", mtl, "--model-shader", "vehicle"],
        "invalid-sheet-profile": ["--model", model, mtl, "--model-shader", "sleeper"],
    }
    for label, args in cases.items():
        target = work / (label + ".png")
        try:
            diagnostic = invoke(viewer, [*args, "--output", target, "--game-root", root], work, env, success=False)
        except AssertionError as error:
            raise AssertionError(f"{label} did not fail cleanly") from error
        if label == "retired-cube-mode":
            assert "--model" in diagnostic, diagnostic
        assert not target.exists() and not target.with_suffix(".json").exists(), label


def verify_model_textures(path, diffuse, names):
    material_data = read_metadata(path)["material"]
    assert material_data["submaterialNames"] == names, material_data
    slots = material_data["slots"]
    assert [slot["bound"] for slot in slots[:3]] == [True, False, False], slots[:3]
    verify_texture_row(path, [diffuse])
    with Image.open(path) as image:
        for slot in (1, 2):
            x, y = tile_origin(0, slot)
            interior = image.crop((x + 16, y + 16, x + 624, y + 384)).convert("RGB")
            extrema = interior.getextrema()
            assert all(lo == hi and hi < 80 for lo, hi in extrema), (path, slot, extrema)


def verify_legacy_frame(viewer, model, mtl, work, root, env):
    target = work / "legacy single frame.png"
    result = subprocess.run(
        [viewer, "--model", model, "--material", mtl, "--hidden", "--frames", "12",
         "--capture-frame", target, "--width", "640", "--height", "400", "--game-root", root],
        cwd=work, env=env, capture_output=True, timeout=120, creationflags=subprocess.CREATE_NO_WINDOW)
    assert result.returncode == 0, result.stderr.decode("utf-8", errors="replace")
    with Image.open(target) as image:
        assert image.format == "PNG" and image.size == (640, 400), image.size


def verify_vehicle(viewer, work, root, env):
    wagon = root / "media_soviet/trains/russian_vagon_covered"
    model, mtl = wagon / "main.nmf", wagon / "material.mtl"
    loose = work / "loose wagon.nmf"
    shutil.copyfile(model, loose)
    for label, source, options in (("auto", model, []), ("forced", loose, ["--model-shader", "vehicle"])):
        sheet = invoke(viewer, ["--model", source, mtl, *options, "--out", label + ".png", "--game-root", root], work, env)
        metadata = read_metadata(sheet)
        assert metadata["modelShaderProfile"] == "vehicle" and metadata["mirrorX"] is True
        assert len(metadata["frames"]) == len(POSES)
    assert difference(photos(work / "auto.png")[DAY_RIGHT], photos(work / "forced.png")[DAY_RIGHT]) < 1

    # Compare the same camera with the existing explicit vehicle instance path.
    camera = dict(id=2, command="setCamera", x=17.3227, y=22.2108, z=.0169, yaw=-math.pi/2, pitch=-math.pi/6)
    vehicle = dict(id="wagon", model=str(model), material=str(mtl), shaderProfile="vehicle", mirrorX=True,
                   position=dict(x=0, y=10, z=0), rotation=dict(x=0, y=0, z=0))
    instance = dict(id=1, command="replaceModelInstances", instances=[vehicle])
    for label, commands, options in (("reference", [instance, camera], []),
                                     ("standalone", [camera], ["--model", model, "--material", mtl])):
        startup = work / (label + ".jsonl")
        startup.write_text("".join(json.dumps(command) + "\n" for command in commands), encoding="utf-8")
        subprocess.run([viewer, "--game-root", root, "--hidden", "--frames", "12", "--width", "1600", "--height", "900",
                        "--lighting", "day", "--camera-mode", "Free", "--startup", startup, *options,
                        "--capture-frame", work / (label + ".png")], cwd=work, env=env, check=True,
                       timeout=120, creationflags=subprocess.CREATE_NO_WINDOW)
    with Image.open(work / "reference.png") as reference, Image.open(work / "standalone.png") as standalone:
        assert difference(reference.convert("RGB"), standalone.convert("RGB")) < .1, "Vehicle orientation mismatch"


def run(viewer, root, output):
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="surface-model-", dir=output))
    helipad = (Path(__file__).resolve().parents[2] /
               "BuildingEditor/Editor/Tests/fixtures/samples/samples/helipad.nmf").resolve(strict=True)
    model = work / "two-slot helipad.nmf"
    shutil.copyfile(helipad, model)
    lamp = (root / "media_soviet/paths/lampa.nmf").resolve(strict=True)
    lamp_mtl = (root / "media_soviet/paths/lampa.mtl").resolve(strict=True)
    input_assets = [helipad, model, lamp, lamp_mtl]
    original = {asset: asset.read_bytes() for asset in input_assets}

    red, blue = work / "red.dds", work / "blue.dds"
    write_quadrants(red, (64, 64), [(220, 25, 20), (140, 18, 32), (185, 40, 24), (230, 60, 28)])
    write_quadrants(blue, (64, 64), [(20, 36, 220), (24, 16, 145), (40, 30, 186), (24, 55, 230)])
    first = material(work, "red floor", [("floor", red), ("asphalt_light", blue)])
    second = material(work, "blue floor", [("floor", blue), ("asphalt_light", red)])
    lamp_override = material(work, "lamp override", [("lampy_dm_1Material", red)])
    env = os.environ.copy()

    sheet, helipad_frames = capture(viewer, model, first, "first model.png", work, root, env,
                                    submaterials=2, relative=True)
    swapped, _ = capture(viewer, model, second, "swapped slots.png", work, root, env, submaterials=2)
    lamp_sheet, lamp_frames = capture(viewer, lamp, lamp_override, "lamp.png", work, root, env, submaterials=1)
    # Isolate the executable so the recurring log check cannot affect another viewer.
    isolated = work / viewer.name
    shutil.copyfile(viewer, isolated)
    log = work / "c3d-viewer.html"
    log.write_bytes(b"previous run")
    folder = work / "new output folder"
    chosen = invoke(isolated, ["--out", folder, "--model", lamp, lamp_override, "--game-root", root], work, env)
    assert chosen == folder / (lamp.stem + "_sheet.png") and chosen.with_suffix(".json").is_file()
    contents = log.read_bytes()
    assert b"previous run" not in contents and contents.count(b"</html>") == 1
    assert list(work.glob("c3d-viewer*.html")) == [log]
    before = chosen.read_bytes()
    invoke(viewer, ["--model", lamp, lamp_override, "--output", folder, "--game-root", root], work, env, success=False)
    assert chosen.read_bytes() == before
    verify_model_textures(sheet, red, ["floor", "asphalt_light"])
    verify_model_textures(swapped, blue, ["floor", "asphalt_light"])
    verify_model_textures(lamp_sheet, red, ["lampy_dm_1Material"])

    normal, swapped_slots, lamp_photos = photos(sheet), photos(swapped), photos(lamp_sheet)
    for angle in (ROOF_45, ROOF_90):
        source = normal[angle]
        target = swapped_slots[angle]
        for a, b in ((source, target), (target, source)):
            mask = override_mask(a, b, 12)
            assert mask.histogram()[255] > 40, f"Both named slots must respond in day angle {angle}"
            left, top, right, bottom = mask.getbbox()
            assert 2 < left < right < mask.width - 2 and 2 < top < bottom < mask.height - 2, (
                "Rendered model reaches the tile edge", angle, mask.getbbox())
        assert difference(source, lamp_photos[angle]) > .5, ("Different NMFs look identical", angle)
    # The tall asymmetric lamp shows the difference between side angles and
    # makes the fixed Right day/night pair suitable for a pixel-level check.
    for angle in range(8):
        assert difference(lamp_photos[angle], lamp_photos[(angle + 1) % 8]) > .2, (
            "Adjacent model angles look identical", POSES[angle][0])
    day, night = (ImageStat.Stat(lamp_photos[index].convert("L")).mean[0] for index in (DAY_RIGHT, NIGHT_RIGHT))
    assert night < day * .85, ("Right night photo is not darker than the same view by day", day, night)
    assert all(a["camera"] != b["camera"] for a, b in zip(helipad_frames, lamp_frames)), (
        "The same framing was used for two differently shaped models.")

    verify_failures(viewer, model, first, work, root, env)
    verify_legacy_frame(viewer, lamp, lamp_mtl, work, root, env)
    verify_vehicle(viewer, work, root, env)
    assert all(asset.read_bytes() == contents for asset, contents in original.items())
    print(f"PASS model sheets, output paths, engine log, vehicle orientation, rejected inputs and frame capture. {work}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
