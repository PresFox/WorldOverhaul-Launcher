"""Read the static building silhouette and roof datum used by the scene editor."""

from __future__ import annotations

from dataclasses import dataclass
from functools import lru_cache
from math import isfinite
from pathlib import Path
from stat import S_ISREG
from struct import Struct, iter_unpack
from struct import error as StructError

from scene_editor_buildings import _values


Point = tuple[float, float]

_MAX_FILE_BYTES = 64 * 1024 * 1024
_RECORD_HEADER = 0xE4
_U32 = Struct("<I")
_I16 = Struct("<h")
_GROUP_HEADER = Struct("<7I")
_POSITION = Struct("<3f")
_COMMON_STREAMS = ((0x08, 12), (0x20, 12), (0x100, 8), (0x200, 8), (0x400, 8), (0x800, 8))
_MAIN_STREAMS = _COMMON_STREAMS + ((0x10, 12), (0x10000, 4), (0x20000, 8))
_EXTRA_STREAMS = _COMMON_STREAMS + ((0x10, 16),)


@dataclass(frozen=True)
class BuildingGeometry:
    footprint: tuple[Point, ...]
    height: float

    @property
    def width(self) -> float:
        return max(x for x, _ in self.footprint) - min(x for x, _ in self.footprint)

    @property
    def depth(self) -> float:
        return max(z for _, z in self.footprint) - min(z for _, z in self.footprint)


def _hull(points) -> tuple[Point, ...]:
    ordered = sorted(set(points))
    if len(ordered) < 3:
        return tuple(ordered)

    def chain(vertices):
        output = []
        for point in vertices:
            while len(output) >= 2:
                a, b = output[-2], output[-1]
                if (b[0] - a[0]) * (point[1] - a[1]) > (b[1] - a[1]) * (point[0] - a[0]):
                    break
                output.pop()
            output.append(point)
        return output[:-1]

    return tuple(chain(ordered) + chain(reversed(ordered)))


def _stride(flags: int, streams) -> int:
    return _POSITION.size + sum(size for bit, size in streams if flags & bit)


def _nmf_groups(data: memoryview):
    # Follow the same packed streams as road_junction_mesh_parts.cpp. Geometry
    # record and group length fields vary between exporters.
    native = data[:6] == b"B3DMH\0"
    if len(data) < 20 or not (native or data[:8] == b"fromObj\0"):
        raise ValueError("Invalid NMF header")

    def require(end):
        if end > len(data):
            raise ValueError("Truncated NMF stream")

    materials = _U32.unpack_from(data, 8)[0]
    records = _U32.unpack_from(data, 12)[0]
    offset = 20 + materials * 64
    require(offset)
    for record in range(records):
        require(offset + 4)
        kind = _U32.unpack_from(data, offset)[0]
        if kind in (1, 2):
            if native and record == records - 1 and len(data) - offset < _RECORD_HEADER:
                break  # C3D tolerates a short final helper in some stock models.
            length = _RECORD_HEADER + 64 if kind == 1 else _U32.unpack_from(data, offset + 4)[0]
            if length < _RECORD_HEADER:
                raise ValueError("Invalid NMF helper")
            offset += length
            require(offset)
            continue
        if kind != 0:
            raise ValueError("Unsupported NMF record")

        groups = _U32.unpack_from(data, offset + _RECORD_HEADER)[0]
        if groups > 65536:
            raise ValueError("Invalid NMF draw-group count")
        cursor = offset + _RECORD_HEADER + 4
        for _ in range(groups):
            _, vertices, indices, subgroups, extras, flags, extra_flags = _GROUP_HEADER.unpack_from(data, cursor)
            if flags & ~0x70F3B or (extras and extra_flags & ~0xF38):
                raise ValueError("Unsupported NMF streams")
            if max(subgroups, extras) > 65536:
                raise ValueError("Invalid NMF stream count")
            indices -= indices % 3
            index_start = cursor + _GROUP_HEADER.size
            position_start = index_start + indices * 2
            cursor = position_start + vertices * _stride(flags, _MAIN_STREAMS)
            if flags & 0x40000:
                cursor += indices // 3 * 40
            cursor += extras * vertices * _stride(extra_flags, _EXTRA_STREAMS)
            require(cursor)
            for _ in range(subgroups):
                nodes = _I16.unpack_from(data, cursor + 10)[0]
                cursor += 12 + max(0, nodes) * 2
                require(cursor)

            if indices:
                referenced = {index for index, in iter_unpack("<H", data[index_start:position_start])}
                if max(referenced) >= vertices:
                    raise ValueError("Invalid NMF vertex index")
                yield (_POSITION.unpack_from(data, position_start + index * _POSITION.size) for index in referenced)
        offset = cursor


def _file_at(paths):
    for path in paths:
        try:
            info = path.stat()
        except OSError:
            continue
        if S_ISREG(info.st_mode):
            return path, info.st_mtime_ns, info.st_size
    return None


@lru_cache(maxsize=256)
def _model_geometry(path: Path, modified: int, size: int) -> BuildingGeometry | None:
    if size > _MAX_FILE_BYTES:
        return None
    try:
        with path.open("rb") as stream:
            data = stream.read(size + 1)
        if len(data) != size:
            return None
        hulls = []
        height = 0.0
        for vertices in _nmf_groups(memoryview(data)):
            points = set()
            for x, y, z in vertices:
                if not (isfinite(x) and isfinite(y) and isfinite(z)):
                    return None
                # Static building vertices are already in viewer X/Y/Z. The
                # scene places the authored y=0 datum at the local terrain.
                height = max(height, y)
                points.add((x, z))
            hulls.extend(_hull(points))
        if hulls:
            return BuildingGeometry(_hull(hulls), height)
    except (OSError, ValueError, StructError):
        return None
    return None


@lru_cache(maxsize=256)
def _config_models(path: Path, modified: int, size: int) -> tuple[str, ...]:
    models, _ = _values(path)
    return tuple(models)


@lru_cache(maxsize=256)
def _building_geometry(files) -> BuildingGeometry | None:
    models = [_model_geometry(*file) for file in files]
    if not models or any(model is None for model in models):
        return None
    if len(models) == 1:
        return models[0]
    return BuildingGeometry(_hull(point for model in models for point in model.footprint),
                            max(model.height for model in models))


def building_geometry(game: Path, render_config: str) -> BuildingGeometry | None:
    """Return the projected model hull and height above the placement datum in metres."""
    if not render_config:
        return None
    game = Path(game)
    requested = Path(render_config.replace("\\", "/"))
    config = _file_at((game / requested, game / "media_soviet" / requested))
    if config is None:
        return None
    media = game if game.name == "media_soviet" else game / "media_soviet"
    assets = []
    for value in _config_models(*config):
        relative = Path(value.replace("\\", "/"))
        model = _file_at((config[0].parent / relative, media / relative, game / relative))
        if model is None:
            return None
        assets.append(model)
    return _building_geometry(tuple(assets))
