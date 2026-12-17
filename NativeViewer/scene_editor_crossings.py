"""Map markers for the crossing hardware shared by nearby road/rail pairs."""

from __future__ import annotations

from dataclasses import dataclass
import math
import xml.etree.ElementTree as ET

from scene_editor_document import SceneDocument
from scene_editor_map import Track, crossing_point


@dataclass(frozen=True)
class _Site:
    element: ET.Element
    point: tuple[float, float]
    road_yaw: float
    rail_yaw: float
    road_width: float
    rail_width: float


def _adjacent(a: _Site, b: _Site) -> bool:
    same_road = a.element.get("road") == b.element.get("road")
    same_rail = a.element.get("railway") == b.element.get("railway")
    if (not (same_road or same_rail) or a.element.get("set", "") != b.element.get("set", "")
            or a.element.get("closed", "false") != b.element.get("closed", "false")):
        return False
    if same_road:
        yaw, other_yaw = a.rail_yaw, b.rail_yaw
        span, clear_gap = a.rail_width + b.rail_width, 6
    else:
        yaw, other_yaw = a.road_yaw, b.road_yaw
        span, clear_gap = a.road_width + b.road_width, 3
    if abs(math.remainder(yaw - other_yaw, math.pi)) > math.radians(8):
        return False
    dx, dz = b.point[0] - a.point[0], b.point[1] - a.point[1]
    separation = abs(dx * math.cos(yaw) - dz * math.sin(yaw))
    return separation <= span / 2 + clear_gap and math.hypot(dx, dz) <= span + 5


def _centre(group: list[_Site]) -> tuple[float, float]:
    base = group[0]
    cosine, sine = math.cos(base.road_yaw), math.sin(base.road_yaw)
    bounds = []
    for site in group:
        dx, dz = site.point[0] - base.point[0], site.point[1] - base.point[1]
        x, z = dx * cosine - dz * sine, dx * sine + dz * cosine
        angle = site.rail_yaw - site.road_yaw
        # Account for the skewed track reaching farther along each paved edge.
        span = (site.rail_width + site.road_width * abs(math.cos(angle))) / abs(math.sin(angle))
        bounds.append((x - site.road_width / 2, x + site.road_width / 2, z - span / 2, z + span / 2))
    x = (min(left for left, _, _, _ in bounds) + max(right for _, right, _, _ in bounds)) / 2
    z = (min(low for _, _, low, _ in bounds) + max(high for _, _, _, high in bounds)) / 2
    return base.point[0] + x * cosine + z * sine, base.point[1] + z * cosine - x * sine


def crossing_groups(doc: SceneDocument, roads: dict[str, Track], tracks: dict[str, Track],
                    widths: dict[str, float]) -> list[tuple[tuple[ET.Element, ...], tuple[float, float]]]:
    """Find shared hardware footprints using the same geometry as the native viewer."""
    elements = {element.get("id"): element.get("definition") for element in doc.root.findall("infrastructure/*")
                if element.tag in ("road", "railway")}
    sites = []
    for element in doc.root.findall("infrastructure/crossing"):
        road_id, track_id = element.get("road"), element.get("railway")
        road, track = roads.get(road_id), tracks.get(track_id)
        if road is None or track is None:
            continue
        point = crossing_point(road, track, .1, .1)
        if point is None:
            continue
        _, road_station = road.project(point, margin=0)
        _, rail_station = track.project(point, margin=0)
        sites.append(_Site(element, point, road.at(road_station)[2], track.at(rail_station)[2],
                           widths.get(elements.get(road_id)) or 9.2, widths.get(elements.get(track_id)) or 3.0))

    result, used = [], set()
    for first in range(len(sites)):
        if first in used:
            continue
        used.add(first)
        indices = [first]
        # A pair can bring in another road or railway through a shared member.
        for index in indices:
            for other in range(first + 1, len(sites)):
                if other not in used and _adjacent(sites[index], sites[other]):
                    used.add(other)
                    indices.append(other)
        group = [sites[index] for index in sorted(indices)]
        result.append((tuple(site.element for site in group), _centre(group)))
    return result
