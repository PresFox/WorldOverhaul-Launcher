"""Verify named road comparisons, including all photographs and their replacement on rerun."""
import argparse
from itertools import combinations
import math
import os
from pathlib import Path
import re
import subprocess
import tempfile

from PIL import Image, ImageOps

from surface_sheet_smoke import (PHASES, ROAD_POSES, difference, invoke, read_metadata,
                                road_tile_origin, verify_frame_metadata, verify_sheet_layout,
                                verify_sheet_metadata)


POSES = ("plan", "three_quarter", "grazing")
FRAME_SIZE = (2560, 1600)
TILE_SIZE = (640, 480)
SAMPLE_SIZE = (96, 72)


def read_png(path, size):
    with Image.open(path) as image:
        assert image.format == "PNG" and image.size == size, (path, image.format, image.size)
        return image.convert("RGB")


def check_standalone_capture(viewer, root, work):
    size = (320, 200)
    args = [viewer, "--game-root", root, "--hidden", "--frames", "3",
            "--width", str(size[0]), "--height", str(size[1])]
    png = work / "frame.png"
    subprocess.run([*args, "--phase", "day", "--capture-frame", png],
                   cwd=work, check=True, capture_output=True, timeout=60)
    read_png(png, size)
    record = read_metadata(png)
    assert record["image"] == png.name
    verify_frame_metadata(record, "day")
    # This clock moment is halfway through the sunset-to-night transition.
    blend = work / "blend.png"
    subprocess.run([*args, "--time", "20.625", "--capture-frame", blend],
                   cwd=work, check=True, capture_output=True, timeout=60)
    record = read_metadata(blend)
    verify_frame_metadata(record, None)
    assert record["fade"]["file"] and abs(record["fade"]["factor"] - 0.5) < 0.001, record["fade"]
    for extension in ("jpg", "jpeg"):
        jpeg = work / f"unsupported-{extension}.{extension}"
        rejected = subprocess.run([*args, "--capture-frame", jpeg], cwd=work, capture_output=True, timeout=30)
        assert rejected.returncode != 0 and not jpeg.exists() and not jpeg.with_suffix(".json").exists(), jpeg


def verify_comparison_light(lighting, frames):
    assert set(lighting) == set(PHASES)
    for row, phase in enumerate(PHASES):
        assert set(lighting[phase]) == set(POSES)
        for col, pose in enumerate(POSES):
            shot = lighting[phase][pose]
            frame = frames[row * len(POSES) + col]
            assert set(shot) == {"flags", "width", "height", "world", "light", "post", "hdr",
                                 "shaderFloats", "shaderVectors", "shaderDisabled"}, (phase, pose, shot.keys())
            assert (shot["width"], shot["height"]) == FRAME_SIZE
            flags = {"LIGHTING", "LIGHTING_IS_WEATHER", "CUSTOM_VALUES", "POST_EFFECT", "HDR"}
            if frame["light"]["fogOverride"]:
                flags.add("FOG_OVERRIDE")
            assert set(shot["flags"]) == flags, shot["flags"]
            world = {"year": None, "dayOfYear": None, "dayTime": 60 * (frame["cycleDate"] % 1),
                     "weatherPreset": (1, 0, 1, 2)[row], "darkness": frame["darkness"],
                     "groundDryness": None, "temperature": None, "windSpeed": None, "snowing": None,
                     "season": 1, "seasonProgress": 0}
            assert shot["world"] == world, (phase, pose, shot["world"])
            assert shot["light"] == {k: v for k, v in frame["light"].items() if k != "previewFogOverride"}
            for field in ("shaderFloats", "shaderVectors", "shaderDisabled"):
                assert shot[field] == frame[field], (phase, pose, field)
            hdr = shot["hdr"]
            assert set(hdr) == {"measuredLuminance", "adaptedLuminance", "exposure"}, hdr
            post = frame["post"]
            for field in ("measuredLuminance", "adaptedLuminance"):
                assert hdr[field] == post[field], (phase, pose, field)
            # Comparison JSON follows the game schema. The per-frame sidecar
            # also records viewer-only diagnostics for the HDR correction.
            post_fields = ("middleGray", "bloomScale", "brightThreshold", "brightOffset",
                           "volumeFog", "smoothParticles", "heatParticles")
            assert shot["post"] == {key: post[key] for key in post_fields}
            assert math.isclose(hdr["exposure"], post["middleGray"] / hdr["measuredLuminance"], rel_tol=1e-6), hdr


def verify_comparison_material(record, material, directory, root):
    assert set(record) == {"card", "lookup", "manager", "main", "sub", "materials"}, record.keys()
    assert record["card"] == directory.name and record["lookup"] == "viewer.road.materials", record
    # This smoke uses an arbitrary folder name, unrelated to a registered card.
    assert record["manager"] in (None, 0) and record["main"] is None and record["sub"] is None, record
    assert len(record["materials"]) == 1, record
    captured = record["materials"][0]
    assert set(captured) == {"file", "native", "submaterialCount", "submaterials", "diffuse", "ambient",
                             "specular", "specularPower", "textures", "customFloats"}, captured.keys()

    def check_asset(file, native, source):
        assert re.fullmatch(r"0x[0-9A-F]+", native) and int(native, 16) > 0, native
        if source:
            path = Path(source).resolve()
            if path.is_relative_to(root):
                expected = Path(os.path.relpath(path, root / "media_soviet")).as_posix()
            else:
                expected = path.as_posix()
            assert file == expected, (file, expected)

    check_asset(captured["file"], captured["native"], material["sourceFile"])
    assert captured["submaterialCount"] == material["submaterialCount"]
    assert captured["submaterials"] == [material["submaterialName"]]
    for key in ("diffuse", "ambient", "specular"):
        assert captured[key] == material[key + "Color"], (key, captured[key])
    assert captured["specularPower"] == material["specularPower"]
    assert isinstance(captured["customFloats"], list)
    custom = {entry["name"]: entry["value"] for entry in captured["customFloats"]}
    assert custom == material["customFloats"] and len(custom) == len(captured["customFloats"])

    slots = [slot for slot in material["slots"] if slot["bound"] and slot["slot"] < 40]
    assert [texture["slot"] for texture in captured["textures"]] == [slot["slot"] for slot in slots]
    for texture, slot in zip(captured["textures"], slots):
        assert set(texture) == {"file", "native", "slot", "format", "width", "height", "widthInMemory", "heightInMemory"}
        check_asset(texture["file"], texture["native"], slot["sourceFile"])
        for field in ("format", "width", "height", "widthInMemory", "heightInMemory"):
            native_key = "c3d" + field[0].upper() + field[1:]
            assert texture[field] == slot[native_key], (field, texture, slot)
        assert texture["widthInMemory"] is None and texture["heightInMemory"] is None, texture


def verify(directory, preserved, material, root, *, divided, lights_enabled):
    samples = {}
    sheet_path = directory / "viewer_sheet.png"
    paths = {sheet_path, sheet_path.with_suffix(".json")}
    with Image.open(sheet_path) as source:
        verify_sheet_layout(source, TILE_SIZE[1])
        sheet = source.convert("RGB")
    records = verify_sheet_metadata(sheet_path, ROAD_POSES, material, root, divided=divided, lights_enabled=lights_enabled)
    light_path = directory / "viewer_light.json"
    material_path = directory / "viewer_material.json"
    paths.update((light_path, material_path))
    verify_comparison_light(read_metadata(light_path), records)
    verify_comparison_material(read_metadata(material_path), read_metadata(sheet_path)["material"], directory, root)
    for row, phase in enumerate(PHASES, start=1):
        for col, pose in enumerate(POSES):
            path = directory / f"viewer_{pose}_{phase}.png"
            paths.update((path, path.with_suffix(".json")))
            record = read_metadata(path)
            assert record == records[(row - 1) * len(POSES) + col], path
            assert record["image"] == path.name, (path, record["image"])
            frame = read_png(path, FRAME_SIZE)
            expected = ImageOps.fit(frame, SAMPLE_SIZE, Image.Resampling.LANCZOS)
            x, y = road_tile_origin(row - 1, col, TILE_SIZE[1])
            tile = sheet.crop((x, y, x + TILE_SIZE[0], y + TILE_SIZE[1]))
            actual = tile.resize(SAMPLE_SIZE, Image.Resampling.LANCZOS)
            assert difference(expected, actual) < 4.0, f"{path.name} differs from its sheet tile"
            samples[pose, phase] = expected

    for (first, left), (second, right) in combinations(samples.items(), 2):
        assert difference(left, right) > 0.5, f"Duplicate photographs for {first} and {second}"

    assert set(directory.iterdir()) == paths | preserved.keys(), sorted(directory.iterdir())
    assert all(path.read_bytes() == data for path, data in preserved.items()), "Unrelated comparison file was changed"
    return paths


def run(viewer, root, material):
    comparisons = root / "WorldOverhaul/comparison"
    comparisons.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="road-check-", dir=comparisons) as temporary:
        folder = Path(temporary)
        preserved = {folder / "game_plan_day.jpg": b"independent game capture"}
        for path, data in preserved.items():
            path.write_bytes(data)
        # One-off road tests use the default heading. An oblique named run
        # also checks pole stations and lamp offsets in both world axes.
        args = ["--road", material, "--name", folder.name, "--game-root", root, "--road-heading", "35"]
        with tempfile.TemporaryDirectory() as working:
            check_standalone_capture(viewer, root, Path(working))
            for flags in ([], ["--no-divider", "--no-lights"]):
                result = invoke(viewer, args + flags, Path(working), os.environ)
                assert result == folder / "viewer_sheet.png", result
                files = verify(folder, preserved, material, root,
                               divided="--no-divider" not in flags, lights_enabled="--no-lights" not in flags)
                if not flags:
                    # Deterministic renders may match byte for byte. Seed every destination
                    # with a marker so the second pass must actually replace each one.
                    for path in files:
                        path.write_bytes(b"prior capture")
                    # The initial run had no game JSON. Include unrelated game
                    # JSON on the rerun and require it to survive unchanged.
                    for name in ("game_material.json", "game_lightning.json"):
                        path = folder / name
                        preserved[path] = b'{"independent":true}'
                        path.write_bytes(preserved[path])
                    # A Windows CRT reader permits the backup copy but denies
                    # replacing the file. This exercises rollback after preflight.
                    blocked = folder / "viewer_light.json"
                    with blocked.open("rb"):
                        reason = invoke(viewer, args, Path(working), os.environ, success=False)
                    assert "Cannot publish comparison render" in reason, reason
                    assert set(folder.iterdir()) == files | preserved.keys()
                    assert all(path.read_bytes() == b"prior capture" for path in files)
                    assert all(path.read_bytes() == data for path, data in preserved.items())
    print("PASS named road photographs, material and lighting JSON, protected game files and transactional replacement")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--material", type=Path)
    options = parser.parse_args()
    game = options.game_root.resolve(strict=True)
    mtl = options.material or game / "media_soviet/paths/road1_nolines.mtl"
    run(options.viewer.resolve(strict=True), game, mtl.resolve(strict=True))
