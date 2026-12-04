"""Hidden native shadow checks and settled captures; no desktop input or game launch.

Use the tester installation as --game-root, a working isolated seasonal road as
--road/--content-root, and a fresh output directory in the development workspace.
The captures need human inspection: hashes are evidence identifiers, not proof
that shadows look correct.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import subprocess
import time

from season_hidden_smoke import Viewer


def rendered_state(viewer):
    before = viewer.command("getState")["renderedFrames"]
    viewer.command("renderFrame")
    deadline = time.monotonic() + 60
    while time.monotonic() < deadline:
        state = viewer.command("getState")
        if state["renderedFrames"] > before:
            return state
        time.sleep(.02)
    raise TimeoutError("Requested hidden frame did not finish")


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
    development_root = Path(__file__).resolve().parents[4]
    assert output.is_relative_to(development_root), "Keep test output in the development workspace"
    assert not output.is_relative_to(root), "Do not write test output into the tester installation"
    output.mkdir(parents=True, exist_ok=False)
    evidence = {"runtime": []}

    viewer = Viewer(executable, root, road, output, trees=True, content_root=content_root)
    try:
        initial = viewer.command("getState")
        ground = initial["groundElevation"]
        assert math.isfinite(ground), initial
        types = viewer.command("listTreeTypes")["types"]
        assert types, "Tree catalogue is empty"
        tree_type = next((t["type"] for t in types if "birch" in t["type"].lower()), types[0]["type"])
        trees = [{"id": "shadow-close", "type": tree_type, "position": {"x": -9, "y": ground, "z": 5}},
                 {"id": "shadow-second", "type": tree_type, "position": {"x": 13, "y": ground, "z": 25}}]
        camera = {"x": 0, "y": ground + 28, "z": -30, "yaw": 0, "pitch": -.6}
        viewer.command("replaceTrees", trees=trees)
        viewer.command("setCameraMode", mode="Off")
        viewer.command("setCamera", **camera)
        viewer.command("setTime", hour=9)

        # Exercise both values across device/render-target recreation.
        for enabled, size in ((False, (840, 460)), (True, (900, 500))):
            viewer.command("setEnvironment", shadows=enabled)
            state = rendered_state(viewer)
            assert state["environment"]["shadows"] is enabled, state
            before = state
            viewer.command("resize", width=size[0], height=size[1])
            state = rendered_state(viewer)
            assert state["environment"]["shadows"] is enabled, state
            for key in ("camera", "cameraMode", "groundElevation", "treeCount", "road", "roadEra", "timeOfDay"):
                assert state[key] == before[key], (key, before[key], state[key])
            evidence["runtime"].append({"shadows": enabled, "size": size, "renderedFrames": state["renderedFrames"]})

        # These render both the road's models and the native forest. A returned
        # command alone is insufficient; wait for a completed render each time.
        for hour in (0, 9):
            viewer.command("setTime", hour=hour)
            state = rendered_state(viewer)
            assert state["timeOfDay"] == hour and state["environment"]["shadows"] is True, state
            assert (state["sunDirection"]["y"] > 0) == (hour == 9), state
        for season in ("grow", "winter", "harvest"):
            viewer.command("setSeason", season=season)
            state = rendered_state(viewer)
            assert state["season"] == season and state["treeCount"] == 2, state
            assert state["environment"]["shadows"] is True and state["road"] == initial["road"], state
            assert all(abs(state["camera"][key] - camera[key]) < 1e-5 for key in camera), state
        evidence.update(groundElevation=ground, tree_type=tree_type, camera=camera, trees=trees)
        print("PASS: shadow toggle/resize persistence, day/night and road/forest seasonal renders", flush=True)
    finally:
        viewer.close()

    # Fixed framing and 360 native frames let terrain/forest streaming settle.
    # The daylight pair differs only in the shadow toggle; the third image
    # exposes the same scene at night without requiring desktop screenshots.
    captures = []
    for label, enabled, hour in (("day-on", True, 9), ("day-off", False, 9), ("night-on", True, 0)):
        commands = [{"command": "setEnvironment", "shadows": enabled},
                    {"command": "setTime", "hour": hour},
                    {"command": "setSeason", "season": "harvest"},
                    {"command": "replaceTrees", "trees": trees},
                    {"command": "setCameraMode", "mode": "Off"},
                    {"command": "setCamera", **camera}]
        startup = output / (label + ".jsonl")
        startup.write_text("".join(json.dumps({"id": i + 1, **command}) + "\n"
                                   for i, command in enumerate(commands)), encoding="utf-8")
        capture = output / (label + ".png")
        process = subprocess.run(
            [str(executable), "--game-root", str(root), "--road", str(road),
             "--content-root", str(content_root), "--road-era", "mid", "--road-length", "200",
             "--trees", "--hidden", "--frames", "360", "--width", "900", "--height", "500",
             "--startup", str(startup), "--capture-frame", str(capture)],
            cwd=root, capture_output=True, text=True, encoding="utf-8", timeout=180,
            creationflags=subprocess.CREATE_NO_WINDOW)
        (output / (label + ".log")).write_text(process.stdout + process.stderr, encoding="utf-8")
        assert process.returncode == 0, (label, process.returncode, process.stderr[-2000:])
        assert capture.is_file() and capture.stat().st_size > 1000, capture
        captures.append({"label": label, "shadows": enabled, "hour": hour, "frames": 360,
                         "path": str(capture), "sha256": hashlib.sha256(capture.read_bytes()).hexdigest()})
        print(f"Captured {capture}", flush=True)
    evidence.update(status="passed", visual_review="pending", captures=captures)
    (output / "results.json").write_text(json.dumps(evidence, indent=2), encoding="utf-8")
    print("PASS: settled hidden captures completed; inspect shadow placement and illumination", flush=True)


if __name__ == "__main__":
    main()
