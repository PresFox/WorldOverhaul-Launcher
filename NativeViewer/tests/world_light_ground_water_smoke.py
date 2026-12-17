"""Exercise a Core cache with terrain blocking enabled (mode 1) and lit water. Requires Pillow."""

import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid

from PIL import ImageChops, ImageStat

from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer
from world_light_smoke import count_pixels, red_response


WIDTH, HEIGHT = 640, 400
TERRAIN_REGION = (488, 180, 525, 220)
WATER_REGION = (262, 146, 378, 253)


def camera(viewer, x, y, z, pitch):
    viewer.command("setEditorCamera", x=x, y=y, z=z, yaw=0, pitch=pitch)


def dig(viewer, x, radius, depth):
    camera(viewer, x, 90, 0, -math.pi / 2)
    result = viewer.command("digTerrain", x=WIDTH // 2, y=HEIGHT // 2, radius=radius, depth=depth)
    assert result["changed"], (x, radius, depth, result)


def height_at(viewer, x):
    viewer.command("setCamera", x=x, y=-100, z=0, yaw=0, pitch=0)
    return viewer.state()["camera"]["y"] - 1


def frame(viewer, shared, work, label, lamp=None, *, water=False, keep_lamp=False):
    if not keep_lamp:
        viewer.command("replaceWorldLights", lights=[lamp] if lamp else [])
    for _ in range(5):
        reply = viewer.command("captureEditorFrame")
        image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
    image.save(work / (label + ".png"))
    state = viewer.state()
    status = state["worldLights"]
    assert status["requested"] == status["published"] == int(lamp is not None) and not status["error"], status
    assert state["water"]["enabled"] is water, state["water"]
    if lamp:
        assert status["armed"] and status["terrainMode"] == 1, status
        if water:
            assert "default_water.ini" in status["effects"], status
    else:
        assert not status["armed"] and status["terrainMode"] == 0, status
    (work / (label + ".json")).write_text(json.dumps(state, indent=2), encoding="utf-8")
    return image


def verify_terrain(viewer, shared, work):
    viewer.command("setTerrainPreset", preset="building-plain")
    viewer.command("setWater", enabled=False)
    for x in (-15, 15):
        dig(viewer, x, radius=13, depth=9)
    before = [height_at(viewer, x) for x in (-15, 0, 15)]
    assert all(40 < height < 42 for height in (before[0], before[2])) and before[1] > 49, before

    # Aim at the opposite floor. With Core's inverse-square falloff a point
    # source overexposes the near pit and darkens the entire comparison frame.
    lamp = dict(shape="spot", position=dict(x=-15, y=47, z=0), color=dict(r=1, g=0, b=0),
                strength=2200, direction=dict(x=30, y=-6, z=0), coneAngle=15, mode="always")
    camera(viewer, 0, 80, 0, -math.pi / 2)
    blocked_base = frame(viewer, shared, work, "terrain-blocked-base")
    blocked_lit = frame(viewer, shared, work, "terrain-blocked-lit", lamp)

    # Clear the ray through the centre. The endpoints and the sampled floor are outside the cut.
    dig(viewer, 0, radius=12, depth=14)
    after = [height_at(viewer, x) for x in (-15, 0, 15)]
    assert after[1] < 38.5 and all(abs(after[i] - before[i]) < .1 for i in (0, 2)), (before, after)
    camera(viewer, 0, 80, 0, -math.pi / 2)
    # Keep the light and its atlas live while the terrain changes.
    open_lit = frame(viewer, shared, work, "terrain-open-lit", lamp, keep_lamp=True)
    open_base = frame(viewer, shared, work, "terrain-open-base")

    blocked = red_response(blocked_lit.crop(TERRAIN_REGION), blocked_base.crop(TERRAIN_REGION))
    opened = red_response(open_lit.crop(TERRAIN_REGION), open_base.crop(TERRAIN_REGION))
    recovered = ImageChops.subtract(opened, blocked)
    opened_count = count_pixels(opened, 8)
    recovered_count = count_pixels(recovered, 8)
    assert opened_count >= 100 and recovered_count >= .65 * opened_count, (opened_count, recovered_count)
    blocked_mean, open_mean = [ImageStat.Stat(response).mean[0] for response in (blocked, opened)]
    assert blocked_mean < .35 * open_mean, (blocked_mean, open_mean)
    print(f"Terrain opened a lamp path to {recovered_count} pixels. Ground heights {before} to {after}.", flush=True)


def verify_water(viewer, shared, work):
    viewer.command("setTerrainPreset", preset="river")
    viewer.command("setWater", enabled=True, level=0)
    camera(viewer, 0, 7, -19, math.atan2(-7, 19))
    # Lamp and camera rays meet at the centre of the water with equal opposing slopes.
    # The narrow downward beam hits the dry bed closer to the camera, below the sample crop.
    lamp_z = 19 * 6 / 7
    lamp = dict(shape="spot", position=dict(x=0, y=6, z=lamp_z), color=dict(r=1, g=0, b=0),
                strength=800, mode="always", coneAngle=14,
                direction=dict(x=0, y=-6, z=-lamp_z))
    wet_base = frame(viewer, shared, work, "water-base", water=True)
    wet_lit = frame(viewer, shared, work, "water-lit", lamp, water=True)
    viewer.command("setWater", enabled=False, level=0)
    dry_base = frame(viewer, shared, work, "dry-base")
    dry_lit = frame(viewer, shared, work, "dry-lit", lamp)

    wet_count = count_pixels(red_response(wet_lit.crop(WATER_REGION), wet_base.crop(WATER_REGION)), 8)
    dry_count = count_pixels(red_response(dry_lit.crop(WATER_REGION), dry_base.crop(WATER_REGION)), 8)
    assert wet_count >= 500 and wet_count >= 4 * dry_count, (wet_count, dry_count)
    print(f"Water glint added red to {wet_count} pixels, with {dry_count} in the dry control crop.", flush=True)

    # 05:15 is halfway through the night-to-sunrise blend. C3D takes the
    # separate MeshTransition path on these frames.
    viewer.command("setWater", enabled=True, level=0)
    viewer.command("setTime", hour=5.25)
    base = frame(viewer, shared, work, "water-transition-base", water=True)
    lit = frame(viewer, shared, work, "water-transition-lit", lamp, water=True)
    clock = viewer.state()["lighting"]
    assert clock["source"] != clock["destination"] and 0 < clock["blend"] < 1, clock
    transition = count_pixels(red_response(lit.crop(WATER_REGION), base.crop(WATER_REGION)), 8)
    assert transition >= 500, transition
    print(f"Water glint during weather blend added red to {transition} pixels.", flush=True)


def run(executable, root, output):
    assert not output.is_relative_to(root), "Keep test output outside the game installation"
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="world-light-ground-water-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    viewer = HiddenViewer(isolated, root, work, "--camera-mode", "Off", "--phase", "night",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    try:
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)
            verify_terrain(viewer, shared, work)
            verify_water(viewer, shared, work)
            viewer.command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    print("PASS terrain lamp occlusion and native water glint.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
