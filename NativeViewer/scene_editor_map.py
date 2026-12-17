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
        rgb[h <= water] = (85, 151, 174)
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


def paths(document):
    for element, ends in document.segments():
        degrees = float(element.get("curve", 0))
        if "radius" in element.attrib:
            degrees = math.degrees(float(element.get("length", 100)) / float(element.get("radius")))
        yield element, arc_points(*ends, degrees)
