"""Read a miningOverhaul v1 map change without writing a changed game map.

Adapted from miningOverhaul 4f5dd05, tools/map_maker/{change_file,map_files,
packing}.py and miningOverhaul/{map_change.cpp,water_store.h}. Only the three
ground inputs and their results are needed. Terrain paint, trees, roads and
other unrelated patches are never opened or applied.
"""
from __future__ import annotations

import ctypes
from dataclasses import dataclass
import hashlib
import os
from pathlib import Path
import re
import struct

import numpy as np


SIDE = 2048
CELLS = SIDE * SIDE
CELL_METRES = 20000 / SIDE
_STEPS = 60000
_DDS_HEADER = 128
_INPUTS = {"script.ini": 1 << 20, "heightmap.dds": _DDS_HEADER + CELLS * 4, "collision.dta": CELLS * 2}
_LIMITS = {"height": CELLS * 4, "dug": CELLS * 4, "outside": CELLS // 8,
           "rest": 16 + CELLS * 14, "sources": CELLS * 4 + 65536, "culverts": 4 + CELLS * 8}


@dataclass
class MapWater:
    """Fields are [z, x], starting at (-10000, -10000), increasing towards +Z and +X.

    The ground and culvert beds are relative to sea level in metres. Only the
    simulation bed takes the lower of the two. Depth is in metres, the two
    face flows in m²/s and source in m³/s per cell. All arrays are float32
    except the boolean outside mask. Missing culverts are NaN.
    """
    name: str
    ground: np.ndarray
    depth: np.ndarray
    east: np.ndarray
    south: np.ndarray
    outside: np.ndarray
    culvert: np.ndarray
    source: np.ndarray


class _Reader:
    def __init__(self, data: bytes):
        self.data = data
        self.at = 0

    def take(self, count: int) -> bytes:
        start = self.at
        self.at += count
        if self.at > len(self.data):
            raise ValueError("Truncated map change")
        return self.data[start:self.at]

    def read(self, fmt: str):
        return struct.unpack("<" + fmt, self.take(struct.calcsize("<" + fmt)))

    def count(self, limit: int = 4096) -> int:
        n, = self.read("I")
        if n > limit:
            raise ValueError("Map change count exceeds its limit")
        return n

    def text(self) -> str:
        return self.take(self.read("H")[0]).decode("utf-8")

    def end(self):
        if self.at != len(self.data):
            raise ValueError("Unexpected trailing bytes in map change")


def _read_file(path: Path, limit: int) -> bytes:
    with path.open("rb") as stream:
        if os.fstat(stream.fileno()).st_size > limit:
            raise ValueError(f"{path.name} exceeds its size limit")
        data = stream.read(limit + 1)
    if len(data) > limit:
        raise ValueError(f"{path.name} exceeds its size limit")
    return data


def _unpack(name: str, packed: bytes) -> bytes:
    part = _Reader(packed)
    flags, = part.read("I")
    size = flags & 0x7fffffff
    if size > _LIMITS[name]:
        raise ValueError(f"Unpacked {name} is too large")
    if not size:
        part.end()
        return b""
    if os.name != "nt":
        raise OSError("Reading compressed map changes requires Windows Cabinet.dll")
    cabinet = ctypes.WinDLL("Cabinet.dll", use_last_error=True, winmode=0x800)  # System32 only
    handle, got = ctypes.c_void_p(), ctypes.c_size_t()
    buf = ctypes.create_string_buffer(size)
    algorithm = 4 if flags >> 31 else 5  # XPRESS_HUFF or LZMS
    if not cabinet.CreateDecompressor(algorithm, None, ctypes.byref(handle)):
        raise ctypes.WinError(ctypes.get_last_error())
    try:
        ok = cabinet.Decompress(handle, packed[4:], ctypes.c_size_t(len(packed) - 4),
                                buf, ctypes.c_size_t(size), ctypes.byref(got))
        if not ok or got.value != size:
            raise ValueError(f"Cannot decompress map part {name}")
        return buf.raw
    finally:
        cabinet.CloseDecompressor(handle)


def _check_path(name: str):
    for part in name.split("/"):
        if (not re.fullmatch(r"[\w.-][\w .-]*", part) or part.endswith((" ", "."))
                or re.fullmatch(r"(?i)(?:con|prn|aux|nul|com\d|lpt\d)(?:\..*)?", part)):
            raise ValueError(f"Unsafe map path {name!r}")


def _pins(head: _Reader) -> dict:
    pins = {}
    for _ in range(head.count()):
        name = head.text()
        _check_path(name)
        if name in pins:
            raise ValueError(f"Duplicate map file {name}")
        pins[name] = (head.read("Q")[0], head.take(32))
    return pins


def _verify(name: str, data: bytes, pin):
    if (len(data), hashlib.sha256(data).digest()) != pin:
        raise ValueError(f"Size or SHA-256 mismatch for {name}")


def _dug(data: bytes) -> np.ndarray:
    # Distances to alternate start/end boundaries in signed 7-bit groups.
    mask = np.zeros(CELLS, bool)
    start = end = folded = shift = 0
    inside = False
    for byte in data:
        folded |= (byte & 127) << shift
        if byte & 128:
            shift += 7
            if shift > 21:
                raise ValueError("Invalid dug distance")
            continue
        end += folded >> 1
        if folded & 1 or end > CELLS or (inside and end == start):
            raise ValueError("Invalid dug run")
        if inside:
            mask[start:end] = True
        start, inside = end, not inside
        folded = shift = 0
    if shift or inside:
        raise ValueError("Unfinished dug run")
    return mask.reshape(SIDE, SIDE)


def _deltas(data: bytes, width: int, count: int) -> np.ndarray:
    if len(data) != width * count:
        raise ValueError("Map value count differs from the number of cells")
    rows = np.frombuffer(data, np.uint8).reshape(width, count)
    folded = rows.T.copy().view(f"<u{width}").ravel().astype(np.int64)
    return (folded >> 1) ^ -(folded & 1)


def _dig(heights: np.ndarray, dug: np.ndarray, data: bytes) -> np.ndarray:
    """Recover west + north - northwest + delta in eighths of a rule step."""
    heights[dug] = _deltas(data, 4, np.count_nonzero(dug))
    # Within each dug run, height minus north is a running sum of deltas,
    # starting at the preceding unmodified cell. Pad the left edge with zero.
    x = np.arange(heights.shape[1] + 1)
    north = np.zeros(heights.shape[1], np.int64)
    for row, mask in zip(heights, dug):
        if mask.any():
            totals = np.cumsum(np.where(mask, row, 0))
            before = np.maximum.accumulate(np.where(np.r_[False, mask], 0, x))
            offset = np.r_[0, row - north - totals][before[1:]]
            row[mask] = (north + totals + offset)[mask]
        north = row
    values = (heights[dug] / (_STEPS * 8)).astype(np.float32)
    if np.any((values < 0) | (values > 1)):
        raise ValueError("Changed height lies outside the map's range")
    return values


_FLOOR = re.compile(rb"(?m)^([ \t]*\$WORLDPOSITION[ \t]+\S+[ \t]+)(\S+)")
_SCALE = re.compile(rb"(?m)^([ \t]*\$HEIGHTSCALE[ \t]+)(\S+)")


def _floor_scale(floor, scale):
    floor, scale = float(floor), float(scale)
    if not (abs(floor) <= 1e6 and 0.001 <= scale <= 1e6):
        raise ValueError("Invalid map floor or scale")
    return floor, scale


def _ground(folder, originals, results, floor_text, scale_text, steps, parts) -> np.ndarray:
    def original(name):
        path = (folder / name).resolve()
        if path.parent != folder:
            raise ValueError(f"Map input {name} resolves outside the map")
        data = _read_file(path, _INPUTS[name])
        _verify("original " + name, data, originals[name])
        return data

    script, dds, collision = (original(name) for name in ("script.ini", "heightmap.dds", "collision.dta"))
    old_y, old_s = _FLOOR.search(script), _SCALE.search(script)
    if not old_y or not old_s:
        raise ValueError("Missing world position or height scale in script.ini")
    old_floor, old_scale = _floor_scale(old_y[2], old_s[2])
    floor, scale = _floor_scale(floor_text, scale_text)
    if steps != 0:
        script = _FLOOR.sub(lambda m: m[1] + floor_text.encode(), script, count=1)
        script = _SCALE.sub(lambda m: m[1] + scale_text.encode(), script, count=1)
    elif (floor, scale) != (old_floor, old_scale):
        raise ValueError("Map change gives a different floor or scale for unchanged script.ini")
    _verify("changed script.ini", script, results.get("script.ini", originals["script.ini"]))
    if (len(dds) != _INPUTS["heightmap.dds"] or dds[84:88] != struct.pack("<I", 114)
            or len(collision) != _INPUTS["collision.dta"]):
        raise ValueError("Expected 2048-square R32F heightmap.dds and 16-bit collision.dta")
    picture = np.frombuffer(dds, "<f4", offset=_DDS_HEADER).reshape(SIDE, SIDE)
    rule = np.frombuffer(collision, "<u2").reshape(SIDE, SIDE).T  # Z first in collision.dta
    dug = _dug(_unpack("dug", parts["dug"]))
    if steps is None:
        heights = np.rint((rule / _STEPS * old_scale + old_floor - floor) / scale * _STEPS * 8).astype(np.int64)
        picture = ((picture.astype(np.float64) * old_scale + old_floor - floor) / scale).astype(np.float32)
        rule = (picture * np.float32(_STEPS)).astype("<u2")
    else:
        heights = (rule.astype(np.int64) + steps) * 8
        if steps:
            # With a whole-step shift the rounded DDS must stay in the
            # original rule interval. Nudge only values that crossed an edge.
            agreed = rule == np.trunc(picture * np.float32(_STEPS))
            picture = (picture.astype(np.float64) + steps / _STEPS).astype(np.float32)
            target = rule.astype(np.int32) + steps
            got = np.trunc(picture * np.float32(_STEPS))
            low, high = (got < target) & agreed, (got > target) & agreed
            picture[low] = (target[low] + .01) / _STEPS
            picture[high] = (target[high] + .99) / _STEPS
            rule = target.astype("<u2")
        else:
            picture, rule = picture.copy(), rule.copy()
    values = _dig(heights, dug, _unpack("height", parts["height"]))
    picture[dug] = values
    rule[dug] = (values * np.float32(_STEPS)).astype("<u2")
    _verify("changed heightmap.dds", dds[:_DDS_HEADER] + picture.tobytes(),
            results.get("heightmap.dds", originals["heightmap.dds"]))
    _verify("changed collision.dta", rule.T.tobytes(), results.get("collision.dta", originals["collision.dta"]))
    return (rule / _STEPS * scale + floor).astype(np.float32)


def _rest(data: bytes):
    r = _Reader(data)
    version, side, runs, kept = r.read("4I")
    if version != 1 or side != SIDE or runs > kept or kept > CELLS or len(data) != 16 + runs * 8 + kept * 6:
        raise ValueError("Invalid map water header")
    gaps, lengths = np.frombuffer(r.take(8 * runs), "<u4").reshape(2, runs).astype(np.int64)
    ends = np.cumsum(gaps + lengths)
    if (lengths == 0).any() or lengths.sum() != kept or (runs and ends[-1] > CELLS):
        raise ValueError("Invalid map water runs")
    edges = np.zeros(CELLS + 1, np.int8)
    edges[ends - lengths] = 1
    edges[ends] -= 1
    wet = np.cumsum(edges[:-1], dtype=np.int8).astype(bool)

    def field(dtype):
        # Delta sums wrap at 16 bits, including the first unsigned depth.
        values = np.cumsum(_deltas(r.take(kept * 2), 2, kept)).astype(dtype)
        out = np.zeros(CELLS, np.float32)
        out[wet] = values.astype(np.float32) * np.float32(.01)
        return out.reshape(SIDE, SIDE)

    return field(np.uint16), field(np.int16), field(np.int16)


def _sources(data: bytes):
    r = _Reader(data)
    source = np.zeros(CELLS, np.float32)
    seen = set()
    for _ in range(r.count()):
        key, flow, count = r.read("IfI")
        if not 0 < count <= CELLS or not 0 <= flow <= 100000 or key > 0x0FFFFFFF:
            raise ValueError("Invalid source id, flow or cell count")
        cells = np.frombuffer(r.take(count * 4), "<u4")
        if (cells >= CELLS).any():
            raise ValueError("Source outside the map")
        # StateOfMap in water.cpp keeps the first occurrence of each source id.
        if key not in seen:
            seen.add(key)
            np.add.at(source, cells, np.float32(flow) / np.float32(count))
    r.end()
    return source.reshape(SIDE, SIDE)


def _culverts(data: bytes):
    r = _Reader(data)
    rows = np.frombuffer(r.take(r.count(CELLS) * 8), [("cell", "<u4"), ("bed", "<f4")])
    r.end()
    if (rows["cell"] >= CELLS).any() or not (np.abs(rows["bed"]) <= 5000).all():
        raise ValueError("Invalid culvert bed or cell")
    culvert = np.full(CELLS, np.nan, np.float32)
    np.fmin.at(culvert, rows["cell"], rows["bed"])
    return culvert.reshape(SIDE, SIDE)


def read_map(media: Path, change: Path) -> MapWater:
    """Reconstruct the required fields in memory from media_soviet and a .wochange file."""
    body = _Reader(_read_file(change, 64 << 20))
    if body.take(8) != b"WOCHANGE" or body.read("I")[0] != 1:
        raise ValueError("Expected a WOCHANGE version 1 file")
    head = _Reader(body.take(body.count(1 << 20)))
    name = head.text()
    _check_path(name)
    media = media.resolve()
    folder = (media / name).resolve()
    if not folder.is_relative_to(media) or folder == media:
        raise ValueError("Map path resolves outside media_soviet")
    floor, scale = head.text(), head.text()
    whole, steps = head.read("Ii")
    if whole not in (0, 1) or (not whole and steps) or abs(steps) > _STEPS:
        raise ValueError("Invalid map height shift")
    originals, results = _pins(head), _pins(head)
    parts = {}
    for _ in range(head.count()):
        key = head.text()
        if key in parts or (key.startswith("file:") and key[5:] in _INPUTS):
            raise ValueError(f"Duplicate or unsupported map part {key!r}")
        parts[key] = body.take(head.read("I")[0])
    head.end()
    body.end()
    missing = (_INPUTS.keys() - originals.keys()) | (_LIMITS.keys() - parts.keys())
    if missing:
        raise ValueError("Missing required map inputs or parts: " + ", ".join(sorted(missing)))
    ground = _ground(folder, originals, results, floor, scale, steps if whole else None, parts)
    depth, east, south = _rest(_unpack("rest", parts["rest"]))
    outside = _unpack("outside", parts["outside"])
    if len(outside) != CELLS // 8:
        raise ValueError("Invalid size for map outside mask")
    mask = np.unpackbits(np.frombuffer(outside, np.uint8), bitorder="little").reshape(SIDE, SIDE).astype(bool)
    return MapWater(name, ground, depth, east, south, mask,
                    _culverts(_unpack("culverts", parts["culverts"])), _sources(_unpack("sources", parts["sources"])))
