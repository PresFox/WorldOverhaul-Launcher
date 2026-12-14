"""Check real NativeViewer world lights in hidden frames. Requires Pillow."""

import argparse
import json
import mmap
from pathlib import Path
import shutil
import subprocess
import tempfile
import uuid

from PIL import Image, ImageChops, ImageStat

from road_users_hidden_smoke import HiddenViewer
from road_surface_editor_smoke import mapped_frame
from shadow_hidden_smoke import rendered_state


CAMERA = dict(x=0, y=17, z=-12, yaw=0, pitch=-.39)
RED_POINT = dict(shape="point", position=dict(x=-1.5, y=13, z=-2.5),
                 color=dict(r=1, g=0, b=0), range=10, strength=15, mode="night")
SIZE = (640, 400)
GROUND = (55, 285, 600, 395)
LAMP_POST = (302, 120, 338, 268)


def verify_ipc(executable, root, work, prop):
    viewer = HiddenViewer(executable, root, work, "--camera-mode", "Free", "--phase", "night",
                          "--width", str(SIZE[0]), "--height", str(SIZE[1]))
    try:
        assert "replaceWorldLights" in viewer.ready["capabilities"], viewer.ready
        viewer.command("setCamera", **CAMERA)
        viewer.command("replaceModelInstances", instances=[prop])
        initial = viewer.state()
        assert abs(initial["groundElevation"] - 10) < .01, initial["groundElevation"]
        assert initial["worldLights"]["requested"] == initial["worldLights"]["published"] == 0

        viewer.command("replaceWorldLights", lights=[RED_POINT])
        lit = rendered_state(viewer)["worldLights"]
        assert lit["requested"] == lit["published"] == 1 and lit["armed"] and not lit["error"], lit
        assert lit["effects"] and all(isinstance(effect, str) for effect in lit["effects"]), lit

        # A bad second item must reject the entire replacement and keep the live point light.
        viewer.command("replaceWorldLights", expected=False, lights=[
            dict(RED_POINT, mode="off"), dict(RED_POINT, range=0)])
        assert rendered_state(viewer)["worldLights"] == lit, lit

        beam = dict(RED_POINT, direction=dict(x=0, y=-1, z=0), up=dict(x=0, y=0, z=1))
        viewer.command("replaceWorldLights", lights=[dict(beam, shape="spot", coneAngle=55),
                       dict(beam, shape="rect", horizontalAngle=55, verticalAngle=40)])
        beams = rendered_state(viewer)["worldLights"]
        assert beams["requested"] == beams["published"] == 2 and not beams["error"], beams
        viewer.command("setUnderground", enabled=True)
        assert not rendered_state(viewer)["worldLights"]["armed"]
        viewer.command("setUnderground", enabled=False)
        viewer.command("resize", width=704, height=440)
        resumed = rendered_state(viewer)["worldLights"]
        assert resumed["published"] == 2 and resumed["armed"] and not resumed["error"], resumed

        viewer.command("replaceWorldLights", lights=[])
        cleared = rendered_state(viewer)["worldLights"]
        assert cleared["requested"] == cleared["published"] == 0 and not cleared["error"], cleared
        print(f"IPC published a point, spot and rect, rejected an invalid replacement, and cleared lights. {lit}",
              flush=True)
    finally:
        viewer.close()
        (work / "ipc-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")


def verify_building(executable, root, work):
    # A two-metre cube in the frame stream. Its centre sits one metre above
    # ground. The saved lamp is three metres to the left, two above the centre.
    fixture = Path(__file__).resolve().parents[2] / "BuildingEditor/Editor/Tests/fixtures/samples/samples/cube.nmf"
    material = work / "cube.mtl"
    material.write_text(
        "$SUBMATERIAL Material\n$TEXTURE 0 paths/lampa.dds\n$TEXTURE 1 buildings/blankspecular.dds\n"
        "$TEXTURE 2 buildings/blankbump.dds\n$DIFFUSECOLOR 1 1 1 1\n$AMBIENTCOLOR 1 1 1 1\n"
        "$SPECULARCOLOR 0 0 0 1\n$SPECULARPOWER 8\n$END\n", encoding="ascii")
    ini = work / "test_building.ini"
    ini.write_text("$WORLDLIGHT.LAMP\n$SHAPE POINT\n$POSITION -3 2 0\n$COLOR 1 0 0\n"
                   "$RANGE 12\n$STRENGTH 3\n$MODE NIGHT\n$WORLDLIGHT.LAMP_ADD\n", encoding="ascii")
    prop = dict(id="main", model=str(fixture), material=str(material), position=dict(x=0, y=11, z=0))
    building = dict(prop, buildingDefinition=str(ini))
    light = dict(RED_POINT, position=dict(x=-3, y=13, z=0), range=12, strength=3)
    width, height = SIZE
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    viewer = HiddenViewer(executable, root, work, "--camera-mode", "Off", "--phase", "night",
                          "--width", str(width), "--height", str(height))
    try:
        viewer.command("setEditorCamera", x=0, y=24, z=0, yaw=0, pitch=-1.5707963)
        with mmap.mmap(-1, 64 + width * height * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=width, height=height)

            def photograph(label, instance):
                viewer.command("replaceModelInstances", instances=[instance])
                for _ in range(5):
                    image = mapped_frame(shared, viewer.command("captureEditorFrame"), width, height)
                state = viewer.state()["worldLights"]
                assert state["published"] == 1 and state["armed"] and not state["error"], state
                image.convert("RGB").save(work / (label + ".png"))
                return image.convert("RGB")

            # A packaged NMF and an editor-staged one should use the same
            # lamp positions even if the original INI has a catalogue name.
            shutil.copyfile(ini, work / "building.ini")
            model = work / "cube.nmf"
            shutil.copyfile(fixture, model)
            sibling = photograph("sibling", dict(prop, model=str(model)))
            authored = photograph("authored", building)
            viewer.command("replaceWorldLights", lights=[light])
            placed = photograph("placed", building)
            unblocked = photograph("prop", prop)
            mirrored = photograph("mirrored", dict(building, mirrorX=True))
            viewer.command("setFrameStream", name="")
        # The region to the right of the cube is visible to the camera in
        # every case. Only the building should block the lamp's view of it.
        region = (368, 165, 425, 235)
        for frame in [sibling, authored, placed, mirrored]:
            delta = red_response(unblocked.crop(region), frame.crop(region))
            assert count_pixels(delta, 8) > 1000, "Missing building occlusion in editor stream"
        print("PASS authored and explicit lamp occlusion in streamed frames, including a mirrored building.")
    finally:
        viewer.close()
        (work / "building-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")


def verify_forest(executable, root, work):
    viewer = HiddenViewer(executable, root, root / "WorldOverhaul", "--trees", "--phase", "night",
                          "--camera-mode", "Off", "--width", "640", "--height", "400")
    try:
        viewer.command("setEditorCamera", x=0, y=47, z=0, yaw=0, pitch=-1.5707963)
        lamp = dict(RED_POINT, position=dict(x=-7, y=20, z=0), range=34, strength=5)
        viewer.command("replaceWorldLights", lights=[lamp])
        tree = dict(id="tree", type="afghan_leaved1a", position=dict(x=0, y=10, z=0))
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + 640 * 400 * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=640, height=400)
            for label in ["empty", "grow", "winter", "cleared"]:
                if label == "grow":
                    viewer.command("replaceTrees", trees=[tree])
                if label == "cleared":
                    viewer.command("clearTrees")
                viewer.command("setSeason", season="winter" if label == "winter" else "grow")
                for _ in range(5):
                    image = mapped_frame(shared, viewer.command("captureEditorFrame"), 640, 400).convert("RGB")
                image.save(work / ("trees-" + label + ".png"))
                state = viewer.state()["worldLights"]
                assert "default_trees.ini" in state["effects"] and state["armed"] and not state["error"], state
                assert state["trees"] == int(label in ("grow", "winter")), state
                # Sample the ground beyond the canopy, opposite the lamp.
                ground = image.crop((470, 135, 525, 255))
                if label == "empty":
                    empty = ground
                elif label == "grow":
                    assert count_pixels(red_response(empty, ground), 10) > 200, "Tree did not block the lamp"
            viewer.command("setFrameStream", name="")
        print("PASS Core tree effect, foliage blocking, seasonal selection and removal.")
    finally:
        viewer.close()
        (work / "forest-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")


def capture(executable, root, work, label, phase, instances, lights):
    startup = work / (label + ".jsonl")
    commands = [("replaceModelInstances", {"instances": instances}), ("setCamera", CAMERA),
                ("replaceWorldLights", {"lights": lights})]
    startup.write_text("".join(json.dumps(dict(id=index, command=name, **fields)) + "\n"
                               for index, (name, fields) in enumerate(commands, start=1)), encoding="utf-8")
    target = work / (label + ".png")
    result = subprocess.run(
        [executable, "--game-root", root, "--hidden", "--frames", "12",
         "--width", str(SIZE[0]), "--height", str(SIZE[1]), "--camera-mode", "Free",
         "--phase", phase, "--startup", startup, "--capture-frame", target],
        cwd=work, capture_output=True, timeout=120, creationflags=subprocess.CREATE_NO_WINDOW)
    (work / (label + ".log")).write_bytes(result.stdout + result.stderr)
    assert result.returncode == 0, (label, result.returncode, result.stderr[-2000:])
    with Image.open(target) as image:
        assert image.format == "PNG" and image.size == SIZE, (label, image.format, image.size)
        return image.convert("RGB")


def red_response(lit, baseline):
    red, green, blue = ImageChops.subtract(lit, baseline).split()
    return ImageChops.subtract(red, ImageChops.lighter(green, blue))


def count_pixels(image, minimum, mask=None):
    return sum(image.histogram(mask=mask)[minimum:])


def verify_equivalent(actual, expected, label):
    # Compare foreground pixels because the sky animation advances with real frame time.
    region = (50, 120, 600, 395)
    delta = ImageChops.difference(actual.crop(region), expected.crop(region))
    mean = max(ImageStat.Stat(delta).mean)
    assert mean < .3, (label, mean, delta.getextrema())


def run(executable, root, output):
    assert not output.is_relative_to(root), "Keep test output outside the game installation"
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="world-light-", dir=output))
    print(f"World-light evidence directory {work}", flush=True)
    # The helper publishes its engine log beside the executable.
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    model = (root / "media_soviet/paths/lampa.nmf").resolve(strict=True)
    material = model.with_suffix(".mtl").resolve(strict=True)
    prop = dict(id="lamp-post", model=str(model), material=str(material), shaderProfile="generic",
                position=dict(x=0, y=10, z=0))

    verify_ipc(isolated, root, work, prop)
    verify_building(isolated, root, work)
    verify_forest(isolated, root, work)
    cases = (
        ("night-baseline", "night", [prop], []),
        ("night-off", "night", [prop], [dict(RED_POINT, mode="off")]),
        ("night-red", "night", [prop], [RED_POINT]),
        ("night-no-prop", "night", [], []),
        ("day-baseline", "day", [prop], []),
        ("day-night-mode", "day", [prop], [RED_POINT]),
    )
    frames = {case[0]: capture(isolated, root, work, *case) for case in cases}
    baseline = frames["night-baseline"]
    verify_equivalent(frames["night-off"], baseline, "off at night")
    verify_equivalent(frames["day-night-mode"], frames["day-baseline"], "night mode by day")

    response = red_response(frames["night-red"], baseline)
    terrain_count = count_pixels(response.crop(GROUND), 8)
    assert terrain_count >= 300, ("Red point light did not illuminate the terrain", terrain_count)

    # The unlit scene without the NMF isolates the visible pole from the terrain behind it.
    delta = ImageChops.difference(baseline.crop(LAMP_POST), frames["night-no-prop"].crop(LAMP_POST))
    red, green, blue = delta.split()
    silhouette = ImageChops.lighter(red, ImageChops.lighter(green, blue)).point(
        lambda value: 255 if value >= 6 else 0)
    assert count_pixels(silhouette, 255) >= 30, "Native generic lamp pole is missing from the fixture crop"
    prop_count = count_pixels(response.crop(LAMP_POST), 8, mask=silhouette)
    assert prop_count >= 20, ("Red point light did not illuminate the generic NMF", prop_count)
    print(f"PASS world lights: {terrain_count} terrain pixels and {prop_count} model pixels gained red at night. "
          "Off and daylight gating matched their empty-light baselines.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
