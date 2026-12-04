"""Capture actual C3D footpath photos without opening a window or changing the supplied definitions."""
import argparse
import hashlib
import json
import math
import mmap
import struct
import uuid
from pathlib import Path

from PIL import Image, ImageChops
from road_users_hidden_smoke import HiddenViewer, same_view


def photo(viewer, revision, size):
    tag = "Local\\WO-Building-" + uuid.uuid4().hex
    with mmap.mmap(-1, 64 + size * size * 4, tagname=tag) as shared:
        viewer.command("captureFootpathIcon", expected=False, sceneRevision=revision - 1, size=size, name=tag)
        assert struct.unpack_from("<q", shared)[0] == 0, "Stale capture published a frame"
        reply = viewer.command("captureFootpathIcon", sceneRevision=revision, size=size, name=tag)
        sequence, width, height, stride, request = struct.unpack_from("<qIII4xq", shared)
        assert sequence == reply["frameSequence"] and sequence > 0 and sequence % 2 == 0
        assert (width, height, stride, request) == (size, size, size * 4, reply["id"])
        return Image.frombytes("RGB", (size, size), shared[64:], "raw", "BGRX"), reply


def project_to_crop(point, camera, width, height, size):
    # Independent perspective projection through the 45-degree vertical lens,
    # followed by the same integer centre crop the frame mapping receives.
    yaw, pitch = camera["yaw"], camera["pitch"]
    sy, cy, sp, cp = math.sin(yaw), math.cos(yaw), math.sin(pitch), math.cos(pitch)
    x, y, z = (point[k] - camera[k] for k in ("x", "y", "z"))
    depth = x * sy * cp + y * sp + z * cy * cp
    if depth <= 1:
        return None
    scale = .5 * height / (math.tan(math.pi / 8) * depth)
    return (
        width / 2 + (x * cy - z * sy) * scale - (width - size) // 2,
        height / 2 - (-x * sy * sp + y * cp - z * cy * sp) * scale - (height - size) // 2,
    )


def check_section(reply, state, size):
    camera = reply["captureCamera"]
    downward_degrees = -math.degrees(camera["pitch"])
    assert 54.9 <= downward_degrees <= 60.1, f"Expected a high oblique footpath photo, got {downward_degrees:.1f} degrees"
    start, end = reply["sectionStart"], reply["sectionEnd"]
    bounds = state["roadSurfaceBounds"]
    low, high = bounds["minimum"], bounds["maximum"]
    assert abs(start["x"] - end["x"]) < .001 and abs(start["y"] - end["y"]) < .001, (start, end)
    length = abs(end["z"] - start["z"])
    assert math.isclose(length, 15, abs_tol=.01), f"Expected a 15 m section; helper reported {length:.2f} m"
    ends = []
    width, height = state["width"], state["height"]
    for point in (start, end):
        assert all(low[k] - .01 <= point[k] <= high[k] + .01 for k in ("x", "y", "z")), (point, bounds)
        pixel = project_to_crop(point, camera, width, height, size)
        assert pixel and all(0 <= value < size for value in pixel), (point, pixel, size)
        # DefinitionIcon draws the entire crop into pixels 11..84 of a 96 px tile.
        ends.append({"world": point, "framePixel": pixel, "tilePixel": [11 + v * 74 / size for v in pixel]})
    # Measure where the physical centreline exits the real image on each side.
    # Bisection starts inside the image on a straight section, whose perspective
    # projection is a line. This fails a wide camera that only tags 15 m as its subject.
    def edge(outer):
        inside = (start["z"] + end["z"]) / 2
        def visible(z):
            pixel = project_to_crop(dict(start, z=z), camera, width, height, size)
            return pixel and all(0 <= v < size for v in pixel)
        if visible(outer):
            return outer
        for _ in range(24):
            test = (inside + outer) / 2
            if visible(test):
                inside = test
            else:
                outer = test
        return inside

    visible_from, visible_to = edge(low["z"]), edge(high["z"])
    visible_length = visible_to - visible_from
    assert length - .01 <= visible_length <= 2 * length, f"{visible_length:.2f} m of path visible in the 15 m photo"
    # Record actual Forestry roots and asset origins in the measured section,
    # independently of the camera's choice of subjects or any occlusion.
    placed = [(tree["type"], tree["position"]) for tree in state["roadTrees"]]
    placed.extend((item["model"], item["position"]) for item in state["modelInstances"]
                  if item["id"].startswith("road_object_"))
    inside = {}
    for asset, position in placed:
        if min(start["z"], end["z"]) <= position["z"] <= max(start["z"], end["z"]):
            pixel = project_to_crop(position, camera, width, height, size)
            if pixel and all(0 <= coord < size for coord in pixel):
                inside.setdefault(asset, []).append({"world": position, "framePixel": pixel})
    return {"viewport": [width, height], "cropSize": size, "downwardDegrees": downward_degrees, "sectionLengthMetres": length,
            "visibleCentrelineMetres": visible_length, "visibleStations": [visible_from, visible_to],
            "endpoints": ends, "captureCamera": camera, "assetOriginsInsideSection": inside}


def run(executable, game, content, output, source=None, draft=None):
    output.mkdir(parents=True, exist_ok=True)
    native = content / "config" / "infrastructure" / "footpaths" / "native"
    paths = [source] if source else [native / ident / (ident + ".ini") for ident in
                                     ("pedestrianway_brick", "pedestrianway_brick_lamps")]
    for width, height in ((960, 540), (300, 600), (1080, 210)):
        viewer = HiddenViewer(executable, game, content, "--width", str(width), "--height", str(height),
                              "--camera-mode", "Off", "--camera-start", "top")
        try:
            check_viewport(viewer, paths, draft, output, width, height)
        finally:
            viewer.close()
    print("PASS: zoomed 15 m footpath section inside square photos at normal, narrow and short viewport sizes, "
          "stale revision rejection, camera, weather and source preservation.")


def check_viewport(viewer, paths, draft, output, width, height):
    images = []
    for source in paths:
        ident, folder = source.stem, source.parent
        before = {p: hashlib.sha256(p.read_bytes()).digest() for p in folder.iterdir() if p.is_file()}
        viewer.command("loadRoad", definition=str(draft or source), sourceDefinition=str(source), length=250, era="mid")
        viewer.command("setCameraMode", mode="FirstPersonEditor")
        viewer.command("setTime", hour=22)
        viewer.command("setSeason", season="winter")
        state = viewer.state()
        assert (state["width"], state["height"]) == (width, height)
        size = min(384, width, height)
        frame, reply = photo(viewer, state["roadSceneRevision"], size)
        coverage = check_section(reply, state, size)
        after = viewer.state()
        same_view(state, after)
        for key in ("environment", "inputSuspended", "roadSceneRevision"):
            assert state[key] == after[key], key
        assert sum(high - low for low, high in frame.getextrema()) > 100, "Captured an empty or flat frame"
        suffix = "-narrow" if width < height else "-short" if height < 300 else ""
        frame.save(output / (ident + suffix + ".png"))
        (output / (ident + suffix + "-coverage.json")).write_text(json.dumps(coverage, indent=2), encoding="utf8")
        images.append(frame)
        assert before == {p: hashlib.sha256(p.read_bytes()).digest() for p in folder.iterdir() if p.is_file()}
    if len(images) == 2:
        assert ImageChops.difference(*images).getbbox(), "Adding the lamp left both pictures identical"


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    for arg in ("exe", "game", "content", "output"):
        parser.add_argument("--" + arg, type=Path, required=True)
    parser.add_argument("--source", type=Path, help="Use a single authored source definition")
    parser.add_argument("--draft", type=Path, help="Use a draft with the source definition's asset directory")
    args = parser.parse_args()
    if args.draft and not args.source:
        parser.error("--draft requires --source")
    run(args.exe.resolve(), args.game.resolve(), args.content.resolve(), args.output.resolve(),
        args.source and args.source.resolve(), args.draft and args.draft.resolve())
