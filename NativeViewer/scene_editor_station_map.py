"""Snap ordinary scene rail segments to the exact ends of a station's tracks."""
from __future__ import annotations

from dataclasses import dataclass
import math

from scene_editor_map import plan_line


@dataclass(frozen=True)
class StationTarget:
    building: str
    ports: tuple
    point: tuple[float, float]
    heading: float  # radians, facing out of the building
    level: float    # metres relative to the scene's ground datum
    spacing: float = 0.


def station_targets(ports, building, base, asset, paired):
    """Offer one socket per track or per adjacent parallel pair."""
    eligible = []
    for port in ports:
        if (port.rail_class or "RAIL") not in asset.connections:
            continue
        if asset.height:
            if port.y < 1:
                continue
        elif abs(port.y) > .5:
            # Underground stations need tunnels, which the viewer cannot draw.
            continue
        eligible.append(port)
    for p in eligible:
        a = math.radians(p.yaw)
        if not paired:
            yield StationTarget(building, (p,), (p.x, p.z), a, base + p.y)
            continue
        # Find only the next track to the right, independent of author order.
        neighbours = []
        for q in eligible:
            if q is p or abs(math.remainder(q.yaw - p.yaw, 360)) > .1 or abs(q.y - p.y) > .01:
                continue
            dx, dz = q.x - p.x, q.z - p.z
            across = dx * math.cos(a) - dz * math.sin(a)
            if across > .01 and abs(dx * math.sin(a) + dz * math.cos(a)) < .01:
                neighbours.append((across, q))
        if neighbours:
            spacing, q = min(neighbours, key=lambda pair: pair[0])
            if spacing >= asset.width:
                yield StationTarget(building, (p, q), ((p.x + q.x)/2, (p.z + q.z)/2),
                                    a, base + p.y, spacing)


def station_approach(start, target, asset, departure, heading, spacing):
    """A circular approach through two points has only one possible arrival tangent."""
    if heading is None:
        # A first, free pair can still match the platform spacing. Once a pair
        # is laid its next section must keep the same separation.
        spacing = target.spacing
    elif abs(spacing - target.spacing) > .01:
        raise ValueError(f"These platform tracks are {target.spacing:g} m apart. Start a new pair here.")
    dx, dz = target.point[0] - start[0], target.point[1] - start[1]
    chord = math.atan2(dx, dz)
    arrival = target.heading + math.pi
    # Deliberately joining two opposing sockets of the same building lays
    # the track through the station. Both tangents then face the other way.
    if departure and departure.building == target.building:
        heading += math.pi
        arrival += math.pi
    bend = 2 * math.remainder(arrival - chord, math.tau)
    if abs(bend) > math.pi + 1e-6:
        raise ValueError("Approach the station from outside, in front of this track.")
    if abs(bend) < 1e-6:
        bend = 0.
    if heading is not None and abs(math.remainder(chord - bend / 2 - heading, math.tau)) > 1e-5:
        raise ValueError("The track directions do not line up. Add an intermediate section first.")
    plan = plan_line(start, target.point, math.degrees(bend), asset.width, asset.min_radius, spacing)
    if abs(plan.bend - math.degrees(bend)) > 1e-5:
        raise ValueError(f"Approach too tight. Leave room for a {asset.min_radius:g} m radius.")
    return plan


@dataclass(frozen=True)
class BeamProfile:
    heights: tuple[tuple[float, float], ...]  # Above each span's own terrain datum.
    end_level: float  # Absolute, for the next section of the run.
    grade: float      # Signed percent, measured along the shorter arc of a pair.


def beam_ends(document, asset, tracks):
    """Keep the original beam elevation when starting again at a saved endpoint."""
    rails = {e.get("id"): e for e in document.root.findall("infrastructure/railway") if e.get("id")}
    levels = {}
    for key, element in rails.items():
        if element.get("definition") != asset.value or key not in tracks:
            continue
        start, end = document._railway_heights(element, rails)
        if not start:
            continue
        root = element
        while root.get("after"):
            root = rails[root.get("after")]
        base = document.height_at(float(root.get("x", 0)), float(root.get("z", 0)))
        track = tracks[key]
        for point, height in ((track.start, start), (track.at(track.length / 2)[:2], end)):
            levels[tuple(round(value, 5) for value in point)] = base + height
    return levels


def connection_profile(document, asset, plan, departure, arrival, level, target_level, start_m, end_m):
    """Snap to absolute station heights, then convert to each span's XML datum."""
    if not asset.height:
        for target in (departure, arrival):
            if target and any(abs(document.height_at(p.x, p.z) - target.level) > .5 for p in target.ports):
                raise ValueError("Level the ground at the station entrance before connecting this track.")
        return None
    ground = []
    offset = math.tan(math.radians(plan.bend) / 4) / 2
    for (x, z), (u, v) in plan.segments:
        mx, mz = (x + u)/2 - (v - z)*offset, (z + v)/2 + (u - x)*offset
        ground.append(document.height_at(mx, mz))
    base = sum(ground) / len(ground)
    if departure:
        level = departure.level
    if arrival:
        target_level = arrival.level
    if level is None:
        level = base + start_m
    if target_level is None:
        target_level = level if start_m == end_m else base + end_m
    def checked(h):
        if not asset.min_height - .0001 <= h <= asset.max_height + .0001:
            raise ValueError(f"Beam needs {h:.2f} m here. Allowed height {asset.min_height:g}–{asset.max_height:g} m.")
        return max(asset.min_height, min(asset.max_height, h))
    heights = tuple((checked(level - datum), checked(target_level - datum)) for datum in ground)
    distance = plan.inner_radius * abs(math.radians(plan.bend)) if plan.bend else plan.length
    rise = target_level - level
    grade = rise * 100 / distance
    if abs(rise) > distance * asset.max_grade / 100 + .0001:
        if not asset.max_grade:
            raise ValueError("This rail class requires a level beam.")
        required = math.ceil(abs(rise) * 10000 / asset.max_grade) / 100
        raise ValueError(f"Grade {abs(grade):.2f}% exceeds {asset.max_grade:g}%. Allow at least {required:g} m of track.")
    return BeamProfile(heights, target_level, grade)
