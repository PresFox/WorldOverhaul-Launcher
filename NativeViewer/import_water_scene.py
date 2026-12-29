"""Make an editable 2.5 km scene from a miningOverhaul map change and the player's map."""
from __future__ import annotations

import argparse
from pathlib import Path
import struct
import xml.etree.ElementTree as ET

import numpy as np

from map_water import CELL_METRES, MapWater, SIDE, read_map
from scene_editor_document import SceneDocument


CELLS = 256
SIZE = CELLS * CELL_METRES
GROUND_Y = 10.0
# WOFLOW01, little endian, row 0 at negative Z. See flow_simulation.cpp.
RECORD = np.dtype([("depth", "<f4"), ("east", "<f4"), ("south", "<f4"),
                   ("bed", "<f4"), ("flags", "<u4"), ("source", "<f4")])


def river_window(data: MapWater) -> tuple[int, int]:
    """Find the square with the most moving inland water, falling back to still water."""
    wet = (data.depth >= .05) & ~data.outside
    moving = wet & (data.depth > .5) & (np.hypot(data.east, data.south) > .3)
    if not wet.any():
        raise ValueError("No inland water on this map. Choose a window with --origin X Z.")
    sums = np.pad(moving if moving.any() else wet, ((1, 0), (1, 0))).astype(np.int32)
    sums.cumsum(0, out=sums)
    sums.cumsum(1, out=sums)
    counts = sums[CELLS:, CELLS:] - sums[:-CELLS, CELLS:] - sums[CELLS:, :-CELLS] + sums[:-CELLS, :-CELLS]
    z, x = np.unravel_index(counts.argmax(), counts.shape)
    return int(x), int(z)


def _terrain(data: MapWater, x: int, z: int, doc: SceneDocument) -> float:
    # One extra sample closes the positive edge. The editor uses a half-cell
    # raster and opposite row order. Every original node lands on an even index.
    xs = np.minimum(x + np.arange(CELLS + 1), SIDE - 1)
    zs = np.minimum(z + np.arange(CELLS, -1, -1), SIDE - 1)
    ground = data.ground[np.ix_(zs, xs)]
    bottom, top = float(ground.min()), float(ground.max())
    # Shift high mountain windows together with their culverts and water plane.
    shift = min(0., 500. - top)
    if bottom + shift < -500. or shift < -500.:
        raise ValueError("This window exceeds the scene height range. Pick a lower window.")
    doc.min_height = max(-500., min(bottom + shift - 1, 498.))
    doc.max_height = min(500., top + shift + 1)
    h = doc.heights
    h[::2, ::2] = ground + shift
    h[::2, 1::2] = (h[::2, :-1:2] + h[::2, 2::2]) * .5
    h[1::2] = (h[:-1:2] + h[2::2]) * .5
    return shift


def _records(data: MapWater, window: tuple, shift: float) -> np.ndarray:
    records = np.zeros((CELLS, CELLS), RECORD)
    for key in ("depth", "east", "south", "source"):
        records[key] = getattr(data, key)[window]
    bed = data.culvert[window]
    pipes = np.isfinite(bed)
    records["flags"] = data.outside[window]
    records["flags"][pipes] |= 2
    records["bed"][pipes] = bed[pipes] + (GROUND_Y + shift)
    return records


def _cameras(doc: SceneDocument, records: np.ndarray) -> None:
    # Aim at a current near the centre. Look inwards so the camera sees the
    # opposite bank rather than the cut edge behind it.
    wet = (records["depth"] >= .05) & (records["flags"] == 0)
    moving = wet & (np.hypot(records["east"], records["south"]) > .3)
    rows, cols = np.nonzero(moving if moving.any() else wet)
    x = z = depth = 0.
    if len(rows):
        i = np.argmin((rows - CELLS//2)**2 + (cols - CELLS//2)**2)
        x, z = (float(cols[i]) - CELLS/2) * CELL_METRES, (float(rows[i]) - CELLS/2) * CELL_METRES
        depth = float(records["depth"][rows[i], cols[i]])
    def eye_axis(target, offset):
        delta = offset if target > 0 else -offset
        return target + delta if abs(target + delta) < SIZE / 2 else target - delta

    eye = (eye_axis(x, 185), eye_axis(z, 365))
    height = max(doc.max_height, doc.height_at(x, z) + depth) + 255 - doc.height_at(*eye)
    doc.set_camera_start(eye, (x, z), min(1000, height), depth, 38)
    cameras = doc.root.find("cameras")
    overhead = ET.SubElement(cameras, "camera", id="overhead")
    top = GROUND_Y + doc.max_height
    ET.SubElement(overhead, "key", time="0", x="0", y=f"{top + 2550:.4f}",
                  z="-1", lookX="0", lookY=f"{top:.4f}", lookZ="0", fov="54")


def export_window(game: Path, data: MapWater, origin: tuple[int, int], output: Path) -> Path:
    """Write a new folder. Never apply the patch to an installed map or overwrite a scene."""
    output = output.resolve()
    if output.is_relative_to(game.resolve()):
        raise ValueError("Choose a new folder outside the game installation.")
    x, z = origin
    if not (0 <= x <= SIDE - CELLS and 0 <= z <= SIDE - CELLS):
        raise ValueError(f"Origin must be two grid indices from 0 to {SIDE - CELLS}.")
    window = np.s_[z:z + CELLS, x:x + CELLS]
    doc = SceneDocument(game, SIZE)
    shift = _terrain(data, x, z, doc)
    records = _records(data, window, shift)
    doc.world.set("timeOfDay", "15:20")
    if data.outside[window].any():
        doc.world.set("waterLevel", str(shift))
    doc.root.append(ET.Comment(f" Map window from cell ({x}, {z}), elevation shift {shift:g} m "))
    ET.SubElement(doc.root, "flowingWater", initial="river.water")
    _cameras(doc, records)
    ET.indent(doc.root)
    output.mkdir(parents=True, exist_ok=False)
    path = output / "river.xml"
    with (output / "river.water").open("xb") as file:
        file.write(struct.pack("<8sI", b"WOFLOW01", CELLS))
        file.write(records.tobytes())
    doc.save(path)
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--game-root", type=Path, required=True, help="Installation containing media_soviet")
    parser.add_argument("--change", type=Path, required=True, help="Corresponding .wochange file")
    parser.add_argument("--output", type=Path, required=True, help="New folder for XML, PNG and water")
    parser.add_argument("--origin", nargs=2, type=int, metavar=("X", "Z"),
                        help="First cell in the 2048-square map, 0 to 1792. Default finds a river.")
    args = parser.parse_args()
    try:
        data = read_map(args.game_root / "media_soviet", args.change)
        origin = tuple(args.origin) if args.origin else river_window(data)
        scene = export_window(args.game_root, data, origin, args.output)
    except (OSError, ValueError) as error:
        parser.error(str(error))
    print(f"{data.name} from cell {origin}, {SIZE:g} m square")
    print(scene)


if __name__ == "__main__":
    main()
