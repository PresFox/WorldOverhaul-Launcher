"""Hidden native road-user/fog integration and native PNG evidence.

Uses an isolated content snapshot. Never shows/focuses a window, launches the
game, deploys files or writes into installed catalogue/definition directories.
"""
import argparse
from functools import lru_cache
import hashlib
import json
import math
from pathlib import Path
import queue
import re
import subprocess
import struct
import threading
import time

from api_smoke import Viewer


class HiddenViewer(Viewer):
    def __init__(self, executable, root, content, *extra):
        self.process = subprocess.Popen(
            [str(executable), "--stdio", "--hidden", "--game-root", str(root),
             "--content-root", str(content), "--width", "960", "--height", "540", *extra],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
            text=True, encoding="utf-8", bufsize=1, cwd=executable.parent,
            creationflags=subprocess.CREATE_NO_WINDOW)
        self.messages, self.stderr, self.saved, self.next_id = queue.Queue(), [], [], 1
        threading.Thread(target=self._read, daemon=True).start()
        threading.Thread(target=self._errors, daemon=True).start()
        try:
            self.ready = self.wait(lambda m: m.get("event") == "ready", 90)
            self.hwnd = int(self.ready["hwnd"])
        except Exception:
            self.close()
            raise

    def command(self, command, expected=True, **fields):
        ident = self.next_id
        self.next_id += 1
        self.send({"id": ident, "command": command, **fields})
        result = self.wait(lambda m: m.get("id") == ident, 90)
        assert result.get("ok") is expected, result
        if not expected:
            assert result.get("error"), result
        return result


def hashes(content):
    paths = list((content / "config").rglob("*.ini")) + list((content / "vfx").rglob("*.json"))
    return {str(p.relative_to(content)): hashlib.sha256(p.read_bytes()).hexdigest() for p in paths}


def citizens(state):
    return {i["id"]: i for i in state["modelInstances"] if "_citizen_" in i["id"]}


@lru_cache(maxsize=256)
def mesh_bounds(filename):
    # Independent test readback of NMF positions. Native model origins can move
    # between coats: compare placed body centres/feet, not unrelated mesh origins.
    data = Path(filename).read_bytes()
    assert data.startswith((b"B3DMH", b"fromObj")), filename
    def u32(at):
        return struct.unpack_from("<I", data, at)[0]
    offset, lows, highs = 20 + u32(8) * 64, [math.inf]*3, [-math.inf]*3
    for _ in range(u32(12)):
        kind, length = struct.unpack_from("<ii", data, offset)
        if kind == 1:
            offset += 0xE4 + 64
            continue
        if kind == 2:
            offset += length
            continue
        assert kind == 0, (filename, offset, kind)
        cursor = offset + 0xE4 + 4
        for _ in range(u32(offset + 0xE4)):
            _, count, index_count, subgroups, extra_sets, flags, extra_flags = struct.unpack_from("<7I", data, cursor)
            index_count -= index_count % 3
            cursor += 28 + index_count * 2
            for point in struct.iter_unpack("<3f", data[cursor:cursor + count*12]):
                for axis in range(3):
                    lows[axis] = min(lows[axis], point[axis])
                    highs[axis] = max(highs[axis], point[axis])
            cursor += count*12
            cursor += count * sum(size for flag, size in ((8,12),(16,12),(32,12),(256,8),(512,8),(1024,8),(2048,8),(131072,8),(65536,4)) if flags & flag)
            if flags & 262144:
                cursor += index_count//3*40
            cursor += extra_sets*count*(12 + sum(size for flag, size in ((8,12),(16,16),(32,12),(256,8),(512,8),(1024,8),(2048,8)) if extra_flags & flag))
            for _ in range(subgroups):
                extra = struct.unpack_from("<h", data, cursor+10)[0]
                cursor += 12 + max(extra,0)*2
        offset = cursor
    assert all(math.isfinite(v) for v in lows+highs), filename
    return lows, highs


def identity_positions(state):
    result = {}
    for key, actor in citizens(state).items():
        low, high = mesh_bounds(actor["model"])
        scale, yaw, p = actor["scale"], actor["rotation"]["y"], actor["position"]
        cx, cz = (low[0]+high[0])*.5*scale, (low[2]+high[2])*.5*scale
        result[key] = tuple(round(v,3) for v in (p["x"]+math.cos(yaw)*cx+math.sin(yaw)*cz,
            p["y"]+low[1]*scale, p["z"]-math.sin(yaw)*cx+math.cos(yaw)*cz))
    return result


def actor_looks(state):
    return {key: (value["model"], value["material"]) for key, value in citizens(state).items()}


def vehicle_years(state, era, bounds):
    years = []
    for actor in state["modelInstances"]:
        if actor["shaderProfile"] != "vehicle" or not actor["id"].endswith("_0"):
            continue
        script = Path(actor["model"]).parent / "script.ini"
        assert script.is_file(), (actor["id"], script)
        text = script.read_text(encoding="utf-8-sig", errors="replace")
        match = re.search(r"(?im)^\s*\$AVAILABLE\s+(-?\d+)\s+(-?\d+)", text)
        assert match, script
        year = int(match.group(1))
        low, high = bounds[era]
        assert low <= year <= high, (era, year, script)
        years.append({"year": year, "model": actor["model"]})
    assert years, (era, state["roadUserDiagnostics"])
    return years


def same_view(before, after):
    for field in ("camera", "cameraMode", "season", "timeOfDay", "previewFog"):
        assert before[field] == after[field], (field, before[field], after[field])


def capture(executable, root, content, road, output, name, commands, fog=True, era="mid"):
    startup, image = output / (name + ".jsonl"), output / (name + ".png")
    startup.write_text("".join(json.dumps({"id": i + 1, **command}) + "\n" for i, command in enumerate(commands)), encoding="utf-8")
    assert not image.exists(), "Capture output must be fresh"
    # Bounded capture is CLI-only: a closed stdio command pipe intentionally
    # shuts the IPC helper down before it can finish its requested frames.
    args = [str(executable), "--hidden", "--game-root", str(root),
            "--content-root", str(content), "--road", str(road), "--road-era", era,
            "--camera-mode", "Off", "--width", "1400", "--height", "700",
            "--frames", "240", "--startup", str(startup), "--capture-frame", str(image)]
    if fog:
        args.append("--preview-fog")
    process = subprocess.Popen(args, cwd=executable.parent, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                               text=True, encoding="utf-8", creationflags=subprocess.CREATE_NO_WINDOW)
    try:
        stdout, stderr = process.communicate(timeout=120)
    except Exception:
        process.kill()
        process.communicate()
        raise
    (output / (name + ".stdout.jsonl")).write_text(stdout, encoding="utf-8")
    (output / (name + ".stderr.txt")).write_text(stderr, encoding="utf-8")
    assert process.returncode == 0 and image.is_file() and image.stat().st_size > 20000, (name, process.returncode, stdout, stderr)
    return str(image)


def run(executable, root, content, output, captures=True):
    output.mkdir(parents=True, exist_ok=True)
    before = hashes(content)
    settings = content / "config/core/settings.ini"
    original_settings = settings.read_bytes()
    white = content / "config/infrastructure/roads/custom/road_asphaltside_test_white/road_asphaltside_test_white.ini"
    mixed = content / "config/infrastructure/roads/custom/road_test_trees_mixed/road_test_trees_mixed.ini"
    result = {"viewer": str(executable), "fixture": str(content), "states": {}, "captures": []}
    viewer = None
    try:
        viewer = HiddenViewer(executable, root, content, "--camera-mode", "CenterOrbit")
        assert viewer.state()["hidden"] is True and viewer.state()["previewFog"]["enabled"] is False
        viewer.command("loadRoad", definition=str(white), era="mid", length=200)
        viewer.command("setPreviewFog", enabled=True)
        viewer.command("setTime", hour=9.5)
        viewer.command("setSeason", season="grow")
        initial = viewer.state()
        assert len(citizens(initial)) >= 30, (len(citizens(initial)), initial["roadUserDiagnostics"])
        assert len({look["model"] for look in citizens(initial).values()}) >= 3
        assert len({look["material"] for look in citizens(initial).values()}) >= 4
        result["states"]["initial"] = initial
        bounds = {"old": (-10000, 1929), "mid": (1930, 1979), "late": (1980, 10000)}
        for era in ("old", "mid", "late"):
            print("Checking hidden era/season:", era, flush=True)
            current_view = viewer.state()
            viewer.command("setRoadEra", era=era)
            era_state = viewer.state()
            same_view(current_view, era_state)
            result["states"][era + "_years"] = vehicle_years(era_state, era, bounds)
            viewer.command("setSeason", season="grow")
            grow = viewer.state()
            for season in ("harvest", "winter"):
                viewer.command("setSeason", season=season)
                state = viewer.state()
                result["states"][era + "_" + season] = state
                assert identity_positions(grow) == identity_positions(state), (era, season, "Placement changed")
                assert state["camera"] == grow["camera"] and state["timeOfDay"] == grow["timeOfDay"]
                if season == "winter":
                    assert actor_looks(grow) != actor_looks(state), (era, "Winter looks did not change")
        saved = viewer.state()
        viewer.command("setPreviewFog", expected=False, enabled=True, width=-1)
        assert viewer.state()["previewFog"] == saved["previewFog"]
        viewer.command("resize", width=1280, height=720)
        resized = viewer.state()
        same_view(saved, resized)
        assert identity_positions(saved) == identity_positions(resized)
        viewer.command("resize", width=1100, height=600)
        changed_aspect = viewer.state()
        for field in ("cameraMode", "season", "timeOfDay", "previewFog"):
            assert changed_aspect[field] == resized[field], (field, changed_aspect[field], resized[field])
        for field in ("yaw", "pitch"):
            assert changed_aspect["camera"][field] == resized["camera"][field]
        def radius(state):
            c=state["camera"]
            return math.sqrt(c["x"]**2+(c["y"]-state["groundElevation"])**2+c["z"]**2)
        assert radius(changed_aspect) <= radius(resized)+.001, "Changed-aspect zoom cap moved camera outward"
        result["states"]["resize_same_aspect"] = resized
        result["states"]["resize_changed_aspect"] = changed_aspect
        # Real selected-installation ranges are re-read when an era reloads.
        changed = original_settings.decode("utf-8-sig")
        changed = re.sub(r"(?m)^old=.*$", "old=BEFORE_1940", changed)
        changed = re.sub(r"(?m)^mid=.*$", "mid=1940_1989", changed)
        changed = re.sub(r"(?m)^late=.*$", "late=FROM_1990", changed)
        settings.write_bytes(changed.encode("utf-8"))
        new_bounds = {"old": (-10000, 1939), "mid": (1940, 1989), "late": (1990, 10000)}
        for era in ("old", "mid", "late"):
            print("Checking custom era boundary:", era, flush=True)
            viewer.command("setRoadEra", era=era)
            result["states"]["custom_" + era + "_years"] = vehicle_years(viewer.state(), era, new_bounds)
        settings.write_bytes(original_settings)
        viewer.command("loadRoad", definition=str(mixed), era="mid", length=200, preserveView=True)
        mixed_state = viewer.state()
        assert mixed_state["roadTreeCount"] > 0 and len(citizens(mixed_state)) > 0
        result["states"]["mixed"] = mixed_state
        viewer.command("renderFrame")
        viewer.close()
        viewer = None
        flag = HiddenViewer(executable, root, content, "--preview-fog")
        try:
            assert flag.state()["previewFog"]["enabled"] is True
        finally:
            flag.close()
        if captures:
            low = {"command": "setCamera", "x": -32, "y": 14, "z": -28, "yaw": .85, "pitch": -.08}
            for fog in (False, True):
                result["captures"].append(capture(executable, root, content, white, output,
                    "day_low_fog_" + ("on" if fog else "off"),
                    [low, {"command": "setSeason", "season": "grow"}, {"command": "setTime", "hour": 12}], fog))
            result["captures"].append(capture(executable, root, content, mixed, output, "night_winter",
                [low, {"command": "setSeason", "season": "winter"}, {"command": "setTime", "hour": 0}]))
            result["captures"].append(capture(executable, root, content, mixed, output, "overhead_grow",
                [{"command": "setCamera", "x": 0, "y": 85, "z": 0, "yaw": math.pi/2, "pitch": -math.pi/2},
                 {"command": "setSeason", "season": "grow"}, {"command": "setTime", "hour": 12}]))
            raised = {"command": "setCamera", "x": -80, "y": 60, "z": 0, "yaw": math.pi/2, "pitch": -.45}
            for fog in (False, True):
                result["captures"].append(capture(executable, root, content, white, output,
                    "day_raised_side_fog_" + ("on" if fog else "off"),
                    [raised, {"command": "setSeason", "season": "grow"}, {"command": "setTime", "hour": 12}], fog))
            # An isolated pre-1900 range exercises real native horse teams and
            # cart/joint assembly through C3D, rather than only CPU metadata.
            early = original_settings.decode("utf-8-sig")
            early = re.sub(r"(?m)^old=.*$", "old=BEFORE_1900", early)
            early = re.sub(r"(?m)^mid=.*$", "mid=1900_1979", early)
            try:
                settings.write_bytes(early.encode("utf-8"))
                result["captures"].append(capture(executable, root, content, white, output, "old_horses_1900",
                    [low, {"command": "setSeason", "season": "grow"}, {"command": "setTime", "hour": 12}], True, "old"))
            finally:
                settings.write_bytes(original_settings)
        result["source_preserved"] = hashes(content) == before
        assert result["source_preserved"], "Fixture definitions/catalogues changed"
        result["passed"] = True
    finally:
        settings.write_bytes(original_settings)
        if viewer:
            viewer.close()
        result["source_preserved_after_cleanup"] = hashes(content) == before
        (output / "road-users-result.json").write_text(json.dumps(result, indent=2), encoding="utf-8")
    print(json.dumps({"passed": result["passed"], "source_preserved": result["source_preserved"],
                      "citizens": len(citizens(result["states"]["initial"])), "captures": result["captures"]}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--viewer", required=True, type=Path)
    parser.add_argument("--game-root", required=True, type=Path)
    parser.add_argument("--content-root", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--no-captures", action="store_true")
    options = parser.parse_args()
    run(options.viewer.resolve(), options.game_root.resolve(), options.content_root.resolve(), options.output.resolve(), not options.no_captures)
