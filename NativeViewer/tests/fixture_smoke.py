"""Exercise the articulated late spotlight in hidden NativeViewer frames. Requires Pillow."""

import argparse
from contextlib import contextmanager
import json
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid

from PIL import ImageChops

from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer
from world_light_smoke import count_pixels, red_response


SIZE = (720, 480)
RESIZED = (800, 512)
CAMERA = dict(x=0, y=20, z=1.65, yaw=0, pitch=-1.50)


def xyz(values):
    return dict(zip(("x", "y", "z"), values))


def read_fixture(asset):
    witness = json.loads((asset / "PIVOTS_AND_READBACK.json").read_text(encoding="utf-8-sig"))
    nodes = witness["nodes"]
    assert witness["variant"] == asset.name, witness["variant"]
    parts = []
    for node in witness["drawable_nodes"]:
        part = dict(id=node, node=node)
        parent = nodes[node]["parent"]
        if parent is not None:
            part.update(parent=parent, pivot=xyz(nodes[node]["origin_native_m"]))
        if node == "pan":
            part["turn"] = dict(yaw=0, pitch=40, roll=0)
        parts.append(part)
    optical = nodes["optical_center"]
    light = dict(part=optical["parent"], group="TEST", needsPower=True, shape="point",
                 position=xyz(optical["origin_native_m"]), mode="always",
                 color=dict(r=1, g=0, b=0), strength=15, range=10)
    if optical["emission"] == "spot":
        light.update(shape="spot", direction=xyz(optical["beam_native"]), coneAngle=50)
    elif optical["emission"] == "flood":
        light.update(shape="rect", direction=xyz(optical["beam_native"]), up=xyz(optical["up_native"]),
                     horizontalAngle=65, verticalAngle=30)
    else:
        assert optical["emission"] == "omnidirectional"
    return dict(id="tower", model=str((asset / "custom.nmf").resolve(strict=True)),
                material=str((asset / "material.mtl").resolve(strict=True)), position=dict(x=0, y=12, z=0),
                mirrored=False, parts=parts, lights=[light])


@contextmanager
def frame_stream(viewer, work, size):
    width, height = size
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    with mmap.mmap(-1, 64 + width * height * 4, tagname=name) as shared:
        viewer.command("setFrameStream", name=name, width=width, height=height)

        def capture(label, armed, parts=4):
            # Let the renderer publish the current atlas before sampling the pixels and state.
            for _ in range(5):
                reply = viewer.command("captureEditorFrame")
            image = mapped_frame(shared, reply, width, height).convert("RGB")
            state = viewer.state()
            image.save(work / (label + ".png"))
            (work / (label + ".json")).write_text(json.dumps(state, indent=2), encoding="utf-8")
            status = state["worldLights"]
            assert status["fixtureParts"] == parts and not status["error"], (label, status)
            assert status["armed"] is armed, (label, status)
            if armed or parts == 0:
                assert status["requested"] == status["published"] == int(armed), (label, status)
            return image

        try:
            yield capture
        finally:
            viewer.command("setFrameStream", name="")


def ground_response(lit, baseline):
    width, height = lit.size
    # The fixture sits below this crop. It contains the ground in front of the lens.
    return red_response(lit, baseline).crop((0, height // 10, width, 3 * height // 4))


def spot(lit, baseline, label):
    response = ground_response(lit, baseline)
    width, height = response.size
    xs = []
    ys = []
    for index, value in enumerate(response.tobytes()):
        if value >= 8:
            xs.append(index % width)
            ys.append(index // width)
    count = len(xs)
    assert count >= 200, (label, "red ground pixels", count)
    centre = (sum(xs) / (count * width), sum(ys) / (count * height))
    print(f"{label}: {count} red ground pixels at {centre}", flush=True)
    return centre, count


def mesh_delta(first, second):
    width, height = first.size
    region = (width // 3, 3 * height // 4, 2 * width // 3, height)
    r, g, b = ImageChops.difference(first.crop(region), second.crop(region)).split()
    return count_pixels(ImageChops.lighter(r, ImageChops.lighter(g, b)), 6)


def verify_whole_mesh(command, capture, work):
    model = Path(__file__).resolve().parents[2] / "BuildingEditor/Editor/Tests/fixtures/samples/samples/cube.nmf"
    material = work / "cube.mtl"
    material.write_text(
        "$SUBMATERIAL Material\n$TEXTURE 0 paths/lampa.dds\n$TEXTURE 1 buildings/blankspecular.dds\n"
        "$TEXTURE 2 buildings/blankbump.dds\n$DIFFUSECOLOR 1 1 1 1\n$AMBIENTCOLOR 1 1 1 1\n"
        "$SPECULARCOLOR 0 0 0 1\n$SPECULARPOWER 8\n$END\n", encoding="ascii")
    whole_mesh = dict(id="cube", model=str(model.resolve(strict=True)), material=str(material),
                      position=dict(x=0, y=12, z=0), parts=[dict(id="mount")])
    light = dict(shape="spot", position=dict(x=0, y=1.5, z=1.35), direction=dict(x=0, y=-.8, z=.6),
                 coneAngle=50, mode="always", needsPower=True, color=dict(r=1, g=0, b=0),
                 strength=15, range=10)

    def install_and_measure(label, emitter, yaw):
        command("replaceWorldLights", lights=[], fixtures=[dict(whole_mesh, lights=[emitter])])
        command("setFixtureTurn", fixture="cube", part="mount", turn=dict(yaw=yaw))
        command("setWorldLightPower", powered=True)
        lit = capture(label, True, parts=1)
        command("setWorldLightPower", powered=False)
        dark = capture(label + "-no-power", False, parts=1)
        return spot(lit, dark, label)[0], dark

    neutral, neutral_mesh = install_and_measure("whole-unbound-straight", light, 0)
    unbound, unbound_mesh = install_and_measure("whole-unbound-turned", light, 35)
    bound, _ = install_and_measure("whole-bound-turned", dict(light, part="mount"), 35)
    assert mesh_delta(neutral_mesh, unbound_mesh) >= 20, "The whole cube mesh did not rotate"
    assert all(abs(a - b) < .02 for a, b in zip(neutral, unbound)), (neutral, unbound)
    assert abs(bound[0] - unbound[0]) > .05, (bound, unbound)


def verify_occlusion(command, capture, work):
    # The same two-metre cube as world_light_smoke. Illuminate ground on
    # its far side and vary only the lamp's ownership of the occluder.
    command("setEditorCamera", x=0, y=24, z=0, yaw=0, pitch=-1.5707963)
    model = Path(__file__).resolve().parents[2] / "BuildingEditor/Editor/Tests/fixtures/samples/samples/cube.nmf"
    lamp = dict(shape="point", color=dict(r=1, g=0, b=0), position=xyz((-3, 2, 0)),
                mode="always", range=12, strength=3)
    cube = dict(id="globe", model=str(model), material=str(work / "cube.mtl"),
                position=xyz((0, 11, 0)), parts=[dict(id="light")])
    own = dict(cube, lights=[dict(lamp, part="light")])
    other = dict(cube, id="twin")
    child = dict(id="guard", parent="light")
    # Keep identical visible geometry. A second, coincident instance or a
    # child guard must block, even with the same mesh, transform and material.
    def sample(label, fixtures, n):
        command("replaceWorldLights", lights=[], fixtures=fixtures)
        return capture(label, True, parts=n)
    clear = sample("own-housing", [own], 1)
    blocked = [sample("unbound-housing", [dict(cube, lights=[lamp])], 1),
               sample("second-housing", [own, other], 2),
               sample("child-guard", [dict(own, parts=cube["parts"] + [child])], 2)]
    w, h = clear.size
    area = (w//2 + int(.13*h), int(.415*h), w//2 + int(.25*h), int(.585*h))
    for image in blocked:
        count = count_pixels(red_response(clear.crop(area), image.crop(area)), 8)
        print(f"Blocked ground pixels {count}", flush=True)
        assert count > 1000, "A foreign housing or guard failed to block the point light"


def verify_building(command, capture, work, fixture):
    # Mount at the front roof edge so the building does not intercept the beam.
    model = Path(__file__).resolve().parents[2] / "BuildingEditor/Editor/Tests/fixtures/samples/samples/cube.nmf"
    house = dict(id="house", model=str(model), material=str(work / "cube.mtl"), position=xyz((0, 11, 0)))
    roof = dict(fixture, buildingId="house", position=xyz((0, 1, .9)))
    command("replaceWorldLights", fixtures=[roof], lights=[])
    capture("building-missing", False, parts=0)
    command("replaceModelInstances", instances=[house])
    command("setEditorCamera", **dict(CAMERA, z=2.55))
    command("setFixtureTurn", fixture="tower", part="rotate", turn=dict(yaw=35))
    first = capture("building-normal", True)
    command("setWorldLightPower", buildingId="house", powered=False)
    first_dark = capture("building-dark", False)
    first_centre, _ = spot(first, first_dark, "building-normal")
    command("replaceModelInstances", instances=[dict(house, mirrorX=True)])
    second_dark = capture("building-mirror-dark", False)
    command("setWorldLightPower", buildingId="house", powered=True)
    second = capture("building-mirror", True)
    second_centre, _ = spot(second, second_dark, "building-mirror")
    assert first_centre[0] > .55 and second_centre[0] < .45
    command("clearModelInstances")
    capture("building-removed", False, parts=0)


def verify_variants(command, capture, work, folder):
    command("setEditorCamera", x=0, y=19, z=0, yaw=0, pitch=-1.5707963)
    assets = sorted(p.parent for p in folder.glob("*/PIVOTS_AND_READBACK.json"))
    assert assets
    for asset in assets:
        fixture = read_fixture(asset)
        # Fixed spot and flood housings aim horizontally at rest. Tilt the
        # complete fixture so that the test beam also reaches the ground.
        if len(fixture["parts"]) == 2:
            fixture["rotation"] = dict(pitch=40)
        payload = dict(lights=[], fixtures=[fixture])
        (work / (asset.name + ".lights.json")).write_text(json.dumps(payload, indent=2), encoding="utf-8")
        command("replaceWorldLights", **payload)
        count = len(fixture["parts"])
        lit = capture(asset.name, True, parts=count)
        command("setWorldLightPower", powered=False)
        dark = capture(asset.name + "-dark", False, parts=count)
        assert count_pixels(red_response(lit, dark), 8) > 250, asset.name
    print(f"PASS all {len(assets)} fixture variants emitted light.", flush=True)


def run(executable, root, output, asset, variants):
    assert not output.is_relative_to(root) and not output.is_relative_to(asset), output
    assert asset.name == "late_spot_pan_tilt"
    fixture = read_fixture(asset)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="fixture-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    scene_file = work / "spotlight.json"
    scene_file.write_text(json.dumps(dict(lights=[], fixtures=[fixture]), indent=2), encoding="utf-8")
    viewer = HiddenViewer(isolated, root, work, "--world-lights", str(scene_file),
                          "--camera-mode", "Off", "--phase", "night",
                          "--width", str(SIZE[0]), "--height", str(SIZE[1]))
    c = viewer.command
    try:
        assert abs(viewer.state()["groundElevation"] - 10) < .01
        c("setEditorCamera", **CAMERA)
        with frame_stream(viewer, work, SIZE) as capture:
            c("setWorldLightPower", powered=True)
            straight = capture("straight", True)
            c("setWorldLightPower", powered=False)
            straight_dark = capture("straight-no-power", False)
            straight_centre, _ = spot(straight, straight_dark, "straight")

            c("setFixtureTurn", fixture="tower", part="rotate", turn=dict(yaw=35))
            yaw_dark = capture("turned-no-power", False)
            assert mesh_delta(yaw_dark, straight_dark) >= 20, "The unlit NMF pose did not change"
            c("setWorldLightPower", powered=True)
            turned = capture("turned", True)
            turned_centre, turned_count = spot(turned, yaw_dark, "turned")
            assert abs(turned_centre[0] - straight_centre[0]) > .05, (straight_centre, turned_centre)

            bad_parts = [dict(part) for part in fixture["parts"]]
            bad_parts[-1]["node"] = "missing_emitter_mesh"
            c("replaceWorldLights", expected=False, lights=[], fixtures=[dict(fixture, parts=bad_parts)])
            rejected = capture("after-invalid-replacement", True)
            rejected_centre, rejected_count = spot(rejected, yaw_dark, "after-invalid-replacement")
            assert all(abs(a - b) < .02 for a, b in zip(rejected_centre, turned_centre)), rejected_centre
            assert abs(rejected_count - turned_count) < .15 * turned_count, rejected_count

            c("setWorldLightGroup", group="test", mode="off")
            group_dark = capture("group-off", False)
            assert count_pixels(ground_response(group_dark, yaw_dark), 8) < .1 * turned_count
            c("setWorldLightGroup", group="test", mode="always")
            group_always = capture("group-always", True)
            group_centre, _ = spot(group_always, group_dark, "group-always")
            assert all(abs(a - b) < .02 for a, b in zip(group_centre, turned_centre)), group_centre

            # Core reflects local Z. View the reflected patch from the other side.
            c("setEditorCamera", **dict(CAMERA, z=-CAMERA["z"], yaw=3.14159265))
            c("replaceWorldLights", lights=[], fixtures=[dict(fixture, mirrored=True)])
            c("setFixtureTurn", fixture="tower", part="rotate", turn=dict(yaw=35))
            mirrored = capture("mirrored", True)
            c("setWorldLightPower", powered=False)
            mirror_dark = capture("mirrored-no-power", False)
            mirror_centre, _ = spot(mirrored, mirror_dark, "mirrored")
            assert (mirror_centre[0] - straight_centre[0]) * (turned_centre[0] - straight_centre[0]) < 0
            assert abs(mirror_centre[0] + turned_centre[0] - 1) < .04, (mirror_centre, turned_centre)

        c("setWorldLightPower", powered=True)
        c("resize", width=RESIZED[0], height=RESIZED[1])
        with frame_stream(viewer, work, RESIZED) as capture:
            resized = capture("resized", True)
            c("setWorldLightPower", powered=False)
            resized_dark = capture("resized-no-power", False)
            resized_centre, _ = spot(resized, resized_dark, "resized")
            assert all(abs(a - b) < .03 for a, b in zip(resized_centre, mirror_centre)), resized_centre

            c("replaceWorldLights", lights=[], fixtures=[])
            empty = capture("cleared", False, parts=0)
            assert mesh_delta(resized_dark, empty) >= 30, "The unlit fixture mesh was missing"
            c("setEditorCamera", **CAMERA)
            verify_whole_mesh(c, capture, work)
            verify_occlusion(c, capture, work)
            verify_building(c, capture, work, fixture)
            if variants:
                verify_variants(c, capture, work, asset.parent)
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS articulated fixtures, whole-mesh binding, spot aiming, power, group modes, rejection, mirroring and resize.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True, help="Isolated game installation")
    parser.add_argument("--output", type=Path, required=True, help="Parent directory for captured evidence")
    parser.add_argument("--asset", type=Path, required=True, help="Directory of the late_spot_pan_tilt fixture")
    parser.add_argument("--all-variants", action="store_true", help="Also test sibling variants with pivot records")
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve(),
        args.asset.resolve(strict=True), args.all_variants)
