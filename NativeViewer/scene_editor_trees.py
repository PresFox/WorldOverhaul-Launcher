"""Tree placement in world metres. Store the resulting trees, never a live scatter recipe."""
from __future__ import annotations

import math
import random

from scene_editor_junction_map import junction_arms
from scene_editor_map import Track, _track_bounds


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
        if self.water != -math.inf:
            # Interpolate the same four samples as the viewer at the shoreline.
            h = self.doc.heights
            u, v = (.5 + x/size) * (len(h)-1), (.5 - z/size) * (len(h)-1)
            i, j = min(int(u), len(h)-2), min(int(v), len(h)-2)
            fx, fz = u-i, v-j
            height = ((1-fz) * ((1-fx)*h[j,i] + fx*h[j,i+1]) +
                      fz * ((1-fx)*h[j+1,i] + fx*h[j+1,i+1]))
            if height <= self.water:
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
