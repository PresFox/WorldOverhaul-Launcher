"""Projection, relief shading and curved line work for the scene editor."""
from __future__ import annotations

import math
from dataclasses import dataclass

import numpy as np
from PIL import Image


@dataclass
class View:
    size: float
    width: int = 1
    height: int = 1
    zoom: float = 1
    x: float = 0
    z: float = 0

    @property
    def scale(self):
        return max(1, min(self.width, self.height) - 48) * self.zoom / self.size

    def screen(self, x, z):
        return self.width / 2 + (x - self.x) * self.scale, self.height / 2 - (z - self.z) * self.scale

    def world(self, u, v):
        return self.x + (u - self.width / 2) / self.scale, self.z - (v - self.height / 2) / self.scale

    def zoom_at(self, u, v, amount):
        x, z = self.world(u, v)
        self.zoom = min(32, max(1, self.zoom * amount))
        nx, nz = self.world(u, v)
        self.pan(x - nx, z - nz)

    def pan(self, dx, dz):
        limit = self.size * .5 * (1 - 1 / self.zoom)
        self.x = max(-limit, min(limit, self.x + dx))
        self.z = max(-limit, min(limit, self.z + dz))

    def bounds(self):
        edge = self.size / 2
        return (*self.screen(-edge, edge), *self.screen(edge, -edge))


def terrain_image(document):
    """Show the same elevations the XML describes, illuminated from the upper left."""
    h = document.heights
    dy, dx = np.gradient(h, document.size / (h.shape[0] - 1))
    brightness = np.clip((dx + dy) / np.sqrt(1 + dx * dx + dy * dy), -1, 1)
    # The green plain is the viewer datum, with cooler valleys and warmer hills.
    color = np.array([146, 174, 123], dtype=np.float32)
    rgb = color + np.tanh(h[:, :, None] / 18) * np.array([55, 17, 26], dtype=np.float32)
    rgb += brightness[:, :, None] * 60
    if "waterLevel" in document.world.attrib:
        water = float(document.world.get("waterLevel"))
        rgb[h < water - document.shoreline_tolerance] = (85, 151, 174)
    return Image.fromarray(np.clip(rgb, 0, 255).astype(np.uint8))


def visible_terrain(image, view):
    """Only sample the displayed part, even at 32x zoom."""
    left, top, right, bottom = map(round, view.bounds())
    x0, y0 = max(0, left), max(0, top)
    x1, y1 = min(view.width, right), min(view.height, bottom)
    if x1 <= x0 or y1 <= y0:
        return None
    scale = image.width / (right - left)
    box = ((x0 - left) * scale, (y0 - top) * scale,
           min(image.width, (x1 - left) * scale), min(image.height, (y1 - top) * scale))
    return x0, y0, image.resize((x1 - x0, y1 - y0), Image.Resampling.BILINEAR, box=box)


@dataclass(frozen=True)
class LinePlan:
    segments: tuple
    end: tuple[float, float]
    end_yaw: float
    bend: float
    length: float
    inner_radius: float


def plan_line(start, cursor, bend, width, minimum_radius, spacing=0., start_yaw=None):
    """Offset both ends along the local normals so both arcs have the same centre."""
    chord = math.dist(start, cursor)
    if chord < 1e-6:
        raise ValueError("Move the pointer away from the start.")
    if not math.isfinite(spacing) or spacing < 0 or (spacing and spacing < width):
        raise ValueError(f"Centre spacing must be at least {width:g} m.")
    half = spacing / 2
    # The inner line must clear the class radius even after conversion to
    # the viewer's single-precision length and sweep.
    limit = max(minimum_radius, width / 2) + half + .001
    max_turn = 2 * math.asin(min(1., chord / (2 * limit)))
    angle = math.copysign(min(abs(math.radians(bend)), max_turn), bend)
    yaw = math.atan2(cursor[0] - start[0], cursor[1] - start[1])
    end = cursor
    if start_yaw is not None:
        # A station exit or a continuing pair fixes the start tangent. The wheel steers
        # the new section and the pointer sets its chord length.
        yaw = start_yaw + angle / 2
        end = start[0] + chord * math.sin(yaw), start[1] + chord * math.cos(yaw)

    def offset(point, heading, distance):
        return point[0] + distance * math.cos(heading), point[1] - distance * math.sin(heading)

    end_yaw = yaw + angle / 2
    offsets = (-half, half) if spacing else (0.,)
    segments = tuple((offset(start, yaw - angle / 2, d), offset(end, end_yaw, d)) for d in offsets)
    radius = chord / (2 * math.sin(abs(angle) / 2)) if angle else math.inf
    return LinePlan(segments, end, end_yaw, math.degrees(angle),
                    radius * abs(angle) if angle else chord, radius - half)


def arc_points(start, end, degrees):
    """Sample a signed circular arc by its chord, in the viewer's X/Z plane."""
    if abs(degrees) < .001:
        return [start, end]
    a, b = start
    dx, dz = end[0] - a, end[1] - b
    angle = math.radians(degrees)
    radius = math.hypot(dx, dz) / (2 * math.sin(angle / 2))
    yaw = math.atan2(dx, dz) - angle / 2
    count = max(6, math.ceil(abs(degrees) / 3))
    return [(a + radius * (math.cos(yaw) - math.cos(yaw + angle * i / count)),
             b + radius * (math.sin(yaw + angle * i / count) - math.sin(yaw)))
            for i in range(count + 1)]


def sweep(element):
    if "radius" in element.attrib:
        return math.degrees(float(element.get("length", 100)) / float(element.get("radius")))
    return float(element.get("curve", 0))


def paths(document):
    for element, ends in document.segments():
        yield element, arc_points(*ends, sweep(element))


@dataclass(frozen=True)
class Track:
    """Track geometry resolved from XML, including segments using after or radius."""
    start: tuple[float, float]
    length: float
    yaw: float
    turn: float

    @classmethod
    def from_path(cls, element, points):
        x, z = points[0]
        u, v = points[-1]
        return cls((x, z), float(element.get("length", 100)),
                   math.atan2(u-x, v-z), math.radians(sweep(element)))

    def at(self, station):
        distance = station + self.length / 2
        angle = self.turn * distance / self.length
        chord = 2 * math.sin(angle / 2) * self.length / self.turn if self.turn else distance
        direction = self.yaw - self.turn / 2 + angle / 2
        return (self.start[0] + chord * math.sin(direction),
                self.start[1] + chord * math.cos(direction), direction + angle / 2)

    def project(self, point, margin=.01):
        x, z, _ = self.at(0)
        dx, dz = point[0] - x, point[1] - z
        along = dx * math.sin(self.yaw) + dz * math.cos(self.yaw)
        across = dx * math.cos(self.yaw) - dz * math.sin(self.yaw)
        curvature = self.turn / self.length
        station = math.atan2(along * curvature, 1 - across * curvature) / curvature if curvature else along
        # NativeViewer requires stations strictly inside the segment.
        limit = self.length / 2 - margin
        station = min(limit, max(-limit, station))
        return math.dist(point, self.at(station)[:2]), station


def _track_curvature(track):
    curvature = track.turn / track.length
    return curvature if abs(curvature) >= 1e-13 else 0.0


def _track_center(track):
    curvature = _track_curvature(track)
    if not curvature:
        return None
    x, z, yaw = track.at(0)
    radius = 1 / abs(curvature)
    sign = math.copysign(1, curvature)
    return x + sign * radius * math.cos(yaw), z - sign * radius * math.sin(yaw)


def _track_bounds(track):
    points = [track.at(-track.length / 2)[:2], track.at(track.length / 2)[:2]]
    curvature = _track_curvature(track)
    if curvature:
        _, _, yaw = track.at(0)
        low_heading, high_heading = sorted((yaw - track.turn / 2, yaw + track.turn / 2))
        for heading in (0, math.pi / 2, math.pi, 3 * math.pi / 2):
            first = math.ceil((low_heading - heading) / (2 * math.pi))
            last = math.floor((high_heading - heading) / (2 * math.pi))
            for turn in range(first, last + 1):
                station = (heading + turn * 2 * math.pi - yaw) / curvature
                if -track.length / 2 <= station <= track.length / 2:
                    points.append(track.at(station)[:2])
    return (min(point[0] for point in points), min(point[1] for point in points),
            max(point[0] for point in points), max(point[1] for point in points))


def intersections(road, rail):
    """Intersections of the supporting lines or circles, before clipping to the two segments."""
    road_center, rail_center = _track_center(road), _track_center(rail)
    road_is_line, rail_is_line = road_center is None, rail_center is None
    if road_is_line and rail_is_line:
        x1, z1, yaw1 = road.at(0)
        x2, z2, yaw2 = rail.at(0)
        d1, d2 = (math.sin(yaw1), math.cos(yaw1)), (math.sin(yaw2), math.cos(yaw2))
        determinant = d1[0] * d2[1] - d1[1] * d2[0]
        if abs(determinant) < 1e-10:
            return []
        dx, dz = x2 - x1, z2 - z1
        along_road = (dx * d2[1] - dz * d2[0]) / determinant
        return [(x1 + along_road * d1[0], z1 + along_road * d1[1])]

    if road_is_line or rail_is_line:
        line, center = (road, rail_center) if road_is_line else (rail, road_center)
        circle = rail if road_is_line else road
        x, z, yaw = line.at(0)
        direction = math.sin(yaw), math.cos(yaw)
        radius = circle.length / abs(circle.turn)  # arc length / sweep is its radius
        dx, dz = x - center[0], z - center[1]
        b = 2 * (dx * direction[0] + dz * direction[1])
        c = dx * dx + dz * dz - radius * radius
        discriminant = b * b - 4 * c
        if discriminant < -1e-8:
            return []
        root = math.sqrt(max(0.0, discriminant))
        stations = (-b / 2,) if root < 1e-9 else ((-b - root) / 2, (-b + root) / 2)
        return [(x + station * direction[0], z + station * direction[1]) for station in stations]

    dx, dz = rail_center[0] - road_center[0], rail_center[1] - road_center[1]
    distance = math.hypot(dx, dz)
    road_radius, rail_radius = road.length / abs(road.turn), rail.length / abs(rail.turn)
    if distance < 1e-10 or distance > road_radius + rail_radius + 1e-8 or distance < abs(road_radius - rail_radius) - 1e-8:
        return []
    along = (road_radius * road_radius - rail_radius * rail_radius + distance * distance) / (2 * distance)
    height_squared = road_radius * road_radius - along * along
    if height_squared < -1e-7:
        return []
    height = math.sqrt(max(0.0, height_squared))
    ux, uz = dx / distance, dz / distance
    base = road_center[0] + along * ux, road_center[1] + along * uz
    if height < 1e-9:
        return [base]
    return [(base[0] - height * uz, base[1] + height * ux),
            (base[0] + height * uz, base[1] - height * ux)]


def crossing_point(road: Track, rail: Track, road_width: float, rail_width: float):
    """Return the unique usable road/rail crossing point, or ``None``."""
    try:
        values = (road_width, rail_width, road.length, rail.length, road.turn, rail.turn,
                  road.yaw, rail.yaw, *road.start, *rail.start)
        if not all(math.isfinite(value) for value in values) or road_width <= 0 or rail_width <= 0 or \
                not 1 <= road.length <= 1000 or not 1 <= rail.length <= 1000 or \
                abs(road.turn) > math.pi + 1e-8 or abs(rail.turn) > math.pi + 1e-8:
            return None
    except (AttributeError, IndexError, OverflowError, TypeError, ValueError):
        return None
    if not road.turn and not rail.turn and abs(math.sin(road.yaw - rail.yaw)) < math.sin(math.pi / 4) - 1e-6:
        return None
    road_bounds, rail_bounds = _track_bounds(road), _track_bounds(rail)
    if (road_bounds[2] < rail_bounds[0] - 1e-7 or rail_bounds[2] < road_bounds[0] - 1e-7 or
            road_bounds[3] < rail_bounds[1] - 1e-7 or rail_bounds[3] < road_bounds[1] - 1e-7):
        return None

    interior = []
    for point in intersections(road, rail):
        road_error, road_station = road.project(point, margin=0)
        rail_error, rail_station = rail.project(point, margin=0)
        if road_error > 1e-5 or rail_error > 1e-5:
            continue
        if (abs(road_station) >= road.length / 2 - .001 or
                abs(rail_station) >= rail.length / 2 - .001):
            continue
        if not any(math.dist(point, previous[0]) <= .01 for previous in interior):
            interior.append((point, road_station, rail_station))
    if len(interior) != 1:
        return None

    point, road_station, rail_station = interior[0]
    road_yaw, rail_yaw = road.at(road_station)[2], rail.at(rail_station)[2]
    dot = abs(math.cos(road_yaw - rail_yaw))
    angle = math.acos(min(1.0, dot))
    if angle + 1e-6 < math.pi / 4:
        return None
    sine = math.sin(angle)
    road_room = (max(rail_width / 2, 2.2) + .55) / sine
    rail_room = (road_width / 2 + .3) / sine
    if (road.length / 2 - abs(road_station) < road_room - 1e-6 or
            rail.length / 2 - abs(rail_station) < rail_room - 1e-6):
        return None
    return point
