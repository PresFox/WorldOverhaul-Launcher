"""Hidden clock, sun and season checks using a road and native tester assets.

Captures are native C3D frames saved as PNGs at fixed camera and material season.
Never sends desktop input, activates a window, or launches the game.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import queue
import subprocess
import threading

from PIL import Image, ImageChops, ImageStat

from season_hidden_smoke import Viewer as HiddenViewer


class TimeViewer(HiddenViewer):
    """Reuse the hidden IPC harness with an explicit startup clock argument."""

    def __init__(self, executable, root, road, content_root, output, option, value):
        self.diagnostics = []
        self.messages = queue.Queue()
        self.next_id = 0
        self.output = output
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--game-root", str(root), "--road", str(road),
             "--content-root", str(content_root), "--road-era", "mid", "--road-length", "200",
             "--camera-mode", "point-orbit", "--camera-start", "top", option, value,
             "--width", "900", "--height", "500", "--hidden"],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", bufsize=1, cwd=root,
            creationflags=subprocess.CREATE_NO_WINDOW)

        def stdout():
            for line in self.process.stdout:
                try:
                    self.messages.put(json.loads(line))
                except ValueError:
                    self.messages.put({"fatal": line})
            self.messages.put({"eof": True})

        def stderr():
            self.diagnostics.extend(line.rstrip() for line in self.process.stderr)

        threading.Thread(target=stdout, daemon=True).start()
        threading.Thread(target=stderr, daemon=True).start()
        try:
            ready = self.read(180)
            assert ready.get("event") == "ready", ready
            assert "setPhase" in ready["capabilities"], ready
            self.hwnd = int(ready["hwnd"])
            self.assert_hidden()
        except BaseException:
            if self.process.poll() is None:
                self.process.kill()
                self.process.wait(timeout=5)
            (output / "ipc-stderr.log").write_text("\n".join(self.diagnostics), encoding="utf-8")
            raise


def close(a, b, tolerance=1e-5):
    return abs(a - b) < tolerance


def clock_state(state):
    return {key: state[key] for key in ("timeOfDay", "sunDirection", "daylight", "lighting")}


def validate_direction(state):
    direction = state["sunDirection"]
    assert all(math.isfinite(v) for v in direction.values()), direction
    assert close(sum(v * v for v in direction.values()), 1), direction


# Game cycle dates sampled at each pure preset and halfway through all four
# transitions. The four lighting rows use 06:30, noon, dusk and midnight.
CLOCK_CASES = (
    (0, 8.25, "night", "night", 0, 1),
    (4.5, 9, "night", "night", 0, 1),
    (5.25, 9.125, "night", "sunset", .5, .5),
    (6, 9.25, "sunset", "sunset", 0, 0),
    (6.5, 9.25 + 11 / 24, "sunset", "sunset", 0, 0),
    (6 + 21 / 22, 10.125, "sunset", "day", .5, 0),
    (12, 1.75, "day", "day", 0, 0),
    (17 + 5 / 6, 6.125, "day", "sunset", .5, 0),
    (18, 6.25, "sunset", "sunset", 0, 0),
    (20.25, 7, "sunset", "sunset", 0, 0),
    (20.625, 7.125, "sunset", "night", .5, .5),
    (21, 7.25, "night", "night", 0, 1),
    (24, 8.25, "night", "night", 0, 1),
)


def verify_clock(state, hour, date, source, destination, blend, darkness, phase=None):
    assert close(state["timeOfDay"], hour % 24), (hour, clock_state(state))
    light = state["lighting"]
    assert light["phase"] == phase, (hour, phase, light)
    assert (light["source"], light["destination"]) == (source, destination), (hour, light)
    for key, expected in (("cycleDate", date), ("blend", blend), ("darkness", darkness)):
        assert close(light[key], expected), (hour, key, light[key], expected)
    values = {"day": 0, "sunset": .5, "night": 1}
    assert close(state["daylight"], values[source] * (1 - blend) + values[destination] * blend)

    validate_direction(state)
    direction = tuple(state["sunDirection"][axis] for axis in "xyz")
    if phase is not None:
        expected = PHASE_DIRECTIONS[phase]
        assert all(close(a, b, 1e-6) for a, b in zip(direction, expected)), (phase, direction, expected)
    else:
        # Continuous clock seeks follow the folded sun/moon orbit.
        elapsed = (date + 4) % 13
        orbit = elapsed / 23 if elapsed < 11.5 else (elapsed - 11.5) / 3 + .5
        angle = 2 * math.pi * max(.03, min(.47, orbit, 1 - orbit))
        expected = (math.cos(angle) / math.sqrt(2), math.sin(angle) / math.sqrt(2), 1 / math.sqrt(2))
        assert all(close(a, b) for a, b in zip(direction, expected)), (hour, direction, expected)


# Steady native dates and their corresponding hours on the preview clock.
PHASE_CASES = {
    "day": (12.0, 1.75, "day", 0),
    "dusk": (18.75, 6.5, "sunset", 0),
    "night": (0.0, 8.25, "night", 1),
    "dawn": (6 + 3 / 11, 9.5, "sunset", 0),
}

# Measured on the native light used for the game comparison captures.
PHASE_DIRECTIONS = {
    "dawn": (0.6945819854736328, 0.1324985921382904, 0.7071067690849304),
    "day": (-3.0908619663705394e-8, 0.7071067690849304, 0.7071067690849304),
    "dusk": (-0.680885374546051, 0.1907750368118286, 0.7071067690849304),
    "night": (-3.0908619663705394e-8, 0.7071067690849304, 0.7071067690849304),
}


def verify_phase(state, phase):
    hour, date, preset, darkness = PHASE_CASES[phase]
    verify_clock(state, hour, date, preset, preset, 0, darkness, phase)
    light = state["lighting"]
    assert (light["cycleDate"], light["blend"], light["darkness"]) == (date, 0, darkness), light


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", type=Path, required=True)
    parser.add_argument("--game-root", type=Path, required=True)
    parser.add_argument("--road", type=Path, required=True)
    parser.add_argument("--content-root", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    executable = args.viewer.resolve(strict=True)
    root = args.game_root.resolve(strict=True)
    road = args.road.resolve(strict=True)
    content_root = args.content_root.resolve(strict=True)
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=False)
    evidence = {"startup": {}, "runtime": {}, "phaseStartup": {}, "phaseRuntime": {}}

    for phase in PHASE_CASES:
        run = output / ("ipc-phase-" + phase)
        run.mkdir()
        viewer = TimeViewer(executable, root, road, content_root, run, "--phase", phase)
        try:
            state = viewer.command("getState")
            verify_phase(state, phase)
            evidence["phaseStartup"][phase] = clock_state(state)
        finally:
            viewer.close()

    invalid_phase = subprocess.run(
        [str(executable), "--stdio", "--hidden", "--game-root", str(root), "--phase", "twilight"],
        cwd=root, input="", capture_output=True, text=True, encoding="utf-8", timeout=30,
        creationflags=subprocess.CREATE_NO_WINDOW)
    assert invalid_phase.returncode != 0 and "phase" in (invalid_phase.stdout + invalid_phase.stderr).lower(), (
        invalid_phase.returncode, invalid_phase.stdout, invalid_phase.stderr)

    for clock, expected_hour in (("06:30", 6.5), ("18.0", 18), ("24:00", 0)):
        run = output / ("ipc-" + clock.replace(":", "-"))
        run.mkdir()
        viewer = TimeViewer(executable, root, road, content_root, run, "--time", clock)
        try:
            initial = viewer.command("getState")
            case = next(case for case in CLOCK_CASES if case[0] == expected_hour)
            verify_clock(initial, *case)
            evidence["startup"][clock] = clock_state(initial)
            if clock != "06:30":
                continue
            ground = initial["groundElevation"]

            for phase in PHASE_CASES:
                viewer.command("setPhase", phase=phase)
                viewer.command("renderFrame")
                state = viewer.command("getState")
                verify_phase(state, phase)
                assert state["camera"] == initial["camera"] and state["season"] == initial["season"], state
                assert clock_state(state) == evidence["phaseStartup"][phase], (phase, clock_state(state))
                evidence["phaseRuntime"][phase] = clock_state(state)

            # The named dawn survives renderer recreation and bad requests.
            selected = clock_state(state)
            viewer.command("resize", width=880, height=480)
            viewer.command("renderFrame")
            assert clock_state(viewer.command("getState")) == selected
            for invalid in ({"phase": "twilight"}, {"phase": 0}, {"phase": None}, {}):
                viewer.command("setPhase", expected=False, **invalid)
                assert clock_state(viewer.command("getState")) == selected, invalid

            # An explicit clock seek clears the selection even at the identical date.
            hour, date, preset, darkness = PHASE_CASES["dawn"]
            viewer.command("setTime", hour=hour)
            timed = viewer.command("getState")
            verify_clock(timed, hour, date, preset, preset, 0, darkness)
            print("PASS: four named phases via CLI and IPC, invalid phases, resize and explicit time", flush=True)

            states = {}
            for case in CLOCK_CASES:
                hour = case[0]
                viewer.command("setTime", hour=hour)
                viewer.command("renderFrame")
                state = viewer.command("getState")
                verify_clock(state, *case)
                assert state["camera"] == timed["camera"] and state["season"] == timed["season"], state
                states[hour] = clock_state(state)
            assert states[6.5]["sunDirection"]["x"] > 0 > states[18]["sunDirection"]["x"], states
            for axis in "xyz":
                assert close(states[0]["sunDirection"][axis], states[12]["sunDirection"][axis]), states
            assert states[0] == states[24], states
            evidence["runtime"] = states

            baseline = viewer.command("getState")
            for invalid in (-0.1, 24.1, "09:00", None):
                viewer.command("setTime", expected=False, hour=invalid)
                state = viewer.command("getState")
                for key in ("timeOfDay", "sunDirection", "daylight", "lighting", "camera", "road", "roadEra", "season"):
                    assert state[key] == baseline[key], (invalid, key, state)

            viewer.command("setTime", hour=20.625)
            preserved = clock_state(viewer.command("getState"))
            for command, fields in (("resize", {"width": 800, "height": 450}),
                                    ("resetView", {}), ("setRoadEra", {"era": "late"})):
                viewer.command(command, **fields)
                viewer.command("renderFrame")
                assert clock_state(viewer.command("getState")) == preserved, command
            for season in ("winter", "grow", "harvest"):
                viewer.command("setSeason", season=season)
                viewer.command("renderFrame")
                state = viewer.command("getState")
                assert state["season"] == season and clock_state(state) == preserved, (season, clock_state(state))
            for amount in (0, .2, .5, .8, 1):
                viewer.command("setDaylight", value=amount)
                state = viewer.command("getState")
                assert close(state["daylight"], amount), state
                validate_direction(state)
            baseline = clock_state(viewer.command("getState"))
            viewer.command("setDaylight", expected=False, value=1.1)
            assert clock_state(viewer.command("getState")) == baseline
            print("PASS: clock, native sun direction, invalid commands, legacy daylight and persistence", flush=True)
        finally:
            viewer.close()
    print("PASS: HH:mm, decimal and 24:00 startup values", flush=True)

    # Frame the road and its surroundings from the same above-ground camera.
    camera = {"x": -8, "y": ground + 4, "z": -7, "yaw": math.atan2(6, 13), "pitch": -.25}
    startup = output / "capture-camera.jsonl"
    startup.write_text(json.dumps({"id": 1, "command": "setSeason", "season": "grow"}) + "\n"
                       + json.dumps({"id": 2, "command": "setCamera", **camera}) + "\n", encoding="utf-8")
    captures = []
    for label, clock in (("morning", "06:30"), ("noon", "12:00"), ("evening", "18:00"), ("midnight", "00:00")):
        capture = output / f"road-{label}.png"
        process = subprocess.run(
            [str(executable), "--game-root", str(root), "--road", str(road),
             "--content-root", str(content_root), "--road-era", "mid", "--road-length", "200",
             "--hidden", "--frames", "3", "--width", "700", "--height", "500", "--time", clock,
             "--startup", str(startup), "--capture-frame", str(capture)],
            cwd=root, capture_output=True, text=True, encoding="utf-8", timeout=180,
            creationflags=subprocess.CREATE_NO_WINDOW)
        (output / f"road-{label}.log").write_text(process.stdout + process.stderr, encoding="utf-8")
        assert process.returncode == 0, (label, process.returncode, process.stderr[-2000:])
        assert capture.is_file() and capture.stat().st_size > 1000, capture
        captures.append({"time": clock, "path": str(capture), "sha256": hashlib.sha256(capture.read_bytes()).hexdigest()})
        print(f"Captured {capture}", flush=True)
    evidence.update(status="passed", camera=camera, captures=captures)
    # Noon and midnight share a native direction. Check that the lighting
    # change is also visible on the rendered pavement.
    with Image.open(captures[1]["path"]) as noon_file, Image.open(captures[3]["path"]) as night_file:
        assert noon_file.size == night_file.size
        width, height = noon_file.size
        # The road angles across the frame. Keep this patch on the pavement,
        # inside the right-hand lane and clear of the shoulder.
        area = (64 * width // 100, 60 * height // 100, 72 * width // 100, 70 * height // 100)
        noon = noon_file.convert("L").crop(area)
        night = night_file.convert("L").crop(area)
        noon_light, night_light = (ImageStat.Stat(image).mean[0] for image in (noon, night))
        delta = ImageStat.Stat(ImageChops.difference(noon, night)).mean[0]
        assert delta > 8 and night_light < noon_light, (delta, noon_light, night_light)
        evidence["pavementLuminance"] = {"noon": noon_light, "midnight": night_light, "absoluteDifference": delta}
    (output / "results.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
    print(f"PASS native captures: pavement luminance at noon {noon_light:.1f}, midnight {night_light:.1f}", flush=True)


if __name__ == "__main__":
    main()
