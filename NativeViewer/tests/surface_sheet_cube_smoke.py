"""Verify that --cube photographs the packaged model with the requested MTL."""
import argparse
from itertools import combinations
import os
from pathlib import Path
import tempfile

from PIL import Image, ImageChops, ImageStat

from surface_sheet_smoke import (COLUMNS, CUBE_POSES, DAY_ROW, NIGHT_ROW, PHASES, ROWS,
                                difference, invoke, read_metadata, tile_origin, verify_sheet_layout, verify_sheet_metadata)
from surface_sheet_uv_smoke import verify_texture_row, write_quadrants


def photos(sheet):
    rows = []
    with Image.open(sheet) as image:
        verify_sheet_layout(image)
        for row in range(ROWS):
            cells = []
            for angle in range(COLUMNS):
                x, y = tile_origin(row + 1, angle)
                cells.append(image.crop((x, y, x + 640, y + 400)).convert("RGB"))
            rows.append(cells)
    return rows


def cube_material(work, name, colors):
    diffuse = work / (name + ".dds")
    write_quadrants(diffuse, (64, 64), colors)
    mtl = work / (name + ".mtl")
    mtl.write_text(f"$SUBMATERIAL fixture\n$TEXTURE_MTL 0 {diffuse.name}\n$DIFFUSECOLOR 1 1 1 1\n"
                   "$AMBIENTCOLOR 1 1 1 1\n$SPECULARCOLOR 0 0 0 1\n$END\n", encoding="ascii")
    return mtl, diffuse


def override_mask(red, blue, threshold):
    # Only count pixels which become both redder with the red material and
    # bluer with the blue material. This excludes sky and camera exposure drift.
    red_change = ImageChops.subtract(red.getchannel("R"), blue.getchannel("R"))
    blue_change = ImageChops.subtract(blue.getchannel("B"), red.getchannel("B"))
    return ImageChops.darker(red_change, blue_change).point(lambda value: 255 if value >= threshold else 0)


def run(viewer, root, output):
    asset = Path(__file__).resolve().parents[1] / "assets/testcube.nmf"
    assert asset.read_bytes() in viewer.read_bytes(), f"The viewer does not contain the packaged {asset.name} bytes"
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="surface-cube-", dir=output))
    fixtures = [
        cube_material(work, "red", [(220, 25, 20), (140, 18, 32), (185, 40, 24), (230, 60, 28)]),
        cube_material(work, "blue", [(20, 36, 220), (24, 16, 145), (40, 30, 186), (24, 55, 230)]),
    ]
    # Exercise model capture with no source mesh in the profile or working
    # directory. The matching NMF above is present in the executable itself.
    profile = work / "isolated-profile"
    profile.mkdir()
    env = dict(os.environ, USERPROFILE=str(profile))
    outputs = []
    for mtl, diffuse in fixtures:
        sheet = invoke(viewer, ["--cube", mtl, "--output", work / (mtl.stem + "-cube.png"),
                                "--game-root", root], work, env)
        verify_sheet_metadata(sheet, CUBE_POSES, mtl, root)
        slots = read_metadata(sheet)["material"]["slots"]
        assert [slot["fallback"] for slot in slots[:3]] == [False, True, True], slots[:3]
        maps = [diffuse, root / "media_soviet/blankspecular.dds", root / "media_soviet/blankbump.dds"]
        verify_texture_row(sheet, maps)
        outputs.append(photos(sheet))
    red, blue = outputs
    plan_mask = None
    for row in range(ROWS):
        for angle in range(COLUMNS):
            mask = override_mask(red[row][angle], blue[row][angle], 2 if row == NIGHT_ROW else 10)
            changed = mask.histogram()[255]
            assert changed >= 1000, f"Cube material override missing in row {row}, angle {angle}: {changed} pixels"
            if row == DAY_ROW and angle == 0:
                plan_mask = mask
        for a, b in combinations(range(COLUMNS), 2):
            assert difference(red[row][a], red[row][b]) > 0.5, f"Duplicate cube angles {a}/{b} in row {row}"
    for angle in range(COLUMNS):
        for a, b in combinations(range(ROWS), 2):
            assert difference(red[a][angle], red[b][angle]) > 0.5, f"Duplicate cube {PHASES[a]}/{PHASES[b]} in angle {angle}"

    # A cube should occupy a bounded region in the overhead camera. The road
    # mode, under the same MTL, must reach beyond that model silhouette.
    left, top, right, bottom = plan_mask.getbbox()
    assert left > 3 and right < plan_mask.width - 3 and top > 3 and bottom < plan_mask.height - 3, (
        "Cube outline reaches the edge of the plan view", (left, top, right, bottom))
    road = invoke(viewer, ["--road", fixtures[0][0], "--output", work / "red-road.png",
                           "--game-root", root], work, env)
    road_plan = photos(road)[DAY_ROW][0]
    for x, y in ((4, 200), (635, 200)):
        r, _, b = road_plan.getpixel((x, y))
        assert r > b + 35 and not plan_mask.getpixel((x, y)), "Road and cube have the same plan outline"

    day = ImageStat.Stat(red[DAY_ROW][0].convert("L"), plan_mask).mean[0]
    night = ImageStat.Stat(red[NIGHT_ROW][0].convert("L"), plan_mask).mean[0]
    assert night < day * 0.85, f"Cube night unusually bright: {night:.2f} versus {day:.2f} during day"
    print(f"PASS packaged cube, 12 camera/lighting combinations, two MTL overrides, distinct road outline. {work}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("viewer", "game-root", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
