"""Run the one-shot CLI on installed native asphalt and WorldOverhaul timber surfaces."""
import argparse
from itertools import combinations, groupby
import json
import math
import os
from pathlib import Path
import shlex
import subprocess
import tempfile

from PIL import Image, ImageChops, ImageFilter, ImageStat


PHASES = ("dawn", "day", "dusk", "night")
ROWS, COLUMNS = len(PHASES), 3
DAY_ROW, NIGHT_ROW = PHASES.index("day"), PHASES.index("night")
MIN_SHEET_WIDTH = 3680
ROAD_POSES = ("Plan view", "Three-quarter view", "Grazing detail")
LANE_WIDTH, DIVIDER_WIDTH = 4.6, 0.5
ROAD_HALF_WIDTH = LANE_WIDTH + DIVIDER_WIDTH / 2


def read_metadata(image):
    return json.loads(image.with_suffix(".json").read_text(encoding="utf-8"))


def verify_frame_metadata(frame, phase):
    assert frame["schemaVersion"] == 1 and frame["phase"] == phase, (phase, frame)
    camera = frame["camera"]
    assert all(math.isfinite(camera[key]) for key in ("x", "y", "z", "yawRadians", "pitchRadians")), camera
    light = frame["light"]
    assert light["file"] and isinstance(light["isWeather"], bool), light
    for key in ("sunDiffuse", "sunAmbient", "sunSpecular", "fogColor"):
        rgba = light[key]
        assert len(rgba) == 4 and all(math.isfinite(x) for x in rgba), (key, rgba)
    direction = light["sunDirection"]
    assert len(direction) == 3 and math.isclose(math.hypot(*direction), 1, abs_tol=1e-4), direction
    if phase == "dawn":
        assert direction[0] > 0, direction
    if phase == "dusk":
        assert direction[0] < 0, direction
    if phase is not None:
        assert "fade" not in frame, frame.get("fade")
    for endpoint in ("source", "destination"):
        weather = frame["weather"][endpoint]
        assert weather["fileReadable"] and weather["file"] and weather["authoredFile"], weather
    floats, vectors = frame["shaderFloats"], frame["shaderVectors"]
    assert all(math.isfinite(floats[key]) for key in ("POST_MiddleGray", "POST_Saturation")), floats
    emissive = vectors["EMISSIVE_Lights"]
    assert len(emissive) == 4 and all(math.isfinite(x) for x in emissive), emissive
    assert frame["shaderValueSource"], frame
    disabled = frame["shaderDisabled"]
    assert disabled is None or (isinstance(disabled, list) and all(isinstance(x, str) for x in disabled)), disabled
    post = frame["post"]
    for key in ("middleGray", "bloomScale", "brightThreshold", "brightOffset"):
        assert math.isfinite(post[key]), (key, post[key])
    for key in ("volumeFog", "smoothParticles", "heatParticles"):
        assert isinstance(post[key], bool), (key, post[key])
    for key in ("measuredLuminance", "adaptedLuminance"):
        assert post[key] is not None and math.isfinite(post[key]) and post[key] > 0, (key, post[key])
    graphics = frame["graphics"]
    for key in ("multiRenderTarget", "fxaa", "ssao", "ssaoHighQuality", "vsync"):
        assert isinstance(graphics[key], bool), (key, graphics[key])
    assert type(graphics["dofQuality"]) is int and math.isfinite(graphics["dofRange"]), graphics
    assert graphics["sceneColorSampleCount"] >= 1, graphics


def verify_material(material, source, submaterials=1, *, required_slots=(0, 1, 2)):
    assert Path(material["sourceFile"]).resolve() == source.resolve(), (material["sourceFile"], source)
    assert material["nativeFileName"] and material["submaterialName"], material
    assert material["submaterialIndex"] == 0 and material["submaterialCount"] == submaterials, material
    for key in ("diffuseColor", "specularColor", "ambientColor"):
        assert len(material[key]) == 4 and all(math.isfinite(x) for x in material[key]), material[key]
    assert math.isfinite(material["specularPower"]), material
    slots = material["slots"]
    assert [slot["slot"] for slot in slots] == list(range(41)), slots
    for slot in slots:
        assert isinstance(slot["bound"], bool), slot
        if slot["bound"]:
            assert slot["nativeFileName"] and isinstance(slot["fallback"], bool), slot
            assert slot["c3dWidthInMemory"] is None and slot["c3dHeightInMemory"] is None, slot
    for index in required_slots:
        slot = slots[index]
        assert slot["bound"] and Path(slot["sourceFile"]).is_file(), slot
        assert slot["width"] > 0 and slot["height"] > 0 and slot["mipLevels"] > 0, slot
        assert slot["dxgiFormat"] > 0 and slot["formatName"] and slot["cube"] is False, slot
    assert slots[0]["fallback"] is False, slots[0]
    # Match the sheet's selected submaterial against the original MTL, even
    # when native material and texture objects were loaded from temporary aliases.
    color_keys = {"$DIFFUSECOLOR": "diffuseColor", "$SPECULARCOLOR": "specularColor", "$AMBIENTCOLOR": "ambientColor"}
    in_submaterial = False
    for line in source.read_text(encoding="utf-8-sig").splitlines():
        fields = shlex.split(line, posix=False)
        if not fields:
            continue
        token = fields[0]
        if token == "$SUBMATERIAL":
            if in_submaterial:
                break
            assert fields[1].strip('"') == material["submaterialName"], (source, material)
            in_submaterial = True
        elif in_submaterial:
            if token == "$END":
                break
            if token in color_keys:
                values = material[color_keys[token]]
                assert all(math.isclose(float(v), actual, abs_tol=1e-5)
                           for v, actual in zip(fields[1:5], values)), (token, line, values)
            elif token == "$SPECULARPOWER":
                assert math.isclose(float(fields[1]), material["specularPower"], abs_tol=1e-5), (line, material)
            elif token in ("$TEXTURE", "$TEXTURE_MTL", "$TEXTURE_NOMIP", "$TEXTURE_NOMIP_MTL", "$TEXTURECUBE"):
                index = int(fields[1])
                if 0 <= index < len(slots):
                    slot = slots[index]
                    assert slot["bound"] and not slot["fallback"] and slot["authoredToken"] == token, (line, slot)
                    assert Path(slot["authoredReference"]) == Path(fields[2].strip('"')), (line, slot)
    assert in_submaterial, source


def verify_streetlights(views, root, half_width, *, lights_enabled):
    actual = views[0]["streetlights"]
    assert all(view["streetlights"] == actual for view in views), "Streetlights moved between poses"
    assert actual["powered"] is lights_enabled, actual
    expected_darkness = 1 if views[0]["phase"] == "night" else 0
    assert all(view["darkness"] == expected_darkness for view in views), views
    assert actual["groundLightDarkness"] == expected_darkness, (views[0]["phase"], actual)
    if not lights_enabled:
        assert actual["poles"] == [] and actual["lights"] == [], actual
        assert all(key not in actual for key in ("catalogId", "model", "material")), actual
        return
    catalogue = root / "WorldOverhaul/vfx/infrastructure/content/lights/lights.json"
    records = json.loads(catalogue.read_text(encoding="utf-8-sig"))["lights"]
    selected = next((entry for entry in records if entry.get("internal_name") == "moscow_single"), None)
    assert selected is not None, f"{catalogue}: missing Moscow single-arm streetlight"
    mid = selected["era"]["mid"]
    assert actual["catalogId"] == f"moscow_single_{selected['id']}", actual
    for key in ("model", "material"):
        path = Path(actual[key])
        expected = catalogue.parent / selected["asset_directory"] / mid[key]
        assert path.is_absolute() and path.resolve() == expected.resolve(strict=True), (path, expected)

    expected_poles = {(side, station) for side in (-1, 1) for station in range(-50, 51, 20)}
    assert len(actual["poles"]) == len(expected_poles), actual["poles"]
    # Camera right in the overhead view follows the road's increasing station.
    # Its perpendicular is positive lane X for any requested road heading.
    yaw = views[0]["camera"]["yawRadians"]
    along_x, along_z = math.cos(yaw), -math.sin(yaw)
    right_x, right_z = along_z, -along_x

    # Match in world space so a swapped pole order is harmless, while an
    # incorrect arm rotation, fixed white glow or missing second head fails.
    lights = list(actual["lights"])
    for pole in actual["poles"]:
        lateral = pole["x"] * right_x + pole["z"] * right_z
        along = pole["x"] * along_x + pole["z"] * along_z
        side = 1 if lateral > 0 else -1
        station = round(along)
        assert abs(lateral - side * half_width) < 0.001 and abs(along - station) < 0.001, (pole, lateral, along)
        assert (side, station) in expected_poles, ("Unexpected or duplicate pole", side, station)
        expected_poles.remove((side, station))
        inward_x, inward_z = -side * right_x, -side * right_z
        for lamp in mid["lamps"]:
            x = pole["x"] + inward_x * lamp["offset_x"] - inward_z * lamp["offset_z"]
            z = pole["z"] + inward_z * lamp["offset_x"] + inward_x * lamp["offset_z"]
            target = (x, pole["y"] + lamp["offset_y"], z)
            match = next((i for i, point in enumerate(lights)
                          if math.dist(target, (point["x"], point["y"], point["z"])) < 0.001
                          and math.isclose(lamp["radius"], point["radius"], abs_tol=1e-5)
                          and math.isclose(lamp.get("strength", 1), point["strength"], abs_tol=1e-5)
                          and lamp.get("color", [255, 255, 255]) == point["color"]), None)
            assert match is not None, (target, lamp, lights)
            lights.pop(match)
    assert not expected_poles, ("Missing poles", expected_poles)
    assert not lights, ("Unexpected lights", lights)


def divider_assets(root):
    directory = root / "WorldOverhaul/vfx/infrastructure/content/surfaces"
    records = json.loads((directory / "surfaces.json").read_text(encoding="utf-8-sig"))["surfaces"]
    (asphalt,) = [entry for entry in records if entry["internal_name"] == "asphalt_lane"]
    assets = directory / asphalt["asset_directory"]
    return assets / asphalt["material"], assets / asphalt["diffuse"]


def verify_road_lines(layout, enabled):
    if not enabled:
        assert "lines" not in layout, layout
        return
    lines = layout["lines"]
    assert len(lines) == 3, lines
    assert [line["style"] for line in lines] == ["solid", "dashed", "solid"], lines
    edge = layout["widthMeters"] / 2 - 0.15
    expected = ((0.15, -edge, 0, 0), (0.15, 0, 3, 6), (0.15, edge, 0, 0))
    for line, (width, center, stripe, gap) in zip(lines, expected):
        for key in ("widthMeters", "centerOffsetMeters", "stripeLengthMeters", "gapLengthMeters"):
            assert math.isfinite(line[key]), (key, line)
        assert math.isclose(line["widthMeters"], width, abs_tol=1e-5), line
        assert math.isclose(line["centerOffsetMeters"], center, abs_tol=1e-5), line
        assert math.isclose(line["stripeLengthMeters"], stripe, abs_tol=1e-5), line
        assert math.isclose(line["gapLengthMeters"], gap, abs_tol=1e-5), line


def verify_road_layout(manifest, source, root, *, divided=True, lines_enabled=False):
    frames = manifest["frames"]
    layout = frames[0]["roadLayout"]
    assert all(frame["roadLayout"] == layout for frame in frames), "Road layout changed between captures"
    half_width = ROAD_HALF_WIDTH if divided else LANE_WIDTH
    assert math.isclose(layout["widthMeters"], 2 * half_width, abs_tol=1e-5), layout
    assert layout["lengthMeters"] == 120, layout
    verify_road_lines(layout, lines_enabled)
    strips = layout["lanes"]
    kinds = ["lane", "divider", "lane"] if divided else ["lane", "lane"]
    assert [strip["kind"] for strip in strips] == kinds, strips
    def expected_repeat(width, diffuse):
        with Image.open(diffuse) as image:
            return width * image.height / image.width if image.format == "DDS" else 1.0

    sample_repeat = expected_repeat(LANE_WIDTH, manifest["material"]["slots"][0]["sourceFile"])
    offset = half_width - LANE_WIDTH / 2
    expected = [(LANE_WIDTH, -offset, source.name, 0, sample_repeat)]
    if divided:
        asphalt_mtl, asphalt_diffuse = divider_assets(root)
        rotation = 180 if source.resolve() == asphalt_mtl.resolve() else 0
        expected.append((DIVIDER_WIDTH, 0, asphalt_mtl.name, rotation, expected_repeat(DIVIDER_WIDTH, asphalt_diffuse)))
    expected.append((LANE_WIDTH, offset, source.name, 0 if divided else 180, sample_repeat))
    for index, (strip, (width, center, material, rotation, repeat)) in enumerate(zip(strips, expected)):
        assert strip["material"] == material and strip["textureRotationDegrees"] == rotation, (index, strip)
        for key, value in (("widthMeters", width), ("centerOffsetMeters", center),
                           ("longitudinalRepeatMeters", repeat),
                           ("longitudinalTexturePhase", (index * 0.6180339887498949) % 1)):
            assert math.isclose(strip[key], value, abs_tol=1e-5), (index, key, strip[key], value)


def verify_sheet_metadata(image, poses, source, root, *, divided=True, lights_enabled=True,
                          lines_enabled=False, heading_degrees=None, submaterials=1):
    manifest = read_metadata(image)
    assert manifest["schemaVersion"] == 1 and manifest["image"] == image.name, image
    verify_material(manifest["material"], source, submaterials,
                    required_slots=(0, 1, 2) if poses == ROAD_POSES else (0,))
    frames = manifest["frames"]
    assert len(frames) == ROWS * COLUMNS, (image, len(frames))
    if poses == ROAD_POSES:
        verify_road_layout(manifest, source, root, divided=divided, lines_enabled=lines_enabled)
    pose_luminance_differences = set()
    for row, phase in enumerate(PHASES):
        for col, pose in enumerate(poses):
            frame = frames[row * COLUMNS + col]
            assert (frame["sheetRow"], frame["sheetColumn"], frame["pose"]) == (row + 1, col, pose), frame
            verify_frame_metadata(frame, phase)
            if poses == ROAD_POSES and col == 0 and heading_degrees is not None:
                expected_yaw = math.radians(heading_degrees - 90)
                assert math.isclose(frame["camera"]["yawRadians"], expected_yaw, abs_tol=1e-4), frame["camera"]
            post = frame["post"]
            if poses == ROAD_POSES:
                factor = post["adaptedLuminanceMultiplier"]
                assert post["adaptedLuminanceCorrectionStatus"] == "applied", (phase, pose, post)
                assert post["adaptedLuminanceHistoryVerified"] is True, (phase, pose, post)
                assert factor > 0 and factor != 1
                assert math.isclose(post["nativeAdaptedLuminance"] * factor,
                                    post["adaptedLuminance"], rel_tol=1e-6), (phase, pose, post)
            else:
                assert "adaptedLuminanceMultiplier" not in post, (phase, pose, post)
            assert frame["season"] == "grow", frame
            assert frame["era"] == "mid", frame
        views = frames[row * COLUMNS:(row + 1) * COLUMNS]
        if poses == ROAD_POSES:
            for key in ("poles", "lights"):
                assert views[0]["streetlights"][key] == frames[0]["streetlights"][key], (phase, key)
            verify_streetlights(views, root, ROAD_HALF_WIDTH if divided else LANE_WIDTH, lights_enabled=lights_enabled)
        else:
            assert all("streetlights" not in view for view in views), (poses, phase)
        assert len({tuple(f["camera"][key] for key in ("x", "y", "z")) for f in views}) == COLUMNS, views
        for key in ("measuredLuminance", "adaptedLuminance"):
            if len({f["post"][key] for f in views}) > 1:
                pose_luminance_differences.add(key)
    assert pose_luminance_differences == {"measuredLuminance", "adaptedLuminance"}, (image, pose_luminance_differences)
    return frames


def tile_origin(row, column):
    return 24 + 656 * column, 72 + 458 * row


def verify_sheet_layout(image, tile_height=400):
    cell_height = tile_height + 42
    row_stride = cell_height + 16
    assert image.format == "PNG" and image.width >= MIN_SHEET_WIDTH, (image.format, image.size)
    assert image.height == 72 + (ROWS + 1) * row_stride + 8, image.size
    panels = []
    for row in range(ROWS + 1):
        x, y = tile_origin(0, COLUMNS)[0], 72 + row * row_stride
        # Ignore the panel frame. Several separate runs of text are required
        # so an outlined rectangle or just a row heading cannot pass.
        panel = image.crop((x + 8, y + 5, image.width - 32, y + cell_height - 5)).convert("L")
        ink = panel.point(lambda value: 255 if value >= 135 else 0)
        # Columns can wrap independently. Project only the first text column
        # when counting lines, then check that diagnostics span the panel.
        _, ink_rows = ink.crop((4, 36, 275, ink.height)).getprojection()
        lines = sum(1 for present, _ in groupby(ink_rows) if present)
        assert lines >= 5, (row, "missing diagnostics", lines)
        assert ink.getbbox()[2] > 640, (row, "missing diagnostic columns")
        panels.append(panel)
    for first, second in combinations(range(1, ROWS + 1), 2):
        delta = ImageChops.difference(panels[first], panels[second]).histogram()
        assert sum(delta[40:]) > 200, (first, second, "identical lighting diagnostics")


def invoke(viewer, arguments, cwd, env, success=True):
    # Keep stdin open: the one-shot command must exit on its own. File-backed
    # diagnostics also prevent a verbose renderer from blocking on a full pipe.
    with tempfile.TemporaryFile(dir=cwd) as stdout, tempfile.TemporaryFile(dir=cwd) as stderr:
        with subprocess.Popen([viewer, *arguments], cwd=cwd, env=env, stdin=subprocess.PIPE,
                              stdout=stdout, stderr=stderr, creationflags=subprocess.CREATE_NO_WINDOW) as process:
            try:
                code = process.wait(timeout=120)
            except subprocess.TimeoutExpired:
                process.kill()
                raise AssertionError(f"Surface sheet did not exit with stdin open: {arguments}")
        stdout.seek(0)
        stderr.seek(0)
        output = stdout.read().decode("utf-8").splitlines()
        diagnostic = stderr.read().decode("utf-8", errors="replace")
    if not success:
        assert code != 0 and not output and diagnostic.strip(), (code, output, diagnostic)
        return diagnostic
    assert code == 0, f"Viewer exited 0x{code & 0xffffffff:08x}: {diagnostic}"
    assert len(output) == 1, output
    path = Path(output[0])
    assert path.is_absolute() and path.is_file(), output
    return path


def samples(path, source, root):
    verify_sheet_metadata(path, ROAD_POSES, source, root)
    with Image.open(path) as image:
        verify_sheet_layout(image)
        rows = []
        for row in range(ROWS):
            cells = []
            for column in range(COLUMNS):
                # Sample only the middle of each 640 × 400 photograph, clear of
                # the captions, sky and framing, where the road surface appears.
                x, y = tile_origin(row + 1, column)  # First row contains the source textures.
                cell = image.crop((x + 160, y + 155, x + 480, y + 280)).convert("RGB")
                # Test only the road in the center, so a visible sky, lamp or
                # shoulder cannot hide a missing or completely dark surface.
                road = cell.crop((96, 25, 224, 95)).convert("L")
                light = ImageStat.Stat(road).mean[0]
                detail = ImageStat.Stat(ImageChops.difference(road, road.filter(ImageFilter.GaussianBlur(2)))).mean[0]
                assert light > 12 and detail > 0.6, (
                    f"{path}: unreadable road at row {row} column {column}: luminance {light:.1f}, detail {detail:.2f}")
                cells.append(cell.resize((128, 50), Image.Resampling.BOX))
            rows.append(cells)
        return rows


def difference(a, b):
    return sum(ImageStat.Stat(ImageChops.difference(a, b)).mean) / 3


def run(viewer, root, output):
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="surface-sheet-", dir=output))
    # Exercise C3D's short texture-path slots even when the test output is D:\qa.
    scratch = work / "render-temp".ljust(max(11, 113 - len(str(work))), "x")
    scratch.mkdir()
    env = dict(os.environ, TMP=str(scratch), TEMP=str(scratch))
    asphalt = (root / "media_soviet/paths/road1_nolines.mtl").resolve(strict=True)
    surfaces = root / "WorldOverhaul/vfx/infrastructure/content/surfaces"
    timber = next(surfaces.glob("corduroy_log_lane*/corduroy_log_lane.mtl")).resolve(strict=True)

    target = work / "native asphalt.png"
    first = invoke(viewer, ["--road", asphalt, "--out", target.name, "--game-root", root], work, env)
    assert first == target, (first, target)
    second = invoke(viewer, ["--road", timber, "--game-root", root], work, env)
    assert second != first
    native, mod = samples(first, asphalt, root), samples(second, timber, root)
    for name, rows in (("asphalt", native), ("timber", mod)):
        for row, cells in enumerate(rows):
            for a, b in combinations(range(COLUMNS), 2):
                assert difference(cells[a], cells[b]) > 1, f"{name}: duplicate angles {a}/{b} at {PHASES[row]}"
        for angle in range(COLUMNS):
            for a, b in combinations(range(ROWS), 2):
                assert difference(rows[a][angle], rows[b][angle]) > 1, f"{name}: duplicate {PHASES[a]}/{PHASES[b]} at angle {angle}"
        day, night = (ImageStat.Stat(rows[i][0].convert("L")).mean[0] for i in (DAY_ROW, NIGHT_ROW))
        assert night < 0.85 * day, f"{name}: expected a darker night plan view (day {day:.1f}, night {night:.1f})"
    material_delta = min(difference(native[row][angle], mod[row][angle])
                         for row in range(ROWS) for angle in range(COLUMNS))
    assert material_delta > 3, f"Both MTLs rendered the same surface ({material_delta:.2f})"

    # Reject conflicting flags before loading the engine or starting a named comparison.
    for options in (["--out"], ["--out", "a.png", "--output", "b.png"], ["--name", "test", "--out", "a.png"]):
        reason = invoke(viewer, ["--road", asphalt, "--game-root", work, *options], work, env, success=False)
        assert "--out " in reason, reason
        assert not (work / "a.png").exists() and not (work / "b.png").exists()

    protected = work / "existing.png"
    protected.write_bytes(b"pre-existing output")
    invoke(viewer, ["--road", asphalt, "--out", protected, "--game-root", root], work, env, success=False)
    assert protected.read_bytes() == b"pre-existing output" and not protected.with_suffix(".json").exists()
    sidecar_only = work / "occupied-sidecar.png"
    sidecar_only.with_suffix(".json").write_text("unrelated metadata", encoding="utf-8")
    invoke(viewer, ["--road", asphalt, "--output", sidecar_only, "--game-root", root], work, env, success=False)
    assert not sidecar_only.exists() and sidecar_only.with_suffix(".json").read_text(encoding="utf-8") == "unrelated metadata"
    missing = work / "failed.png"
    invoke(viewer, ["--road", work / "missing.mtl", "--output", missing, "--game-root", root], work, env, success=False)
    assert not missing.exists() and not missing.with_suffix(".json").exists()
    damaged_diffuse = work / "damaged.dds"
    damaged_diffuse.write_bytes(b"This file is present but has no texture image.")
    broken_mtl = work / "broken-surface.mtl"
    broken_mtl.write_text(f"$SUBMATERIAL road\n$TEXTURE_MTL 0 {damaged_diffuse.name}\n$END\n", encoding="ascii")
    broken_target = work / "broken-output.png"
    reason = invoke(viewer, ["--road", broken_mtl, "--output", broken_target, "--game-root", root],
                    work, env, success=False)
    assert "diffuse" in reason.lower(), reason
    assert not broken_target.exists()
    ambiguous = work / "unspecified-mode.png"
    reason = invoke(viewer, ["--surface-sheet", asphalt, "--output", ambiguous, "--game-root", root],
                    work, env, success=False)
    assert "--road" in reason and "--model" in reason and not ambiguous.exists(), reason

    # Explicit profile markings use the native road-line registry while the
    # adjoining-lane fixture, heading and streetlight omission stay independent.
    enabled_output = work / "road-lines.png"
    enabled = invoke(viewer, ["--road", asphalt, "--out", enabled_output.name, "--game-root", root,
                             "--enable", "lines", "--no-divider", "--no-lights", "--road-heading", "37"],
                    work, env)
    verify_sheet_metadata(enabled, ROAD_POSES, asphalt, root, divided=False, lights_enabled=False,
                          lines_enabled=True, heading_degrees=37)

    for arguments, expected_text in (
        (["--road", asphalt, "--enable", "--game-root", root], "--enable lines"),
        (["--road", asphalt, "--enable", "arrows", "--game-root", root], "--enable lines"),
        (["--model", work / "missing.nmf", asphalt, "--enable", "lines", "--game-root", root],
         "requires --road"),
    ):
        reason = invoke(viewer, arguments, work, env, success=False)
        assert expected_text in reason, (expected_text, reason)

    # Named comparison mode publishes the same line records to its sheet JSON.
    comparisons = root / "WorldOverhaul/comparison"
    comparisons.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="surface-lines-", dir=comparisons) as folder:
        comparison_sheet = invoke(viewer, ["--road", asphalt, "--name", Path(folder).name, "--game-root", root,
                                           "--enable", "lines", "--no-divider", "--no-lights",
                                           "--road-heading", "37"], work, env)
        verify_sheet_metadata(comparison_sheet, ROAD_POSES, asphalt, root, divided=False, lights_enabled=False,
                              lines_enabled=True, heading_degrees=37)
    print(f"PASS surface-sheet paths, exit, 3 angles x 4 lighting setups, visible native and external materials\n{first}\n{second}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
