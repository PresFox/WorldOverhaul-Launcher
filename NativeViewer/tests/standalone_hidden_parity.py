"""Compare two helpers with an explicit isolated game/content fixture, hidden.

Reuses the existing IPC harness. Never focuses a window or launches the game.
The game root must be a copied fixture: C3D creates terrain/tree caches there.
"""
import argparse
import hashlib
import json
import math
from pathlib import Path
import shutil
import subprocess

from road_users_hidden_smoke import HiddenViewer, citizens, actor_looks
from road_junctions_hidden_smoke import check_scene


def stable_state(value):
    return {k: v for k, v in value.items() if k not in ("id", "renderedFrames")}


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def inventory(content):
    return {str(p.relative_to(content)): sha(p)
            for kind in ("config", "vfx") for p in (content / kind).rglob("*")
            if p.is_file()}


def run_states(executable, game, content, output):
    mixed = content / "config/infrastructure/roads/custom/road_test_trees_mixed/road_test_trees_mixed.ini"
    states = {}
    viewer = HiddenViewer(executable, game, content, "--camera-mode", "Off", "--camera-start", "top")
    try:
        assert viewer.state()["hidden"] is True
        for junction in (False, True):
            viewer.command("loadRoad", definition=str(mixed), era="mid", length=200,
                           junctionScene=junction)
            viewer.command("setTime", hour=12)
            viewer.command("setPreviewFog", enabled=True)
            for era in ("old", "mid", "late"):
                viewer.command("setRoadEra", era=era)
                for season in ("grow", "harvest", "winter"):
                    viewer.command("setSeason", season=season)
                    state = viewer.state()
                    assert state["hidden"] is True
                    assert state["roadTreeCount"] > 0
                    assert len(citizens(state)) >= 20
                    if junction:
                        check_scene(state)
                    name = ("junction" if junction else "road") + "-" + era + "-" + season
                    states[name] = stable_state(state)
                    print("State", output.name, name, len(citizens(state)), "citizens", flush=True)
                grow = states[("junction" if junction else "road") + "-" + era + "-grow"]
                assert actor_looks(grow) != actor_looks(state), "Winter citizen looks did not change"
        before = viewer.state()
        viewer.command("loadRoad", expected=False, definition=str(output / "missing.ini"), era="mid", length=200)
        assert stable_state(before) == stable_state(viewer.state()), "Rejected load changed scene"
        viewer.command("resize", width=1280, height=720)
        resized = viewer.state()
        for key in ("camera", "modelInstances", "surfaceLayers", "roadTrees", "season", "timeOfDay"):
            assert before[key] == resized[key], key
        states["resized"] = stable_state(resized)
        viewer.command("renderFrame")
    finally:
        viewer.close()
        (output / "stderr.txt").write_text("\n".join(viewer.stderr), encoding="utf-8")
        (output / "states.json").write_text(json.dumps(states, indent=2), encoding="utf-8")
    return states


def capture(executable, game, content, output, name, era, season, junction):
    road = content / "config/infrastructure/roads/custom/road_test_trees_mixed/road_test_trees_mixed.ini"
    image = output / (name + ".png")
    startup = output / (name + ".jsonl")
    commands = [
        {"command": "setSeason", "season": season},
        {"command": "setTime", "hour": 12},
        {"command": "setCamera", "x": -26, "y": 31, "z": 9 if junction else -10,
         "yaw": math.pi / 4, "pitch": -.55},
    ]
    startup.write_text("".join(json.dumps({"id": i + 1, **c}) + "\n" for i, c in enumerate(commands)), encoding="utf-8")
    args = [str(executable), "--hidden", "--game-root", str(game), "--content-root", str(content),
            "--road", str(road), "--road-era", era, "--preview-fog", "--camera-mode", "Off",
            "--width", "1400", "--height", "700", "--frames", "120", "--startup", str(startup),
            "--capture-frame", str(image)]
    if junction:
        args.append("--road-junctions")
    (output / (name + ".command.json")).write_text(json.dumps(args, indent=2), encoding="utf-8")
    process = subprocess.Popen(args, cwd=executable.parent, stdout=subprocess.PIPE,
                               stderr=subprocess.PIPE, creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        stdout, stderr = process.communicate(timeout=120)
    except Exception:
        process.kill()
        process.communicate()
        raise
    (output / (name + ".stdout.txt")).write_bytes(stdout)
    (output / (name + ".stderr.txt")).write_bytes(stderr)
    assert process.returncode == 0 and image.is_file() and image.stat().st_size > 20000, (name, process.returncode, stderr)
    print("Captured", output.name, name, flush=True)
    return image


def run(baseline, current, game, content, output, state_only=False):
    output.mkdir(parents=True, exist_ok=False)
    before = inventory(content)
    result = {"game_root": str(game), "content_root": str(content), "helpers": {}, "images": []}
    states = {}
    for label, source in (("baseline", baseline), ("current", current)):
        target = output / label
        target.mkdir()
        executable = target / "WorldOverhaul.NativeViewer.exe"
        shutil.copy2(source, executable)
        result["helpers"][label] = {"source": str(source), "sha256": sha(executable)}
        states[label] = run_states(executable, game, content, target)
    assert states["baseline"] == states["current"], "State parity differs; inspect states.json files"
    result["state_cases"] = len(states["baseline"])
    result["state_parity"] = True
    if not state_only:
        from PIL import Image, ImageChops, ImageStat
        for name, era, season, junction in (("road-old-grow", "old", "grow", False),
                                           ("junction-mid-grow", "mid", "grow", True),
                                           ("junction-late-winter", "late", "winter", True)):
            paths = [capture(output / label / "WorldOverhaul.NativeViewer.exe", game, content,
                             output / label, name, era, season, junction) for label in ("baseline", "current")]
            images = [Image.open(path).convert("RGB") for path in paths]
            difference = ImageChops.difference(*images)
            stats = ImageStat.Stat(difference)
            result["images"].append({"case": name, "paths": [str(p) for p in paths],
                                     "sha256": [sha(p) for p in paths], "mean_absolute_rgb": stats.mean,
                                     "rms_rgb": stats.rms, "exact_pixels": difference.getbbox() is None})
    result["content_preserved"] = inventory(content) == before
    assert result["content_preserved"]
    result["passed"] = True
    (output / "result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps(result), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for name in ("baseline", "current", "game-root", "content-root", "output"):
        parser.add_argument("--" + name, required=True, type=Path)
    parser.add_argument("--state-only", action="store_true")
    args = parser.parse_args()
    run(args.baseline.resolve(), args.current.resolve(), args.game_root.resolve(),
        args.content_root.resolve(), args.output.resolve(), args.state_only)
