"""Render stock vehicle scripts in a hidden NativeViewer process. Requires Pillow."""

import argparse
import json
import math
import mmap
from pathlib import Path
import shutil
import tempfile
import uuid

from playback_smoke import changed
from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer


WIDTH, HEIGHT = 960, 540
MISSING_MEMBER = "wo_smoke_missing_trainset_member"


def load(viewer, script, command="loadVehicle", **options):
    reply = viewer.command(command, vehicleScript=str(script), volume=0, **options)
    motion = reply["vehicleMotion"]
    assert viewer.state()["vehicleMotion"] == motion, reply
    return motion


def frame_bodies(viewer, bodies, distance, height):
    centre_x = sum(body["position"]["x"] for body in bodies) / len(bodies)
    centre_y = sum(body["position"]["y"] for body in bodies) / len(bodies) + 1.5
    centre_z = sum(body["position"]["z"] for body in bodies) / len(bodies)
    camera_x = centre_x - distance
    camera_z = centre_z + .35 * distance
    viewer.command("setEditorCamera", x=camera_x, y=centre_y + height, z=camera_z,
                   yaw=math.atan2(centre_x - camera_x, centre_z - camera_z),
                   pitch=math.atan2(-height, math.hypot(distance, camera_z - centre_z)))


def model_name(body):
    return Path(body["model"]).name.lower()


def verify_trainset(viewer, capture, media, work):
    source = media / "cwc/vehicles/ej460_head"
    motion = load(viewer, source / "script.ini")
    bodies = motion["bodies"]
    assert [body["kind"] for body in bodies] == ["body"] * 4, bodies
    names = [Path(body["model"]).parent.name.lower() for body in bodies]
    assert names == ["ej460_head", "ej460_wagon", "ej460_wagon", "ej460_head"], names
    assert [body["reversed"] for body in bodies] == [False, False, False, True], bodies
    headings = [body["rotation"]["y"] for body in bodies]
    assert abs(abs(math.remainder(headings[-1] - headings[0], math.tau)) - math.pi) < .02, headings
    assert min(math.dist(tuple(a["position"][axis] for axis in "xz"),
                         tuple(b["position"][axis] for axis in "xz"))
               for a, b in zip(bodies, bodies[1:])) > 5, bodies
    assert len(bodies[0]["particles"]) == len(bodies[-1]["particles"]) == 1, bodies
    frame_bodies(viewer, bodies, distance=84, height=20)
    _, before = capture("trainset")

    # Keep the original NMF and material. Force a member lookup failure inside a disposable package.
    invalid = work / "invalid-trainset"
    invalid.mkdir()
    for name in ("main.nmf", "material.mtl", "diffuse.dds"):
        shutil.copyfile(source / name, invalid / name)
    script = (source / "script.ini").read_bytes()
    assert b"$TRAINSET CWC_ej460_wagon" in script
    script = script.replace(b"$TRAINSET CWC_ej460_wagon",
                            f"$TRAINSET {MISSING_MEMBER}".encode("ascii"), 1)
    path = invalid / "script.ini"
    path.write_bytes(script)
    command = viewer.command
    failed = command("loadVehicle", expected=False, vehicleScript=str(path), volume=0)
    assert MISSING_MEMBER in failed["error"], failed
    assert viewer.state()["vehicleMotion"] == motion
    command("loadModel", expected=False, vehicleScript=str(invalid / "missing.ini"), volume=0)
    assert viewer.state()["vehicleMotion"] == motion
    _, after = capture("trainset-after-rejection")
    assert changed(before, after) < 1000, "A rejected replacement changed the paused trainset frame"


def verify_train_motion(viewer, capture, media):
    command = viewer.command
    path = [dict(x=0, y=10, z=z) for z in (-150, 150)]
    script = str(media / "cwc/vehicles/ej460_head/script.ini")
    options = dict(vehicleScript=script, volume=0, path=path, speedKmh=36)
    motion = command("setVehicleMotion", **options)["vehicleMotion"]
    assert len(motion["bodies"]) == 4 and motion["bodies"][-1]["reversed"], motion
    command("setPlaybackClock", fps=30)
    moved = command("seek", frame=30)
    assert moved["playback"]["frame"] == 30
    after = viewer.state()
    assert len(after["effects"]["emitters"]) == 2, after["effects"]
    for a, b in zip(motion["bodies"], after["vehicleMotion"]["bodies"]):
        assert abs(b["position"]["z"] - a["position"]["z"] - 10) < .001
    assert len(command("setVehicleMotion", **options, wagons=[])["vehicleMotion"]["bodies"]) == 1
    options["vehicleScript"] = str(media / "dlc3/vehicles/Eseries/script.ini")
    motion = command("setVehicleMotion", **options)["vehicleMotion"]
    engine, tender = motion["bodies"]
    assert abs(engine["position"]["z"] - tender["position"]["z"]) < .05, motion
    frame_bodies(viewer, [engine, tender], 22, 6)
    capture("steam-tender")


def verify_joint(viewer, capture, media):
    motion = load(viewer, media / "vehicles/bust_f2472/script.ini", command="loadModel")
    bodies = motion["bodies"]
    assert [body["kind"] for body in bodies] == ["body", "joint"], bodies
    assert [model_name(body) for body in bodies] == ["main.nmf", "joint.nmf"], bodies
    assert bodies[0]["position"] != bodies[1]["position"], bodies
    assert not bodies[0]["particles"] and len(bodies[1]["particles"]) == 2, bodies
    frame_bodies(viewer, bodies, distance=15, height=5)
    capture("trolleybus-joint")


def verify_cargo(viewer, capture, media):
    script = media / "vehicles/gravel_gz53/script.ini"
    empty = load(viewer, script, cargo="gravel", fill=0)["bodies"]
    assert [body["kind"] for body in empty] == ["body"], empty
    assert len(empty[0]["cargoSlots"]) == 1 and len(empty[0]["particles"]) == 1, empty
    frame_bodies(viewer, empty, distance=10, height=8)
    _, empty_frame = capture("gravel-truck-empty")

    full = load(viewer, script, cargo="gravel", fill=1)["bodies"]
    assert [body["kind"] for body in full] == ["body", "cargo"], full
    assert full[0]["cargoSlots"] == empty[0]["cargoSlots"], full
    assert full[0]["position"] == empty[0]["position"] and full[0]["rotation"] == empty[0]["rotation"], full
    assert full[1]["position"]["y"] > full[0]["position"]["y"], full
    frame_bodies(viewer, full[:1], distance=10, height=8)
    _, full_frame = capture("gravel-truck-full")
    assert changed(empty_frame, full_frame) >= 60, "The full gravel bed did not appear in the frame"

    half = load(viewer, script, cargo="gravel", fill=.5)["bodies"]
    assert abs(half[1]["position"]["y"] - 10 - (1.2059 + 1.6423) * .5) < .001
    for invalid in [dict(fill=1.1), dict(fill=-1), dict(cargo="../gravel")]:
        viewer.command("loadVehicle", expected=False, vehicleScript=str(script),
                       **{"cargo": "gravel", "volume": 0, **invalid})
    assert viewer.state()["vehicleMotion"]["bodies"] == half


def verify_bone(viewer, capture, media):
    script = media / "vehicles/garbage_big_skd_706mts/script.ini"
    command = viewer.command
    previous = viewer.state()["vehicleMotion"]
    info = command("getVehicleScript", vehicleScript=str(script))
    assert viewer.state()["vehicleMotion"] == previous
    assert set(info["definition"]["animations"]) == {"loading", "unloading", "unloading2"}
    assert info["definition"]["cargoSlots"][0]["bone"] == "kontejner"
    assert info["profile"]["events"]["sound_engine"]
    motion = load(viewer, script, cargo="waste", animationRole="loading")
    body, load_body = motion["bodies"]
    assert not body["visible"] and load_body["visible"] and not motion["diagnostics"], motion
    frame_bodies(viewer, [body, load_body], distance=12, height=6)
    command("setPlaybackClock", fps=30)
    start, before = capture("waste-loading-0")
    command("seek", frame=80)
    after, image = capture("waste-loading-80")
    assert after["effects"]["animation"]["frame"] == 80
    assert after["vehicleMotion"]["bodies"][1]["position"]["y"] > load_body["position"]["y"] + .5
    assert changed(before, image) > 500
    command("seek", frame=0)
    assert viewer.state()["vehicleMotion"] == start["vehicleMotion"]


def verify_movement(viewer, capture, media):
    command = viewer.command
    motion = load(viewer, media / "dlc3/vehicles/br80/script.ini", speedKmh=30, animationRole="movement")
    body, = motion["bodies"]
    assert motion["animationRole"] == "movement" and abs(motion["speedKmh"] - 30) < .01, motion
    assert "movement" in body["animations"] and len(body["particles"]) == 3, body
    frame_bodies(viewer, [body], distance=13, height=2.2)
    command("setPlaybackClock", fps=30)
    start, before = capture("br80-movement-0")
    command("seek", frame=15)
    advanced, after = capture("br80-movement-15")
    initial_animation = start["effects"]["animation"]
    moved_animation = advanced["effects"]["animation"]
    assert initial_animation["frameCount"] == moved_animation["frameCount"] == 96
    assert abs(initial_animation["frame"]) < .01 and abs(moved_animation["frame"] - 45) < .01, moved_animation
    assert advanced["playback"]["frame"] == 15 and len(advanced["effects"]["emitters"]) == 3, advanced
    assert changed(before, after) >= 100, "Seeking did not change the rendered locomotive"

    command("loadVehicle", expected=False, vehicleScript=str(media / "dlc3/vehicles/br80/script.ini"),
            volume=0, animationRole="wo_missing_animation_role")
    assert viewer.state()["vehicleMotion"] == advanced["vehicleMotion"]
    command("clearModel")
    cleared, empty = capture("cleared")
    assert cleared["vehicleMotion"] is None and not cleared["effects"].get("emitters"), cleared
    assert not cleared["effects"].get("animation"), cleared
    assert changed(after, empty) >= 500, "The locomotive remained visible after clearing"


def run(executable, root, output):
    assert not output.is_relative_to(root), output
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="vehicle-script-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    viewer = HiddenViewer(isolated, root, work, "--camera-mode", "Off", "--phase", "day",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    command = viewer.command
    media = root / "media_soviet"
    name = "Local\\WO-Building-" + uuid.uuid4().hex
    try:
        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label):
                for _ in range(3):
                    reply = command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                image.save(work / (label + ".png"))
                state = viewer.state()
                (work / (label + ".json")).write_text(json.dumps(state, indent=2), encoding="utf-8")
                return state, image

            verify_trainset(viewer, capture, media, work)
            verify_train_motion(viewer, capture, media)
            verify_joint(viewer, capture, media)
            verify_cargo(viewer, capture, media)
            verify_bone(viewer, capture, media)
            verify_movement(viewer, capture, media)
            command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer-stderr.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode
    print("PASS trainset, tender, articulated joint, cargo, bone and movement animation, rejected replacements and clear.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True, help="Isolated game installation")
    parser.add_argument("--output", type=Path, required=True, help="Parent directory for captured evidence")
    args = parser.parse_args()
    run(args.viewer.resolve(strict=True), args.game_root.resolve(strict=True), args.output.resolve())
