"""Read and place the external rail connectors authored for a building."""

from __future__ import annotations

from dataclasses import dataclass
from functools import lru_cache
import math
from pathlib import Path
import re


_RAIL_TOKENS = frozenset({
    "$CONNECTION_RAIL",
    "$CONNECTION_RAIL_ALLOWPASS",
    "$CONNECTION_RAIL_ALLOWPASS_INPUT",
    "$CONNECTION_RAIL_ALLOWPASS_OUTPUT",
    "$CONNECTION_RAIL_BORDER",
    "$CONNECTION_RAIL_HEIGHT",
})
_TYPED_TOKENS = frozenset({
    "$CONNECTION",
    "$CONNECTION_ALLOWPASS",
    "$CONNECTION_ALLOWPASS_INPUT",
    "$CONNECTION_ALLOWPASS_OUTPUT",
})
_BUILTIN_RAIL_TYPES = frozenset({"RAIL", "NARROW_GAUGE", "MONORAIL", "MAGLEV"})
_COMMENT = re.compile(r"//|--|[;#]")


@dataclass(frozen=True)
class StationPort:
    number: int
    token: str
    x: float
    y: float
    z: float
    yaw: float
    inner_x: float
    inner_y: float
    inner_z: float
    rail_class: str = ""


def _directives(path: Path):
    token = ""
    values = []
    for line in path.read_text(encoding="utf-8-sig", errors="replace").splitlines():
        # Some stock INIs disable the directive and leave its values on
        # following lines. Keep those values out of the preceding directive.
        if line.lstrip().startswith("--$"):
            if token:
                yield token, values
            token = ""
            continue
        parts = _COMMENT.split(line, maxsplit=1)[0].split()
        if not parts:
            continue
        if parts[0].startswith("$"):
            if token:
                yield token, values
            token = parts.pop(0).upper()
            values = []
        elif parts[0].casefold() == "end":
            break
        if token:
            values.extend(parts)
    if token:
        yield token, values


def _local_port(token: str, values: list[str], rail_class: str = "") -> StationPort | None:
    if len(values) != 6:
        return None
    try:
        numbers = tuple(float(value) for value in values)
    except ValueError:
        return None
    if not all(map(math.isfinite, numbers)):
        return None
    x, y, z, inner_x, inner_y, inner_z = numbers
    dx, dz = x - inner_x, z - inner_z
    if not (dx or dz):
        return None
    # The first XYZ is the port. The second gives its inward direction.
    yaw = math.degrees(math.atan2(dx, dz))
    return StationPort(0, token, x, y, z, yaw, inner_x, inner_y, inner_z, rail_class)


def _read_ports(path: Path) -> tuple[StationPort, ...]:
    ports = []
    typed = None
    type_name = ""
    for token, values in _directives(path):
        if token == "$INFRASTRUCTURE.CONNECTIONS":
            typed = []
            type_name = ""
        elif typed is not None:
            if token == "$INFRASTRUCTURE.CONNECTIONS_ADD":
                if type_name:
                    ports.extend(port for name, points in typed
                                 if (port := _local_port(name, points, type_name)) is not None)
                typed = None
            elif token == "$TYPE" and len(values) == 1 and not type_name:
                type_name = values[0].upper()
            elif token in _TYPED_TOKENS:
                typed.append((token, values))
            else:
                typed = None
        # The native ordinary record consumes six numeric values.
        elif token in _RAIL_TOKENS and (port := _local_port(token, values[:6])) is not None:
            ports.append(port)
    return tuple(ports)


@lru_cache(maxsize=256)
def _configured_rail_type(path: Path, modified_ns: int, size: int) -> str:
    fields = dict(_directives(path))
    name = fields.get("$INTERNAL_NAME", [])
    if fields.get("$MANAGER_ID") == ["1"] and len(name) == 1:
        return name[0].upper()
    return ""


def _rail_types(game: Path) -> set[str]:
    types = set(_BUILTIN_RAIL_TYPES)
    root = game / "WorldOverhaul/config/infrastructure/connections"
    for path in root.glob("*/*.ini"):
        try:
            stat = path.stat()
            name = _configured_rail_type(path, stat.st_mtime_ns, stat.st_size)
        except OSError:
            continue
        if name:
            types.add(name)
    return types


@lru_cache(maxsize=256)
def _cached_ports(path: Path, modified_ns: int, size: int) -> tuple[StationPort, ...]:
    # The file signature invalidates the parsed data when a Workshop asset is edited.
    return _read_ports(path)


def station_ports(game: Path, render_config: str, x: float, z: float, yaw: float) -> tuple[StationPort, ...]:
    """Return world X/Z, local Y, and outward yaw in degrees (+Z is zero)."""
    if not render_config:
        return ()
    requested = Path(render_config.replace("\\", "/"))
    if requested.is_absolute():
        config = requested
    else:
        # Match the NativeViewer's game-relative and media-relative lookups.
        config = game / requested
        if not config.is_file():
            config = game / "media_soviet" / requested
    if not config.is_file():
        return ()
    path = config.with_name("building.ini")
    try:
        stat = path.stat()
        ports = _cached_ports(path, stat.st_mtime_ns, stat.st_size)
    except OSError:
        return ()

    if any(port.rail_class for port in ports):
        rail_types = _rail_types(game)
        ports = tuple(port for port in ports if not port.rail_class or port.rail_class in rail_types)
    radians = math.radians(yaw)
    c, s = math.cos(radians), math.sin(radians)
    return tuple(StationPort(
        number, port.token,
        x + port.x * c + port.z * s, port.y, z + port.z * c - port.x * s,
        math.remainder(port.yaw + yaw, 360.),
        x + port.inner_x * c + port.inner_z * s, port.inner_y,
        z + port.inner_z * c - port.inner_x * s, port.rail_class,
    ) for number, port in enumerate(ports, 1))
