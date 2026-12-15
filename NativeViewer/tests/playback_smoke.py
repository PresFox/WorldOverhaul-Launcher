"""Exercise opt-in preview playback in a hidden, separate C3D process."""
import argparse
import mmap
from pathlib import Path
import shutil
import tempfile
import time
import uuid

from PIL import ImageChops
from road_surface_editor_smoke import mapped_frame
from road_users_hidden_smoke import HiddenViewer


WIDTH, HEIGHT = 640, 400


def timer(viewer, capture):
    command = viewer.command
    assert not command("getState")["playback"]["controlled"]
    command("setPlaybackClock", fps=30)
    command("play", realtime=False)
    for frame in range(4):
        assert capture()[0]["playback"]["frame"] == frame
    command("pause")
    assert capture()[0]["playback"]["frame"] == 3
    command("step", frames=-2)
    assert capture()[0]["playback"]["frame"] == 1
    command("step", expected=False, frames=-2)
    command("setPlaybackClock", expected=False, fps=0)
    command("seek", frame=105)
    assert capture()[0]["playback"]["seconds"] == 3.5
    command("play")
    time.sleep(.15)
    assert capture()[0]["playback"]["frame"] >= 109
    command("resetPlaybackClock")
    assert not capture()[0]["playback"]["controlled"]
    print("Timer, stepped rendering, reverse seek, realtime and reset passed.", flush=True)


def changed(a, b, threshold=20):
    diff = ImageChops.difference(a, b).convert("L")
    return sum(diff.histogram()[threshold:])


def animation(viewer, capture, media):
    command = viewer.command
    command("setPlaybackClock", fps=30)
    mesh = media / "buildings_types/powerplant_wind1_anim.nmf"
    clip = dict(model=str(mesh), material=str(media / "buildings/powerplant_wind.mtl"),
                animation=str(mesh.with_suffix(".naf")))
    command("setEditorCamera", x=0, y=32, z=37, yaw=3.14159265, pitch=0)
    command("loadModel", model=str(media / "buildings/powerplant_wind1.nmf"),
            material=clip["material"], preserveView=True)
    result = command("loadAnimatedModel", **clip, preserveView=True)
    state = result["effects"]["animation"]
    assert (state["sourceFps"], state["frameCount"]) == (30, 59), state
    for _ in range(3):
        capture()
    before = capture("rotor-0")[1]
    command("seek", frame=15)
    reply, after = capture("rotor-15")
    assert reply["effects"]["animation"]["frame"] == 15
    repeat = capture("rotor-paused")[1]
    command("seek", frame=0)
    rewind = capture("rotor-rewound")[1]
    counts = [changed(before, after), changed(after, repeat), changed(before, rewind)]
    print(f"Rotor pixels changed on advance, pause, rewind vs original {counts}", flush=True)
    assert counts[0] > 300 and max(counts[1:]) < counts[0] / 4
    command("setPlaybackClock", fps=60, frame=118)
    assert capture()[0]["effects"]["animation"]["frame"] == 0
    command("step")
    assert capture()[0]["effects"]["animation"]["frame"] == .5
    command("loadAnimatedModel", expected=False, **{**clip, "animation": clip["model"]})
    assert command("getState")["effects"]["animation"]["frameCount"] == 59
    command("clearPreviewEffects")
    command("clearModel")


def particles(viewer, capture, media):
    command = viewer.command
    loco = media / "trains/russian_loco_060da"
    command("setPlaybackClock", fps=30)
    command("loadModel", model=str(loco / "main.nmf"), material=str(loco / "material.mtl"),
            shaderProfile="vehicle")
    command("setEditorCamera", x=-17, y=15, z=0, yaw=1.57079633, pitch=0)
    for _ in range(3):
        capture()
    before = capture("diesel-before")[1]
    command("setParticlePreview", effect="trainsmoke_black", position=dict(x=0, y=14.33, z=.35),
            duration=2)
    command("setParticlePreview", expected=False, effect="wo_missing_effect")
    command("seek", frame=90)
    reply, after = capture("diesel-smoke")
    assert reply["effects"]["particleTicks"] == 180
    repeat = capture("diesel-paused")[1]
    command("seek", frame=255)
    expired = capture("diesel-expired")[1]
    command("seek", frame=0)
    rewind = capture("diesel-rewound")[1]
    counts = [changed(before, after), changed(after, repeat), changed(before, rewind)]
    print(f"Smoke pixels changed on advance, pause, rewind vs original {counts}", flush=True)
    assert counts[0] > 60 and max(counts[1:]) < counts[0] / 4
    assert changed(before, expired) < counts[0] / 8, "Particle lifetime did not expire"
    command("seek", frame=20000000)
    assert capture()[0]["effects"]["particleTicks"] <= 600
    command("clearPreviewEffects")
    command("clearModel")


def audio(viewer, capture, media):
    command = viewer.command
    command("setPlaybackClock", fps=30)
    script = str(media / "trains/russian_loco_060da/script.ini")
    profile = command("getVehicleSounds", vehicleScript=script)["profile"]
    assert profile["events"]["sound_engine"] == "engine_train_diesel1", profile
    command("setSoundPreview", vehicleScript=script, role="sound_engine", volume=0)
    command("play")
    first = capture()[0]["effects"]["sound"]
    assert first["playing"] and first["queued"] and first["muted"], first
    # Keep one voice running longer than the 8.397 second WAV.
    until = time.monotonic() + 9
    while time.monotonic() < until:
        time.sleep(.25)
        sound = capture()[0]["effects"]["sound"]
        assert sound == first, sound
    command("pause")
    paused = command("getState")["effects"]["sound"]
    assert not paused["playing"] and paused["queued"], paused
    command("play")
    assert capture()[0]["effects"]["sound"] == first
    command("step")
    assert not capture()[0]["effects"]["sound"]["playing"]
    stopped = command("clearPreviewEffects")["effects"]["sound"]
    assert not stopped["playing"] and not stopped["queued"], stopped
    print("C3D loop queued beyond sample duration, paused, resumed and stopped (muted).", flush=True)
    command("setSoundPreview", expected=False, vehicleScript=script, role="not_a_role")
    command("setSoundPreview", event="horn_train1", loop=False)
    command("play")
    assert capture()[0]["effects"]["sound"]["playing"]
    until = time.monotonic() + 8
    while time.monotonic() < until and command("getState")["effects"]["sound"]["queued"]:
        time.sleep(.1)
    assert not capture()[0]["effects"]["sound"]["queued"], "Horn retriggered"
    command("resetPlaybackClock")
    print("C3D one-shot ended without retriggering.", flush=True)


def combined(viewer, capture, media):
    command = viewer.command
    loco = media / "dlc3/vehicles/br80"
    command("setPlaybackClock", fps=30)
    command("loadModel", model=str(loco / "main.nmf"), material=str(loco / "material.mtl"),
            shaderProfile="vehicle")
    command("setEditorCamera", x=-10, y=12.4, z=3, yaw=1.86225, pitch=0)
    result = command("loadAnimatedModel", model=str(loco / "wheels.nmf"),
                     material=str(loco / "material.mtl"), animation=str(loco / "wheels.naf"),
                     preserveView=True)
    assert result["effects"]["animation"]["frameCount"] == 96
    command("setParticlePreview", emitters=[
        dict(effect="trainsteam_black", position=dict(x=.04, y=13.7, z=2.34)),
        dict(effect="trainsteam_white", position=dict(x=1.25, y=10.707, z=2.3)),
        dict(effect="trainsteam_white", position=dict(x=-1.25, y=10.707, z=2.3))])
    result = command("setSoundPreview", vehicleScript=str(loco / "script.ini"), volume=0)
    assert result["effects"]["sound"]["event"] == "steamlocos_engine_train_steam"
    assert result["profile"]["parameters"]["engine_frq_add"] == .75
    for _ in range(3):
        capture()
    before = capture("br80-0")[1]
    command("seek", frame=50)
    after = capture("br80-50")[1]
    region = (50, 222, 590, 344)
    count = changed(before.crop(region), after.crop(region))
    print("BR 80 moving pixels in lower body", count, flush=True)
    assert count > 100
    command("play")
    state = capture()[0]["effects"]
    assert len(state["emitters"]) == 3
    assert state["sound"]["playing"] and state["sound"]["muted"]
    assert state["particleTicks"] >= 100
    command("pause")
    # Force the engine to recreate the device with all three effects loaded.
    command("setFrameStream", name="")
    command("resize", width=WIDTH + 16, height=HEIGHT + 16)
    restored = command("getState")["effects"]
    assert restored["animation"]["frameCount"] == 96
    assert restored["emitters"] == state["emitters"]
    assert restored["sound"]["event"] == state["sound"]["event"]
    assert not restored["sound"]["playing"]
    command("resize", width=WIDTH, height=HEIGHT)
    command("resetPlaybackClock")
    command("clearModel")


def gear(viewer, capture, media):
    command = viewer.command
    loco = media / "trains/russian_loco_163"
    command("setPlaybackClock", fps=30)
    command("loadModel", model=str(loco / "main.nmf"), material=str(loco / "material.mtl"),
            shaderProfile="vehicle")
    command("setEditorCamera", x=-6, y=11.15, z=4.5, yaw=1.57079633, pitch=0)
    for _ in range(3):
        capture()
    body = capture("vehicle-static")[1]
    selected = command("setRunningGear", speedKmh=40)["runningGear"]
    assert len(selected["parts"]) == 6, selected
    before = capture("vehicle-0")[1]
    command("step", frames=3)
    after = capture("vehicle-3")[1]
    command("setRunningGear", speedKmh=40, bogies=[dict(index=i, yaw=.2) for i in [0, 3]])
    turned = capture("vehicle-turned")[1]
    command("setRunningGear", expected=False, speedKmh=40, bogies=[dict(index=1, yaw=.2)])
    command("resetPlaybackClock")
    reset = capture("vehicle-reset")[1]
    counts = [changed(body, before), changed(before, after), changed(after, turned), changed(body, reset)]
    print("Gear pixels changed on enable, roll, yaw and reset", counts, flush=True)
    assert min(counts[1:3]) > 50 and max(counts[0], counts[3]) < counts[1] / 3
    command("clearModel")


def run(executable, root, output, checks):
    assert not output.is_relative_to(root)
    output.mkdir(parents=True, exist_ok=True)
    work = Path(tempfile.mkdtemp(prefix="playback-", dir=output))
    print(f"Evidence directory {work}", flush=True)
    isolated = work / executable.name
    shutil.copyfile(executable, isolated)
    viewer = HiddenViewer(isolated, root, work, "--camera-mode", "Off", "--phase", "day",
                          "--width", str(WIDTH), "--height", str(HEIGHT))
    try:
        name = "Local\\WO-Building-" + uuid.uuid4().hex
        with mmap.mmap(-1, 64 + WIDTH * HEIGHT * 4, tagname=name) as shared:
            viewer.command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)

            def capture(label=None):
                reply = viewer.command("captureEditorFrame")
                image = mapped_frame(shared, reply, WIDTH, HEIGHT).convert("RGB")
                if label:
                    image.save(work / (label + ".png"))
                return reply, image

            for check in checks:
                print("Checking", check, flush=True)
                if check == "timer":
                    timer(viewer, capture)
                elif check == "animation":
                    animation(viewer, capture, root / "media_soviet")
                elif check == "particles":
                    particles(viewer, capture, root / "media_soviet")
                elif check == "audio":
                    audio(viewer, capture, root / "media_soviet")
                elif check == "combined":
                    combined(viewer, capture, root / "media_soviet")
                    viewer.command("setFrameStream", name=name, width=WIDTH, height=HEIGHT)
                elif check == "gear":
                    gear(viewer, capture, root / "media_soviet")
            viewer.command("setFrameStream", name="")
    finally:
        viewer.close()
        (work / "viewer.log").write_text("\n".join(viewer.stderr), encoding="utf-8")
    assert viewer.process.returncode == 0, viewer.process.returncode


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("executable", "root", "output"):
        parser.add_argument(arg, type=Path)
    options = ["timer", "animation", "particles", "audio", "combined", "gear"]
    parser.add_argument("--checks", nargs="+", choices=options, default=options)
    args = parser.parse_args()
    run(args.executable.resolve(), args.root.resolve(), args.output.resolve(), args.checks)
