"""Tree placement in world metres. Store the resulting trees, never a live scatter recipe."""
from __future__ import annotations

import math
import random

import numpy as np
from PIL import Image, ImageDraw

from scene_editor_document import stroke_mask
from scene_editor_junction_map import junction_arms
from scene_editor_map import Track, _track_bounds


class TreeMap:
    """One map layer for the planted trees, with a reversible erase preview."""

    def __init__(self, doc):
        self.source = doc.root.find("vegetation")
        self.size = len(self.source) if self.source is not None else 0
        self.elements = []
        positions = []
        for element, x, z in doc.trees():
            self.elements.append(element)
            positions.append((x, z))
        self.positions = np.asarray(positions, dtype=float).reshape(-1, 2)
        self.erased = np.zeros(len(positions), dtype=bool)

    def matches(self, doc):
        # Planting appends, erasing removes, and undo replaces the XML section.
        source = doc.root.find("vegetation")
        return source is self.source and (source is None or len(source) == self.size)

    @staticmethod
    def radius(view):
        return max(1.7, min(22, 2.8 * view.scale))

    def image(self, view):
        image = Image.new("RGBA", (view.width, view.height))
        draw = ImageDraw.Draw(image)
        r = self.radius(view)
        u = (self.positions[:, 0] - view.x) * view.scale + view.width / 2
        v = (view.z - self.positions[:, 1]) * view.scale + view.height / 2
        visible = (~self.erased & (u > -r) & (v > -r) & (u < view.width+r) & (v < view.height+r))
        # One Tk image keeps the widget count independent of forest size.
        for x, y in zip(u[visible].tolist(), v[visible].tolist()):
            if r >= 3:
                draw.ellipse((x-r+1.4, y-r+2, x+r+1.4, y+r+2), fill=(100, 128, 85))
            draw.ellipse((x-r, y-r, x+r, y+r), fill=(35, 88, 60))
            if r >= 3:
                draw.ellipse((x-.8*r, y-.83*r, x+.5*r, y+.47*r), fill=(65, 131, 78))
        return image

    def nearest(self, view, u, v, margin):
        if not self.elements:
            return None
        x, z = view.world(u, v)
        distances = (self.positions[:, 0]-x)**2 + (self.positions[:, 1]-z)**2
        index = distances.argmin()
        if distances[index] <= ((self.radius(view)+margin)/view.scale)**2:
            return self.elements[index]
        return None

    def sweep(self, start, end, radius):
        self.erased |= stroke_mask(self.positions[:, 0], self.positions[:, 1], start, end, radius)
        return int(self.erased.sum())

    def targets(self):
        return [self.elements[i] for i in np.flatnonzero(self.erased)]


def row_points(start, end, spacing, offset=0.):
    """Return exact positions and the distance to the next tree on a continuation."""
    length = math.dist(start, end)
    if length < 1e-6 or spacing <= 0:
        return [], offset
    count = max(0, math.floor((length - offset + 1e-7) / spacing) + 1)
    dx, dz = (end[0] - start[0]) / length, (end[1] - start[1]) / length
    points = [(start[0] + dx * (offset + i * spacing), start[1] + dz * (offset + i * spacing))
              for i in range(count)]
    return points, offset + count * spacing - length


def _distance_to_segment(point, a, b):
    dx, dz = b[0] - a[0], b[1] - a[1]
    length2 = dx*dx + dz*dz
    if not length2:
        return math.dist(point, a)
    t = max(0., min(1., ((point[0]-a[0])*dx + (point[1]-a[1])*dz) / length2))
    return math.hypot(point[0]-a[0]-t*dx, point[1]-a[1]-t*dz)


class PlantingGround:
    """Keep automatic placement away from water, mapped infrastructure and existing trunks."""

    def __init__(self, doc, widths, clearance=1.5):
        self.doc = doc
        self.water = float(doc.world.get("waterLevel", "-inf"))
        self.clearance = clearance
        self.cells = {}
        for _, x, z in doc.trees():
            self.occupy((x, z))
        self.lines = []
        for element, ends in doc.segments():
            line = Track.from_path(element, ends)
            width = widths.get(element.get("definition")) or (3 if element.tag == "railway" else 9.2)
            self.lines.append((line, _track_bounds(line), width / 2 + 1.5))
        self.arms = []
        for junction in doc.root.findall("infrastructure/junction"):
            centre = float(junction.get("x", 0)), float(junction.get("z", 0))
            margin = (widths.get(junction.get("definition")) or 9.2) / 2 + 1.5
            self.arms.extend((centre, end, margin) for end in junction_arms(junction))
        self.buildings = [(float(b.get("x", 0)), float(b.get("z", 0)))
                          for b in doc.root.findall("buildings/building")]

    def _cell(self, point):
        return math.floor(point[0] / self.clearance), math.floor(point[1] / self.clearance)

    def occupy(self, point):
        self.cells.setdefault(self._cell(point), []).append(point)

    def crowded(self, point):
        i, j = self._cell(point)
        return any(math.dist(point, tree) < self.clearance
                   for a in range(i - 1, i + 2) for b in range(j - 1, j + 2)
                   for tree in self.cells.get((a, b), ()))

    def clear(self, point):
        x, z = point
        size = self.doc.size
        if max(abs(x), abs(z)) > size / 2:
            return False
        if self.water != -math.inf and self.doc.height_at(x, z) <= self.water:
            return False
        for line, (x0, z0, x1, z1), margin in self.lines:
            if x0-margin <= x <= x1+margin and z0-margin <= z <= z1+margin:
                if line.project(point, margin=0)[0] < margin:
                    return False
        if any(_distance_to_segment(point, a, b) < margin for a, b, margin in self.arms):
            return False
        # The map only knows building origins, not their model footprints.
        return all(math.dist(point, centre) >= 6 for centre in self.buildings)


class TreeBrush:
    """Scatter a disk once, then just the new area swept out by the moving disk."""

    def __init__(self, doc, widths, radius, density, species, rng=None):
        if radius <= 0 or density <= 0 or not species:
            raise ValueError("Choose a positive radius, density and at least one tree species.")
        self.radius = radius
        self.rate = density / 10000  # trees per hectare
        self.species = species
        self.rng = rng or random.Random()
        self.ground = PlantingGround(doc, widths, min(4., .36 / math.sqrt(self.rate)))
        self.last = None
        self.trail = []
        self.remainder = .5
        self.planted = 0

    def paint(self, point, remaining):
        if remaining <= 0 or point == self.last:
            return []
        r, rng = self.radius, self.rng
        start = self.last
        if start is None:
            area = math.pi * r*r

            def sample():
                angle = rng.uniform(0, math.tau)
                distance = r * math.sqrt(rng.random())
                return point[0] + distance*math.cos(angle), point[1] + distance*math.sin(angle)
        else:
            length = math.dist(start, point)
            dx, dz = (point[0]-start[0])/length, (point[1]-start[1])/length
            area = 2*r*length

            def sample():
                # At each lateral offset the advancing edge sweeps exactly 'length'.
                lateral = rng.uniform(-r, r)
                forward = math.sqrt(max(0., r*r - lateral*lateral)) + rng.random()*length
                return start[0]+forward*dx-lateral*dz, start[1]+forward*dz+lateral*dx

        amount = self.remainder + area * self.rate
        count = int(amount)
        self.remainder = amount - count
        if start is None:
            count = max(1, count)
        result = []
        for _ in range(count):
            if len(result) >= remaining:
                break
            for _ in range(8):
                spot = sample()
                # Suppress retraced areas, without packing the rejected trees onto the shore.
                if any(_distance_to_segment(spot, a, b) <= r for a, b in reversed(self.trail)):
                    break
                if not self.ground.clear(spot):
                    break
                if not self.ground.crowded(spot):
                    result.append((*spot, rng.choice(self.species)))
                    self.ground.occupy(spot)
                    break
        if start is not None:
            self.trail.append((start, point))
        self.last = point
        self.planted += len(result)
        return result
