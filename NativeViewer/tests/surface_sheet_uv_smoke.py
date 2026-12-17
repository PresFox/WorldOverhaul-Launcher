"""Verify final PNG road UVs with a known directional, non-square diffuse chart."""
import argparse
import math
import os
from pathlib import Path
import tempfile

from PIL import Image, ImageChops, ImageDraw, ImageStat

from surface_sheet_smoke import (DAY_ROW, NIGHT_ROW, DIVIDER_WIDTH, LANE_WIDTH, ROAD_HALF_WIDTH, ROAD_POSES,
                                divider_assets, invoke, read_metadata, road_tile_origin, tile_origin,
                                verify_road_layout, verify_sheet_layout, verify_sheet_metadata)


# Each number identifies the bright RGB channels of a swatch (R=1, G=2, B=4).
# The chart has no reflection, rotation, or shorter-period symmetry. Comparing
# chromatic channels survives native exposure and tone mapping without a golden PNG.
CHART = (
    (1, 2, 6, 5), (4, 6, 3, 1), (5, 3, 1, 2), (2, 4, 5, 6),
    (6, 5, 2, 4), (3, 1, 4, 5), (4, 2, 3, 6), (1, 3, 5, 2),
)
DIFFUSE_WIDTH, DIFFUSE_HEIGHT = 64, 128
PLAN_WIDTH, PLAN_HEIGHT = 640, 400


def make_fixture(directory, extension, chart):
    image = Image.new("RGB", (DIFFUSE_WIDTH, DIFFUSE_HEIGHT))
    draw = ImageDraw.Draw(image)
    for v, row in enumerate(chart):
        for u, code in enumerate(row):
            color = tuple(224 if code & bit else 16 for bit in (1, 2, 4))
            left = u * DIFFUSE_WIDTH // len(row)
            top = v * DIFFUSE_HEIGHT // len(chart)
            draw.rectangle((left, top, left + DIFFUSE_WIDTH // len(row) - 1,
                            top + DIFFUSE_HEIGHT // len(chart) - 1), fill=color)
    diffuse = directory / ("directional." + extension)
    if extension == "dds":
        image.save(diffuse, pixel_format="DXT1")
    else:
        image.save(diffuse)
    mtl = directory / (extension + "-chart.mtl")
    mtl.write_text(
        f"$SUBMATERIAL road\n$TEXTURE_MTL 0 {diffuse.name}\n"
        "$DIFFUSECOLOR 1 1 1 1\n$SPECULARCOLOR 0 0 0 1\n$AMBIENTCOLOR 1 1 1 1\n$END\n",
        encoding="ascii",
    )
    return mtl


def read_code(rgb):
    low, high = min(rgb), max(rgb)
    if high - low < 16:
        return 0
    return sum(bit for bit, channel in zip((1, 2, 4), rgb) if channel > (high + low) / 2)


def verify_texture_slots(sheet, textures):
    slots = read_metadata(sheet)["material"]["slots"]
    for slot, filename in enumerate(textures):
        with Image.open(filename) as source:
            binding = slots[slot]
            assert Path(binding["sourceFile"]).resolve() == filename.resolve(), (filename, binding)
            assert (binding["width"], binding["height"]) == source.size, (filename, source.size, binding)


def verify_texture_row(sheet, textures):
    # Model sheets still show the authored maps above the views.
    verify_texture_slots(sheet, textures)
    with Image.open(sheet) as image:
        for slot, filename in enumerate(textures):
            with Image.open(filename) as source:
                reference = source.convert("RGB")
            left, top = tile_origin(0, slot)
            scale = min(PLAN_WIDTH / reference.width, PLAN_HEIGHT / reference.height)
            width, height = round(reference.width * scale), round(reference.height * scale)
            x = left + (PLAN_WIDTH - width) // 2
            y = top + (PLAN_HEIGHT - height) // 2
            # Compare interior swatches with a separate decode of the real
            # source, including its DDS quantization. The asymmetry detects
            # swapped, mirrored, transposed and otherwise incorrect maps.
            for u in (0.08, 0.35, 0.61, 0.89):
                for v in (0.07, 0.31, 0.68, 0.94):
                    expected = reference.getpixel((int(u * reference.width), int(v * reference.height)))
                    actual = image.getpixel((x + int(u * width), y + int(v * height)))[:3]
                    assert max(abs(a - b) for a, b in zip(actual, expected)) <= 4, (
                        f"{sheet}: slot {slot} {filename.name} at {u}, {v}: got {actual}, expected {expected}")
            padding = []
            if width < PLAN_WIDTH - 16:
                padding.extend([(x - 5, top + PLAN_HEIGHT // 2), (x + width + 4, top + PLAN_HEIGHT // 2)])
            if height < PLAN_HEIGHT - 16:
                padding.extend([(left + PLAN_WIDTH // 2, y - 5), (left + PLAN_WIDTH // 2, y + height + 4)])
            for point in padding:
                assert max(image.getpixel(point)[:3]) < 80, f"{sheet}: expected dark slot {slot} padding at {point}"


def write_quadrants(path, size, colors):
    image = Image.new("RGB", size)
    for i, color in enumerate(colors):
        x, y = (i % 2) * size[0] // 2, (i // 2) * size[1] // 2
        image.paste(color, (x, y, x + size[0] // 2, y + size[1] // 2))
    image.save(path, pixel_format="DXT1")


def lamp_columns(sheet):
    frame = read_metadata(sheet)["frames"][DAY_ROW * 3]
    camera = frame["camera"]
    focal_length = PLAN_HEIGHT / (2 * math.tan(math.pi / 8))
    right_x, right_z = math.cos(camera["yawRadians"]), -math.sin(camera["yawRadians"])
    columns = set()
    for lamp in frame["streetlights"]["lights"]:
        depth = camera["y"] - lamp["y"]
        distance = (lamp["x"] - camera["x"]) * right_x + (lamp["z"] - camera["z"]) * right_z
        center = PLAN_WIDTH / 2 + distance * focal_length / depth
        # The lamp head and curved arm cover the road next to the light point.
        # Leave 0.4 m on either side when testing the underlying chart.
        margin = 0.4 * focal_length / depth
        columns.update(range(math.floor(center - margin), math.ceil(center + margin) + 1))
    return columns


def measure_wraps(plan, chart, repeat, phase, left_edge, pixels_per_meter, occluded):
    # At the second U swatch the last and first V colors differ. Locate their
    # actual transitions, then measure the repeat and phase from those pixels.
    u = 1.5 / len(chart[0])
    x = left_edge + LANE_WIDTH * ((u - left_edge / LANE_WIDTH) % 1)
    py = math.floor(PLAN_HEIGHT / 2 + x * pixels_per_meter)
    radius = max(2, round(pixels_per_meter * repeat / (2 * len(chart))))
    edges = []
    for cycle in range(math.ceil(44 / repeat + phase), math.floor(76 / repeat + phase) + 1):
        z = (cycle - phase) * repeat - 60
        predicted = math.floor(PLAN_WIDTH / 2 + z * pixels_per_meter)
        window = range(predicted - radius, predicted + radius + 1)
        if any(p in occluded for p in window):
            continue
        before = [p for p in window if read_code(plan.getpixel((p, py))) == chart[-1][1]]
        after = [p for p in window if read_code(plan.getpixel((p, py))) == chart[0][1]]
        # Native filtering can produce an intermediate hue. Bracket the
        # transition with the nearest unambiguous colors on opposing sides.
        brackets = [(b - a, (a + b + 1) / 2) for a in before for b in after if a < b]
        assert brackets, f"Missing V wrap at pixel {predicted}, {py}"
        transition = min(brackets)[1]
        station = 60 + (transition - PLAN_WIDTH / 2) / pixels_per_meter
        edges.append((cycle, station))
    assert len(edges) >= 2, "Need two unobstructed wraps to measure repeat"
    cycle_span = edges[-1][0] - edges[0][0]
    measured_repeat = (edges[-1][1] - edges[0][1]) / cycle_span
    measured_phase = sum(cycle - station / repeat for cycle, station in edges) / len(edges)
    assert abs(measured_repeat - repeat) * cycle_span * pixels_per_meter < 2, measured_repeat
    assert abs(measured_phase - phase) * repeat * pixels_per_meter < 1, measured_phase
    return measured_repeat, measured_phase


def plan_view(sheet, phase_row=DAY_ROW):
    with Image.open(sheet) as image:
        x, y = road_tile_origin(phase_row, 0)
        return image.crop((x, y, x + PLAN_WIDTH, y + PLAN_HEIGHT)).convert("RGB")


def measure_road_edges(first_plan, second_plan, pixels_per_meter, *, divided):
    # Only the sample lanes change. With a divider there are two occupied
    # intervals. In an undivided road they extend all the way to the centre.
    r, g, b = ImageChops.difference(first_plan, second_plan).split()
    difference = ImageChops.lighter(ImageChops.lighter(r, g), b)
    occupied = []
    for y in range(PLAN_HEIGHT):
        scan = difference.crop((40, y, PLAN_WIDTH - 40, y + 1))
        if sum(scan.histogram()[24:]) > scan.width * 0.38:
            occupied.append(y)
    measured = []
    for scanlines in ([y for y in occupied if y < PLAN_HEIGHT / 2],
                      [y for y in occupied if y >= PLAN_HEIGHT / 2]):
        assert scanlines and scanlines == list(range(scanlines[0], scanlines[-1] + 1)), "Missing or discontinuous sample lane"
        measured.extend((y - PLAN_HEIGHT / 2) / pixels_per_meter for y in (scanlines[0], scanlines[-1] + 1))
    half_width = ROAD_HALF_WIDTH if divided else LANE_WIDTH
    inner_edge = DIVIDER_WIDTH / 2 if divided else 0
    for edge, expected in zip(measured, (-half_width, -inner_edge, inner_edge, half_width)):
        assert abs(edge - expected) * pixels_per_meter <= 2, f"Measured road edge {edge:.3f} m, expected {expected:.3f} m"
    return measured


def verify(sheet, repeat, chart, pixels_per_meter, *, divided):
    # Plan camera looks straight down from 31 m, vertical FOV 45 degrees.
    # Increasing station is screen right and positive lateral offset is down.
    plan = plan_view(sheet)
    occluded = lamp_columns(sheet)

    results = []
    sample_lanes = ((0, -ROAD_HALF_WIDTH), (2, DIVIDER_WIDTH / 2)) if divided else ((0, -LANE_WIDTH), (1, 0))
    for lane, left_edge in sample_lanes:
        phase = (lane * 0.6180339887498949) % 1
        # Adjacent uses of the same MTL alternate. The divider starts a new
        # material run, while the undivided layout turns the second sample lane.
        expected_chart = tuple(row[::-1] for row in chart[::-1]) if lane == 1 else chart
        checks, misses = 0, []
        for v_bin, row in enumerate(expected_chart):
            v = (v_bin + 0.5) / len(expected_chart)
            for u_bin, expected in enumerate(row):
                u = (u_bin + 0.5) / len(row)
                # Invert U=lateralOffset/laneWidth and V=station/repeat+phase
                # to sample the center of each expected on-screen texel swatch.
                x = left_edge + LANE_WIDTH * ((u - left_edge / LANE_WIDTH) % 1)
                for cycle in range(math.floor(40 / repeat), math.ceil(80 / repeat) + 1):
                    z = (cycle + v - phase) * repeat - 60
                    if abs(z) > 17:
                        continue
                    px = math.floor(PLAN_WIDTH / 2 + z * pixels_per_meter)
                    py = math.floor(PLAN_HEIGHT / 2 + x * pixels_per_meter)
                    if px in occluded:
                        continue
                    rgb = plan.getpixel((px, py))
                    checks += 1
                    if read_code(rgb) != expected:
                        misses.append((px, py, expected, rgb))
        # Demand several full cycles on every lane so a mismatch in repeat
        # cannot hide at one good station.
        assert checks >= 3 * len(chart) * len(chart[0])
        assert not misses, (
            f"{sheet}, lane {lane}: {len(misses)}/{checks} wrong swatches for "
            f"repeat={repeat:g} m phase={phase:.5f}; first mismatches {misses[:4]}"
        )
        measured_repeat, measured_phase = measure_wraps(plan, expected_chart, repeat, phase, left_edge, pixels_per_meter, occluded)
        results.append((lane, checks, measured_repeat, measured_phase))
    return results


def night_pool_contrast(sheet, pixels_per_meter):
    plan = plan_view(sheet, NIGHT_ROW).convert("L")
    # Sample the same central asphalt divider under both opposing pairs at
    # stations ±10 m and midway between them. This measures local illumination
    # even if removing the fixtures changes the native full-frame exposure.
    means = []
    for station in (-10, 0, 10):
        x = round(PLAN_WIDTH / 2 + station * pixels_per_meter)
        y = PLAN_HEIGHT // 2
        means.append(ImageStat.Stat(plan.crop((x - 8, y - 2, x + 9, y + 2))).mean[0])
    return (means[0] + means[2]) / 2 - means[1]


def run(viewer, root, output):
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="surface-uv-", dir=output))
    surface_offset = 0.0
    config = root / "WorldOverhaul/config/infrastructure/builder_constants.ini"
    if config.is_file():
        for line in config.read_text(encoding="utf-8-sig").splitlines():
            fields = line.split()
            if len(fields) >= 2 and fields[0] == "$ROAD_LANE_SURFACE_VERTICAL_OFFSET":
                surface_offset = float(fields[1])
    pixels_per_meter = PLAN_HEIGHT / (2 * (31 - surface_offset) * math.tan(math.pi / 8))
    for extension, repeat in (("dds", LANE_WIDTH * DIFFUSE_HEIGHT / DIFFUSE_WIDTH), ("png", 1.0)):
        # At a 1 m repeat, four swatches remain separately resolvable after
        # native filtering. Eight swatches suit the longer DDS repeat.
        chart = CHART if extension == "dds" else CHART[:4]
        mtl = make_fixture(work, extension, chart)
        for divided in (True, False):
            suffix = "" if divided else "-undivided"
            arguments = ["--road", mtl, "--output", work / f"{extension}{suffix}.png", "--game-root", root]
            if not divided:
                arguments.append("--no-divider")
            sheet = invoke(viewer, arguments, work, os.environ)
            verify_road_layout(read_metadata(sheet), mtl, root, divided=divided)
            verify_texture_slots(sheet, [work / ("directional." + extension), root / "media_soviet/blankspecular.dds",
                                         root / "media_soviet/blankbump.dds"])
            results = verify(sheet, repeat, chart, pixels_per_meter, divided=divided)
            print(f"PASS {extension.upper()}: {sheet}")
            for lane, checks, length, phase in results:
                print(f"  Lane {lane}: {checks} swatches, measured repeat {length:.4f} m, phase {phase:.4f}")
    for divided, suffix in ((True, ""), (False, "-undivided")):
        edges = measure_road_edges(plan_view(work / f"dds{suffix}.png"), plan_view(work / f"png{suffix}.png"),
                                   pixels_per_meter, divided=divided)
        print(f"PASS measured lane boundaries {', '.join(f'{edge:.3f} m' for edge in edges)} (divider={divided}).")

    chart_mtl = work / "dds-chart.mtl"
    unlit = invoke(viewer, ["--road", chart_mtl, "--no-lights", "--output", work / "dds-no-lights.png",
                            "--game-root", root], work, os.environ)
    unlit_frames = verify_sheet_metadata(unlit, ROAD_POSES, chart_mtl, root, lights_enabled=False)
    lit = work / "dds.png"
    for previous, current in zip(read_metadata(lit)["frames"], unlit_frames):
        for key in ("phase", "darkness", "light", "camera", "roadLayout"):
            assert previous[key] == current[key], (current["phase"], key)
    # With the poles gone, also check the swatches that their arms and heads covered.
    verify(unlit, LANE_WIDTH * DIFFUSE_HEIGHT / DIFFUSE_WIDTH, CHART, pixels_per_meter, divided=True)
    lit_contrast = night_pool_contrast(lit, pixels_per_meter)
    unlit_contrast = night_pool_contrast(unlit, pixels_per_meter)
    assert lit_contrast > 40 and abs(unlit_contrast) < lit_contrast / 4, (lit_contrast, unlit_contrast)
    print(f"PASS no streetlight obstructions by day; night pool contrast {lit_contrast:.1f} -> {unlit_contrast:.1f}.")

    asphalt, _ = divider_assets(root)
    sheet = invoke(viewer, ["--road", asphalt, "--output", work / "all-asphalt.png", "--game-root", root],
                   work, os.environ)
    verify_road_layout(read_metadata(sheet), asphalt, root)
    print("PASS the selected catalogue asphalt produces three strips with rotations 0°, 180°, 0°.")

    spec, normal = work / "wide.dds", work / "square.dds"
    write_quadrants(spec, (128, 32), [(50, 70, 100), (90, 130, 180), (140, 60, 80), (210, 180, 110)])
    write_quadrants(normal, (64, 64), [(112, 152, 250), (192, 128, 238), (128, 192, 238), (80, 96, 245)])
    authored = work / "three-authored-maps.mtl"
    authored.write_text(
        "$SUBMATERIAL road\n$TEXTURE_MTL 0 directional.dds\n"
        f"$TEXTURE_MTL 1 {spec.name}\n$TEXTURE_MTL 2 {normal.name}\n"
        "$DIFFUSECOLOR 1 1 1 1\n$SPECULARCOLOR 0 0 0 1\n$END\n", encoding="ascii")
    sheet = invoke(viewer, ["--road", authored, "--output", work / "three-maps.png", "--game-root", root],
                   work, os.environ)
    with Image.open(sheet) as image:
        verify_sheet_layout(image)
    verify_texture_slots(sheet, [work / "directional.dds", spec, normal])
    print(f"PASS diffuse/specular/normal source binding, slot ordering and native fallbacks. {sheet}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
