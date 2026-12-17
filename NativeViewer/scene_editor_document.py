"""Small, UI-independent document model for the NativeViewer scene editor."""

from __future__ import annotations

import copy
import math
import os
from pathlib import Path
import shutil
import tempfile
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image


_SAMPLES = 513
_RESOURCE_ATTRIBUTES = {"definition", "renderConfig", "script"}
_HEIGHT_LIMIT = 500.0


def _number(value: float, label: str) -> float:
    result = float(value)
    if not math.isfinite(result):
        raise ValueError(f"{label} must be a finite number")
    return result


def _local_resource(value: str) -> bool:
    path = Path(value)
    if path.is_absolute():
        return False
    first = value.replace("\\", "/").split("/", 1)[0].casefold()
    return first not in {"worldoverhaul", "media_soviet"}


class SceneDocument:
    """Editable XML scene and a 513-square terrain height array.

    Heights are metres relative to the viewer's Y=10 ground plane. Array row 0
    represents positive world Z, and columns run from negative to positive X.
    Call :meth:`checkpoint` once before a grouped edit such as a brush stroke.
    """

    def __init__(self, game: Path, size: float = 600):
        self.game = Path(game)
        self.size = _number(size, "World size")
        if not 64 <= self.size <= 4000:
            raise ValueError("World size must be between 64 and 4000 metres")
        self.root = ET.Element("scene", {"version": "1"})
        self.world = ET.SubElement(self.root, "world", {"size": self._fmt(self.size)})
        self.heights = np.zeros((_SAMPLES, _SAMPLES), dtype=np.float32)
        self.path: Path | None = None
        self.min_height = 0.0
        self.max_height = 100.0
        self.dirty = False
        self._undo: list[tuple[ET.Element, np.ndarray, float, float]] = []
        self._redo: list[tuple[ET.Element, np.ndarray, float, float]] = []
        self._protected_images: set[Path] = set()
        self._managed_heightmap: Path | None = None
        self._tree_id = 1
        self._segment_id = 1

    @staticmethod
    def _fmt(value: float) -> str:
        return format(float(value), ".9g")

    @property
    def undo_available(self) -> bool:
        return bool(self._undo)

    @property
    def redo_available(self) -> bool:
        return bool(self._redo)

    def _snapshot(self) -> tuple[ET.Element, np.ndarray, float, float]:
        return copy.deepcopy(self.root), self.heights.copy(), self.min_height, self.max_height

    def checkpoint(self) -> None:
        self._undo.append(self._snapshot())
        del self._undo[:-48]
        self._redo.clear()

    def undo(self) -> bool:
        if not self._undo:
            return False
        self._redo.append(self._snapshot())
        self.root, self.heights, self.min_height, self.max_height = self._undo.pop()
        self.world = self.root.find("world")
        self.dirty = True
        return True

    def redo(self) -> bool:
        if not self._redo:
            return False
        self._undo.append(self._snapshot())
        self.root, self.heights, self.min_height, self.max_height = self._redo.pop()
        self.world = self.root.find("world")
        self.dirty = True
        return True

    def load(self, path: Path) -> None:
        path = Path(path).expanduser().resolve()
        if path.stat().st_size > 1024 * 1024:
            raise ValueError("A scene XML file can be at most 1 MiB")
        try:
            parser = ET.XMLParser(target=ET.TreeBuilder(insert_comments=True))
            tree = ET.parse(path, parser=parser)
            root = tree.getroot()
        except (OSError, ET.ParseError) as error:
            raise ValueError(f"Cannot load scene file {path}: {error}") from error
        if root.tag != "scene":
            raise ValueError("Scene XML must have a <scene> root element")
        world = root.find("world")
        if world is None:
            raise ValueError("Scene XML must contain a <world> element")
        try:
            size = float(world.get("size", "1000"))
            if not math.isfinite(size) or not 64 <= size <= 4000:
                raise ValueError
        except ValueError as error:
            raise ValueError("World size must be between 64 and 4000 metres") from error
        minimum = self._xml_number(world, "minHeight", 0.0)
        maximum = self._xml_number(world, "maxHeight", 100.0)
        if abs(self._xml_number(world, "waterLevel", 0.0)) > 500:
            raise ValueError("Water elevation must be within -500..500 metres")
        if not (-_HEIGHT_LIMIT <= minimum < maximum <= _HEIGHT_LIMIT) or maximum - minimum < .001:
            raise ValueError("Heightmap range must be within -500..500 metres and span at least 1 mm")
        heights = np.zeros((_SAMPLES, _SAMPLES), dtype=np.float32)
        source = None
        resource = world.get("heightmap")
        if resource:
            candidate = Path(resource)
            if candidate.is_absolute():
                source = candidate.resolve()
            elif resource.replace("\\", "/").split("/", 1)[0].casefold() in {"worldoverhaul", "media_soviet"}:
                source = (self.game / candidate).resolve()
            else:
                source = (path.parent / candidate).resolve()
            heights = self._decode(source, minimum, maximum)
        self.root, self.world, self.size = root, world, size
        self.min_height, self.max_height = minimum, maximum
        self.heights = heights
        self.path = path
        self._protected_images = {source} if source is not None else set()
        self._managed_heightmap = None
        self.dirty = False
        self._undo.clear()
        self._redo.clear()
        self._tree_id = self._next_id("tree")
        self._segment_id = self._next_id("road")

    @staticmethod
    def _decode(source: Path, minimum: float, maximum: float) -> np.ndarray:
        try:
            with Image.open(source) as image:
                width, height = image.size
                if (image.format != "PNG" or not 2 <= width <= 4096 or not 2 <= height <= 4096
                        or image.mode not in ("L", "I;16", "I;16B", "I")):
                    raise ValueError("Choose a grayscale PNG, 8 or 16 bits, 2 to 4096 pixels per side")
                denominator = 255.0 if image.mode == "L" else 65535.0
                pixels = np.asarray(image, dtype=np.float64)
        except (OSError, ValueError) as error:
            raise ValueError(f"Cannot load heightmap {source}: {error}") from error
        # The first and last samples lie exactly on the scene boundary. Match
        # the viewer's bilinear interpolation even for a two-pixel source.
        heights = minimum + pixels * ((maximum - minimum) / denominator)
        if heights.shape != (_SAMPLES, _SAMPLES):
            x = np.linspace(0, width - 1, _SAMPLES)
            y = np.linspace(0, height - 1, _SAMPLES)[:, None]
            i, j = x.astype(int), y.astype(int)
            row = heights[:, i] * (1 - (x - i)) + heights[:, np.minimum(i + 1, width - 1)] * (x - i)
            heights = row[j[:, 0]] * (1 - (y - j)) + row[np.minimum(j[:, 0] + 1, height - 1)] * (y - j)
        return heights.astype(np.float32)

    @staticmethod
    def _validate_height_range(minimum: float, maximum: float) -> None:
        minimum, maximum = _number(minimum, "Minimum terrain height"), _number(maximum, "Maximum terrain height")
        if not (-_HEIGHT_LIMIT <= minimum < maximum <= _HEIGHT_LIMIT) or maximum - minimum < .001:
            raise ValueError("Terrain range must be within -500..500 metres and span at least 1 mm")

    def import_heightmap(self, path: Path, minimum: float, maximum: float) -> None:
        """Import and resample a grayscale PNG, with one undo step on success."""
        minimum, maximum = _number(minimum, "Minimum terrain height"), _number(maximum, "Maximum terrain height")
        self._validate_height_range(minimum, maximum)
        source = Path(path).expanduser().resolve()
        imported = self._decode(source, minimum, maximum)
        # A failed decode or validation leaves the document and its history alone.
        self.checkpoint()
        self.heights = imported
        self.min_height, self.max_height = minimum, maximum
        self._protected_images.add(source)
        if source == self._managed_heightmap:
            self._managed_heightmap = None
        self._edited()

    @staticmethod
    def _xml_number(element: ET.Element, attribute: str, fallback: float) -> float:
        try:
            value = float(element.get(attribute, str(fallback)))
        except ValueError as error:
            raise ValueError(f"World {attribute} must be numeric") from error
        if not math.isfinite(value):
            raise ValueError(f"World {attribute} must be finite")
        return value

    def _next_id(self, prefix: str) -> int:
        used = {item.get("id") for item in self.root.iter() if item.get("id")}
        index = 1
        while f"{prefix}_{index}" in used:
            index += 1
        return index

    def _edited(self) -> None:
        self.dirty = True

    def brush(self, x: float, z: float, radius: float, delta: float) -> None:
        x, z = _number(x, "X coordinate"), _number(z, "Z coordinate")
        radius, delta = _number(radius, "Brush radius"), _number(delta, "Height change")
        if radius <= 0 or radius > self.size:
            raise ValueError("Brush radius must be greater than zero and no larger than the world")
        if not -self.size / 2 <= x <= self.size / 2 or not -self.size / 2 <= z <= self.size / 2:
            raise ValueError("Brush centre must be inside the world")
        spacing = self.size / (_SAMPLES - 1)
        column = (x + self.size / 2) / spacing
        row = (self.size / 2 - z) / spacing
        reach = radius / spacing
        left, right = max(0, math.floor(column - reach)), min(_SAMPLES - 1, math.ceil(column + reach))
        top, bottom = max(0, math.floor(row - reach)), min(_SAMPLES - 1, math.ceil(row + reach))
        rr, cc = np.ogrid[top:bottom + 1, left:right + 1]
        distance = np.hypot((cc - column) * spacing, (rr - row) * spacing)
        weight = np.clip(1.0 - distance / radius, 0.0, 1.0)
        # Smoothstep gives a soft edge and zero change at the brush boundary.
        weight = weight * weight * (3.0 - 2.0 * weight)
        changed = self.heights[top:bottom + 1, left:right + 1] + (delta * weight).astype(np.float32)
        new_min, new_max = min(float(self.heights.min()), float(changed.min())), max(float(self.heights.max()), float(changed.max()))
        if new_min < -_HEIGHT_LIMIT or new_max > _HEIGHT_LIMIT:
            raise ValueError("Terrain edits must stay within -500..500 metres")
        self.heights[top:bottom + 1, left:right + 1] = changed
        self.min_height, self.max_height = min(self.min_height, new_min), max(self.max_height, new_max)
        self._edited()

    def add_tree(self, x: float, z: float, tree_type: str) -> ET.Element:
        x, z = _number(x, "Tree X coordinate"), _number(z, "Tree Z coordinate")
        if not tree_type or not tree_type.strip():
            raise ValueError("Tree type is required")
        if len(tree_type) > 63:
            raise ValueError("Tree type cannot exceed 63 characters")
        if abs(x) > self.size / 2 or abs(z) > self.size / 2:
            raise ValueError("Tree position must be inside the world")
        identifiers = [item.get("id") for item in self.root.iter() if item.get("id")]
        if len(identifiers) >= 512:
            raise ValueError("Scene supports at most 512 identified items")
        total_trees = sum(int(item.get("count", "1")) for item in self.root.findall("./vegetation/*"))
        if total_trees >= 4096:
            raise ValueError("Vegetation is limited to 4096 trees")
        vegetation = self.root.find("vegetation")
        if vegetation is None:
            vegetation = ET.SubElement(self.root, "vegetation")
        while self.root.find(f".//*[@id='tree_{self._tree_id}']") is not None:
            self._tree_id += 1
        element = ET.SubElement(vegetation, "tree", {
            "id": f"tree_{self._tree_id}", "type": tree_type,
            "x": self._fmt(x), "z": self._fmt(z),
        })
        self._tree_id += 1
        self._edited()
        return element

    def add_segment(self, kind: str, definition: str, x1: float, z1: float, x2: float, z2: float,
                    curve: float = 0, height: float = 0) -> ET.Element:
        if kind not in {"road", "railway"}:
            raise ValueError("Segment kind must be 'road' or 'railway'")
        if not definition or not definition.strip():
            raise ValueError("A game-relative segment definition is required")
        x1, z1, x2, z2 = (_number(v, "Endpoint coordinate") for v in (x1, z1, x2, z2))
        curve, height = _number(curve, "Curve"), _number(height, "Height")
        if height < 0 or height > 100 or (kind == "road" and height != 0):
            raise ValueError("Only railway segments may have a positive raised height")
        if kind == "railway" and height not in (0,) and height < 1:
            raise ValueError("Raised railway height must be at least one metre")
        if abs(curve) > 180:
            raise ValueError("Curve must be between -180 and 180 degrees")
        dx, dz = x2 - x1, z2 - z1
        chord = math.hypot(dx, dz)
        if chord <= 1e-6:
            raise ValueError("Segment endpoints must be different")
        if curve == 0:
            length = chord
            yaw = math.degrees(math.atan2(dx, dz))
            mx, mz = (x1 + x2) / 2, (z1 + z2) / 2
        else:
            angle = math.radians(curve)
            half_sine = math.sin(angle / 2)
            if abs(half_sine) < 1e-10:
                raise ValueError("Curved segment endpoints cannot form a full-circle loop")
            length = chord * angle / (2 * half_sine)
            if length <= 0 or not math.isfinite(length):
                raise ValueError("Curve and endpoint order do not form a valid segment")
            yaw = math.degrees(math.atan2(dx, dz))
            curvature = angle / length
            arc_x = 2 * math.sin(angle / 4) ** 2 / curvature
            mx = (x1 + x2) / 2 - arc_x * math.cos(math.radians(yaw))
            mz = (z1 + z2) / 2 + arc_x * math.sin(math.radians(yaw))
        if not 1 <= length <= 1000:
            raise ValueError("Segment length must be between 1 and 1000 metres")
        if max(abs(x1), abs(x2), abs(z1), abs(z2)) > self.size / 2:
            raise ValueError("Segment endpoints must be inside the world")
        if any(abs(value) > 2000 for value in (mx, mz)):
            raise ValueError("Segment midpoint must be within 2000 metres of the scene origin")
        if curve:
            half_sweep = abs(curve) / 2
            first = math.ceil((yaw - half_sweep) / 90)
            last = math.floor((yaw + half_sweep) / 90)
            curvature = math.radians(curve) / length
            for cardinal in range(first, last + 1):
                station = (cardinal * 90 - yaw) / curve * length
                angle = station * curvature
                local_x = 2 * math.sin(angle / 2) ** 2 / curvature
                local_z = math.sin(angle) / curvature
                point_x = mx + local_x * math.cos(math.radians(yaw)) + local_z * math.sin(math.radians(yaw))
                point_z = mz - local_x * math.sin(math.radians(yaw)) + local_z * math.cos(math.radians(yaw))
                if max(abs(point_x), abs(point_z)) > self.size / 2 + .001:
                    raise ValueError("Curved segment extends outside the world")
        infrastructure = self.root.find("infrastructure")
        if infrastructure is None:
            infrastructure = ET.SubElement(self.root, "infrastructure")
        identified = [item.get("id") for item in self.root.iter() if item.get("id")]
        if len(identified) >= 512:
            raise ValueError("Scene supports at most 512 identified items")
        while f"{kind}_{self._segment_id}" in identified:
            self._segment_id += 1
        attributes = {
            "id": f"{kind}_{self._segment_id}", "definition": definition,
            "x": self._fmt(mx), "z": self._fmt(mz), "yaw": self._fmt(yaw),
            "length": self._fmt(length),
        }
        if curve:
            attributes["curve"] = self._fmt(curve)
        if kind == "railway" and height:
            attributes["height"] = self._fmt(height)
        element = ET.SubElement(infrastructure, kind, attributes)
        self._segment_id += 1
        self._edited()
        return element

    def remove(self, element: ET.Element) -> None:
        if element is self.root or element is self.world:
            raise ValueError("The scene root and world settings cannot be removed")
        target_id = element.get("id")
        if target_id:
            for other in self.root.iter():
                if other is element:
                    continue
                for key in ("after", "road", "railway", "from", "to", "target", "route"):
                    if other.get(key, "").split(":", 1)[0] == target_id:
                        raise ValueError(f"Cannot remove {target_id} while {other.tag} {other.get('id', '')} refers to it")
        for parent in self.root.iter():
            if element in list(parent):
                parent.remove(element)
                self._edited()
                return
        raise ValueError("Element is not part of this scene")

    def segments(self):
        elements = [element for element in self.root.findall("./infrastructure/*")
                    if element.tag in {"road", "railway"}]
        by_id = {element.get("id"): element for element in elements + self.root.findall("./infrastructure/junction")
                 if element.get("id")}
        resolved: dict[int, tuple[float, float, float, float, float]] = {}
        active: set[int] = set()

        def geometry(element: ET.Element) -> tuple[float, float, float, float, float]:
            key = id(element)
            if key in resolved:
                return resolved[key]
            if key in active:
                raise ValueError(f"Circular segment connection at {element.get('id', '')}")
            active.add(key)
            try:
                length = float(element.get("length", 100))
                curve = float(element.get("curve", 0))
                if "radius" in element.attrib:
                    radius = float(element.get("radius"))
                    if not radius or not math.isfinite(radius):
                        raise ValueError
                    curve = math.degrees(length / radius)
                yaw_degrees = float(element.get("yaw", 0))
                x, z = float(element.get("x", 0)), float(element.get("z", 0))
                if (not all(math.isfinite(value) for value in (x, z, yaw_degrees, length, curve))
                        or not 1 <= length <= 1000 or abs(curve) > 180
                        or abs(x) > 2000 or abs(z) > 2000):
                    raise ValueError
                after = element.get("after")
                if after:
                    previous = by_id.get(after)
                    if previous is None:
                        raise ValueError(f"Segment {element.get('id', '')} refers to missing segment {after}")
                    if (previous.tag == "railway") != (element.tag == "railway"):
                        raise ValueError(f"Segment {element.get('id', '')} must follow the same segment kind")
                    px, pz, pyaw, plen, pcurve = geometry(previous)
                    ppoints = endpoints(px, pz, pyaw, plen, pcurve)
                    anchor_x, anchor_z = ppoints[1]
                    midpoint_yaw = math.radians(pyaw + pcurve * .5 + curve * .5)
                    curv = math.radians(curve) / length if curve else 0.0
                    half_station = -length / 2
                    if curve:
                        local_x = 2 * math.sin(half_station * curv / 2) ** 2 / curv
                        local_z = math.sin(half_station * curv) / curv
                    else:
                        local_x, local_z = 0.0, half_station
                    x = anchor_x - local_x * math.cos(midpoint_yaw) - local_z * math.sin(midpoint_yaw)
                    z = anchor_z + local_x * math.sin(midpoint_yaw) - local_z * math.cos(midpoint_yaw)
                    yaw_degrees = math.degrees(midpoint_yaw)
                result = (x, z, yaw_degrees, length, curve)
                resolved[key] = result
                return result
            except ValueError as error:
                if str(error).startswith("Segment ") or str(error).startswith("Circular "):
                    raise
                raise ValueError(f"Invalid geometry on segment {element.get('id', '')}") from error
            finally:
                active.discard(key)

        def endpoints(x: float, z: float, yaw_degrees: float, length: float,
                      curve: float) -> list[tuple[float, float]]:
            yaw = math.radians(yaw_degrees)
            result = []
            for station in (-length / 2, length / 2):
                if curve == 0:
                    local_x, local_z = 0.0, station
                else:
                    curvature = math.radians(curve) / length
                    angle = station * curvature
                    local_x = 2 * math.sin(angle / 2) ** 2 / curvature
                    local_z = math.sin(angle) / curvature
                result.append((x + local_x * math.cos(yaw) + local_z * math.sin(yaw),
                               z - local_x * math.sin(yaw) + local_z * math.cos(yaw)))
            return result

        for element in elements:
            x, z, yaw, length, curve = geometry(element)
            yield element, endpoints(x, z, yaw, length, curve)

    def trees(self):
        for element in self.root.findall("./vegetation/tree"):
            yield element, self._xml_number(element, "x", 0), self._xml_number(element, "z", 0)

    def _heightmap_target(self, xml_path: Path) -> Path:
        if self._managed_heightmap is not None and xml_path == self.path:
            return self._managed_heightmap
        base = xml_path.with_name(xml_path.stem + ".heightmap.png")
        candidate, suffix = base, 1
        while candidate.exists() or candidate in self._protected_images:
            candidate = base.with_name(f"{base.stem}-{suffix}{base.suffix}")
            suffix += 1
        return candidate

    def _write(self, root: ET.Element, heights: np.ndarray, minimum: float, maximum: float,
               xml_path: Path, managed: Path | None) -> Path:
        self._validate_height_range(minimum, maximum)
        if float(heights.min()) < minimum - 1e-4 or float(heights.max()) > maximum + 1e-4:
            raise ValueError("Height samples fall outside the declared terrain range")
        minimum = min(minimum, float(heights.min()))
        maximum = max(maximum, float(heights.max()))
        world = root.find("world")
        if world is None:
            raise ValueError("Scene XML must contain a <world> element")
        world.set("size", self._fmt(float(world.get("size", self.size))))
        target = managed if managed is not None and xml_path == self.path else self._heightmap_target(xml_path)
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.exists() and target != managed and target not in self._protected_images:
            raise ValueError(f"Refusing to overwrite an existing heightmap file: {target}")
        if target in self._protected_images and target != managed:
            raise ValueError(f"Refusing to overwrite an imported or source image: {target}")

        # Keep each definition beside its own models and materials. Never write
        # to a path taken from an imported scene (including ../ references).
        if self.path is not None and xml_path.parent != self.path.parent:
            for element in root.iter():
                for attribute in _RESOURCE_ATTRIBUTES:
                    value = element.get(attribute)
                    if not value or not _local_resource(value):
                        continue
                    source = (self.path.parent / Path(value)).resolve()
                    element.set(attribute, str(source))

        world.set("heightmap", os.path.relpath(target, xml_path.parent))
        world.set("minHeight", self._fmt(minimum))
        world.set("maxHeight", self._fmt(maximum))
        normalized = np.clip((heights.astype(np.float64) - minimum) * (65535.0 / (maximum - minimum)), 0, 65535)
        pixels = np.rint(normalized).astype(np.uint16)
        staging_root = Path(tempfile.mkdtemp(prefix=".scene-save-", dir=xml_path.parent))
        try:
            staged_png = staging_root / target.name
            Image.fromarray(pixels).save(staged_png, format="PNG")
            staged_xml = staging_root / xml_path.name
            ET.ElementTree(root).write(staged_xml, encoding="utf-8", xml_declaration=True)
            if staged_xml.stat().st_size > 1024 * 1024:
                raise ValueError("A scene XML file can be at most 1 MiB")
            backup = staging_root / "previous.png"
            if target.exists():
                shutil.copyfile(target, backup)
            os.replace(staged_png, target)
            try:
                os.replace(staged_xml, xml_path)
            except OSError:
                if backup.exists():
                    os.replace(backup, target)
                else:
                    target.unlink(missing_ok=True)
                raise
        finally:
            shutil.rmtree(staging_root, ignore_errors=True)
        return target

    def save(self, path: Path) -> None:
        target = Path(path).expanduser().resolve()
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.exists() and target != self.path:
            raise ValueError(f"Refusing to overwrite an unrelated scene file: {target}")
        root = copy.deepcopy(self.root)
        managed = self._managed_heightmap
        heightmap = self._write(root, self.heights, self.min_height, self.max_height, target, managed)
        self.root = root
        self.world = root.find("world")
        self.path = target
        self._managed_heightmap = heightmap
        self.min_height = min(self.min_height, float(self.heights.min()))
        self.max_height = max(self.max_height, float(self.heights.max()))
        self.dirty = False

    def export(self, path: Path) -> None:
        target = Path(path).expanduser().resolve()
        target.parent.mkdir(parents=True, exist_ok=True)
        if target.exists():
            raise ValueError(f"Refusing to overwrite an existing export file: {target}")
        root = copy.deepcopy(self.root)
        heightmap = self._write(root, self.heights, self.min_height, self.max_height, target, None)
        # Export is for disposable previews. Keep its temporary sibling image
        # with the XML but do not alter this document's path or dirty state.
        if not heightmap.exists():
            raise ValueError("Could not stage heightmap for scene export")
