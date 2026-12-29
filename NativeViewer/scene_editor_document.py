"""Small, UI-independent document model for the NativeViewer scene editor."""

from __future__ import annotations

import copy
import math
import os
from pathlib import Path, PureWindowsPath
import re
import shutil
import tempfile
import xml.etree.ElementTree as ET

import numpy as np
from PIL import Image

from scene_editor_assets import Asset
from scene_editor_lights import validate_lights, protect_light_hosts
from scene_editor_plazas import validate_plazas


_SAMPLES = 513
_RESOURCE_ATTRIBUTES = {"definition", "renderConfig", "script"}
_RESOURCES_BY_TAG = {
    "model": ("file", "skin", "walk", "idle"),
    "citizen": ("model", "skin", "walk", "idle", "animation"),
    "animation": ("file",),
    "flowingWater": ("initial",),
}
_HEIGHT_LIMIT = 500.0
_ITEM_LIMIT = 512
TREE_LIMIT = 50_000
SCENE_XML_LIMIT = 16 * 1024 * 1024
MIN_CAMERA_FOV = 1.89844  # 25x relative to the viewer's 45-degree lens
MAX_CAMERA_FOV = 120


def _validate_fov(fov: float) -> None:
    if not MIN_CAMERA_FOV <= fov <= MAX_CAMERA_FOV:
        raise ValueError(f"Field of view must be {MIN_CAMERA_FOV}–{MAX_CAMERA_FOV} degrees.")


def _number(value: float, label: str) -> float:
    result = float(value)
    if not math.isfinite(result):
        raise ValueError(f"{label} must be a finite number")
    return result


def stroke_mask(x, z, start, end, radius):
    """Include the full circle swept between mouse events, even during a fast drag."""
    dx, dz = end[0] - start[0], end[1] - start[1]
    x, z = x - start[0], z - start[1]
    length2 = dx*dx + dz*dz
    if length2:
        t = np.clip((x*dx + z*dz) / length2, 0, 1)
        x, z = x - dx*t, z - dz*t
    return x*x + z*z <= radius*radius


def _local_resource(value: str) -> bool:
    path = Path(value)
    if path.is_absolute():
        return False
    first = value.replace("\\", "/").split("/", 1)[0].casefold()
    return first not in {"worldoverhaul", "media_soviet"}


def _ranged_number(element: ET.Element, key: str, low: float, high: float, default=0) -> float:
    if key not in element.attrib:
        return default
    text = element.get(key)
    # Match the scene reader's from_chars grammar, including fractional and exponential values.
    if not re.fullmatch(r"-?(?:[0-9]+(?:\.[0-9]*)?|\.[0-9]+)(?:[eE][+-]?[0-9]+)?", text):
        raise ValueError(f"{element.tag} {key} must be a number.")
    value = float(text)
    if not low <= value <= high:
        raise ValueError(f"{element.tag} {key} must be between {low} and {high}.")
    return value


def _validate_flowing_water(section: ET.Element, size: float) -> None:
    if set(section.attrib) - {"speed", "warmup", "initial"}:
        raise ValueError("Only speed, warmup and initial are allowed on flowingWater.")
    initial = section.get("initial")
    if initial is not None:
        file = PureWindowsPath(initial)
        if not initial.strip() or file.name in {"", ".."} or (file.anchor and not file.is_absolute()):
            raise ValueError("Choose a valid initial water file.")
        if size != 2500:
            raise ValueError("Imported water needs a 2500 m world.")
    _ranged_number(section, "speed", .1, 60, 1)
    _ranged_number(section, "warmup", 0, 3600)
    count = len(section.findall("spring"))
    if count > 128 or (not count and initial is None):
        raise ValueError("Supply up to 128 springs, with at least one unless water is imported.")
    for source in section:
        if source.tag is ET.Comment:
            continue
        if (source.tag != "spring" or any(child.tag is not ET.Comment for child in source)
                or not {"x", "z", "flow"} <= set(source.attrib) <= {"x", "z", "flow", "radius"}):
            raise ValueError("Each spring needs x, z, flow and an optional radius.")
        if _ranged_number(source, "flow", 0, 100000) <= 0:
            raise ValueError("Spring flow must be greater than zero.")
        radius = _ranged_number(source, "radius", 0, size / 2)
        for axis in ("x", "z"):
            if abs(_ranged_number(source, axis, -size / 2, size / 2)) + radius > size / 2:
                raise ValueError("The entire spring must fit inside the map.")


def _validate_train_car(car: ET.Element, inherited_cargo: str | None = None) -> None:
    script = car.get("script", "")
    path = PureWindowsPath(script)
    if (not script.strip() or not path.name or path.name == ".." or "\0" in script
            or (path.anchor and not path.is_absolute())):
        raise ValueError(f"Choose a valid {car.tag} script file.")
    cargo = car.get("cargo")
    if cargo is not None and not re.fullmatch(r"[a-zA-Z0-9_-]{1,80}", cargo):
        raise ValueError(f"Invalid {car.tag} cargo resource name.")
    if _ranged_number(car, "fill", 0, 1) > 0 and not (cargo or inherited_cargo):
        raise ValueError(f"Choose cargo for a nonzero {car.tag} fill.")


def _validate_train(train: ET.Element, railways: set[str]) -> None:
    for key in ("from", "to"):
        if key == "to" and key not in train.attrib:
            continue
        rail, colon, lane = train.get(key, "").partition(":")
        if rail not in railways or (colon and lane not in {"rail_track_0", "rail_track_0_reverse"}):
            raise ValueError(f"Choose an existing railway route for {key}.")
    _validate_train_car(train)
    for key, low, high in (("speedKmh", 1, 600), ("offset", 0, 50000), ("gap", 0, 25),
                           ("acceleration", 0, 1000), ("braking", 0, 1000), ("volume", 0, 1)):
        _ranged_number(train, key, low, high)
    total = 0
    for wagon in train:
        if wagon.tag is ET.Comment:
            continue
        if wagon.tag != "wagon":
            raise ValueError("A train may only contain wagons.")
        _validate_train_car(wagon, train.get("cargo"))
        count = _ranged_number(wagon, "count", 1, 31, 1)
        if count != int(count):
            raise ValueError("Wagon count must be a whole number.")
        total += int(count)
        if total > 31:
            raise ValueError("A train supports at most 31 trailing wagons.")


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
        self.example_path: Path | None = None
        self.min_height = 0.0
        self.max_height = 100.0
        self.dirty = False
        self._undo: list[tuple[ET.Element, np.ndarray, float, float]] = []
        self._redo: list[tuple[ET.Element, np.ndarray, float, float]] = []
        self._protected_images: set[Path] = set()
        self._managed_heightmap: Path | None = None
        self._tree_id = 1
        self._segment_id = 1

    @property
    def source_path(self) -> Path | None:
        """Examples have a reload source even though Save must ask for a new file."""
        return self.path or self.example_path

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
        # Planting and erasing change the list, never the individual vegetation
        # records. Share those immutable leaves across the 48 undo snapshots.
        vegetation = self.root.find("vegetation")
        memo = {id(vegetation): copy.copy(vegetation)} if vegetation is not None else {}
        return copy.deepcopy(self.root, memo), self.heights.copy(), self.min_height, self.max_height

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
        if path.stat().st_size > SCENE_XML_LIMIT:
            raise ValueError("A scene XML file can be at most 16 MiB")
        try:
            parser = ET.XMLParser(target=ET.TreeBuilder(insert_comments=True))
            tree = ET.parse(path, parser=parser)
            root = tree.getroot()
        except (OSError, ET.ParseError) as error:
            raise ValueError(f"Cannot load scene file {path}: {error}") from error
        if root.tag != "scene":
            raise ValueError("Scene XML must have a <scene> root element")
        self._count_trees(root)
        world = root.find("world")
        if world is None:
            raise ValueError("Scene XML must contain a <world> element")
        try:
            size = float(world.get("size", "1000"))
            if not math.isfinite(size) or not 64 <= size <= 4000:
                raise ValueError
        except ValueError as error:
            raise ValueError("World size must be between 64 and 4000 metres") from error
        validate_lights(root, self.game, size, root.findall("lights/light"))
        validate_plazas(root, size, root.findall("plazas/plaza"))
        water = root.findall("flowingWater")
        if len(water) > 1:
            raise ValueError("Only one flowingWater section is allowed.")
        if water:
            _validate_flowing_water(water[0], size)
        if len(root.findall("citizens/citizen")) > 1024:
            raise ValueError("A scene supports up to 1,024 citizens.")
        minimum = self._xml_number(world, "minHeight", 0.0)
        maximum = self._xml_number(world, "maxHeight", 100.0)
        if abs(self._xml_number(world, "waterLevel", 0.0)) > _HEIGHT_LIMIT:
            raise ValueError("Water elevation must be within -500..500 metres")
        cameras = root.find("cameras")
        if cameras is not None and cameras.get("start"):
            shot = next((c for c in cameras.findall("camera") if c.get("id") == cameras.get("start")), None)
            if shot is None or shot.get("target") or len(shot.findall("key")) != 1:
                raise ValueError("The start camera needs one fixed key and no vehicle target.")
            key = shot.find("key")
            for name in ("x", "y", "z", "lookX", "lookY", "lookZ"):
                if name not in key.attrib or abs(self._xml_number(key, name, 0)) > 10000:
                    raise ValueError(f"Invalid start camera coordinate {name}.")
            _validate_fov(self._xml_number(key, "fov", 45))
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
        self.example_path = None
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
        used = self._identifiers()
        index = 1
        while f"{prefix}_{index}" in used:
            index += 1
        return index

    def _identifiers(self) -> set[str]:
        return {item.get("id") for item in self.root.iter() if item.tag != "model" and item.get("id")}

    def _identified_item_count(self) -> int:
        return sum(1 for item in self.root.iter()
                   if item.tag not in {"tree", "light", "plaza", "citizen", "model"} and item.get("id"))

    def _edited(self) -> None:
        self.dirty = True

    @property
    def shoreline_tolerance(self) -> float:
        # A flat shore can round just below the waterline in a 16-bit PNG.
        return (self.max_height - self.min_height) * .5 / 65535 + 1e-5

    def set_water_level(self, level: float | None, *, clear_shore=False) -> bool:
        """Enable or remove the water plane. Raising low land is opt-in and undoable."""
        current = self.world.get("waterLevel")
        low_land = None
        if level is None:
            if current is None:
                return False
        else:
            level = _number(level, "Water level")
            if abs(level) > _HEIGHT_LIMIT:
                raise ValueError("Water level must be between -500 and 500 metres.")
            if clear_shore:
                if level + .5 > _HEIGHT_LIMIT:
                    raise ValueError("Leave at least 0.5 m below the 500 m terrain limit.")
                low_land = ((self.heights >= level - self.shoreline_tolerance)
                            & (self.heights < level + .5))
            if current is not None and float(current) == level and (low_land is None or not low_land.any()):
                return False
        self.checkpoint()
        if level is None:
            del self.world.attrib["waterLevel"]
        else:
            self.world.set("waterLevel", self._fmt(level))
            if low_land is not None and low_land.any():
                self.heights[low_land] = level + .5
                self.max_height = max(self.max_height, level + .5)
        self._edited()
        return True

    def springs(self) -> list[ET.Element]:
        return self.root.findall("flowingWater/spring")

    def set_spring(self, point, flow, radius, speed, warmup, *, index=None) -> bool:
        """Add a spring or edit one in place, including the shared playback settings."""
        original = self.root.find("flowingWater")
        draft = copy.deepcopy(original) if original is not None else ET.Element("flowingWater")
        # An imported map can run on its own. Changing the clock must not add
        # an XML spring or change the sources embedded in the binary file.
        fields = [(draft, "speed", speed, 1), (draft, "warmup", warmup, 0)]
        if point is not None or index is not None:
            if index is None:
                spring = ET.SubElement(draft, "spring", x=self._fmt(point[0]), z=self._fmt(point[1]))
            else:
                spring = draft.findall("spring")[index]
            fields.extend(((spring, "flow", flow, None), (spring, "radius", radius, 0)))
        for item, name, value, default in fields:
            number = _number(value, name)
            current = item.get(name, default)
            if current is None or float(current) != number:
                item.set(name, self._fmt(number))
        _validate_flowing_water(draft, self.size)
        if original is not None and ET.tostring(draft) == ET.tostring(original):
            return False
        self.checkpoint()
        if original is None:
            self.root.append(draft)
        else:
            self.root[list(self.root).index(original)] = draft
        self._edited()
        return True

    def _railway_ids(self) -> set[str]:
        return {rail.get("id") for rail in self.root.findall("infrastructure/railway") if rail.get("id")}

    def trains(self) -> list[ET.Element]:
        """Return the editable vehicles in XML order. Copy before changing them."""
        rails = self._railway_ids()
        return [v for v in self.root.findall("vehicles/vehicle") if v.get("from", "").partition(":")[0] in rails]

    def apply_trains(self, trains: list[ET.Element]) -> bool:
        """Commit a complete train draft without disturbing other vehicles or their order."""
        previous = self.trains()
        count = len(trains) - len(previous)
        if len(self.root.findall("vehicles/vehicle")) + count > 24:
            raise ValueError("A scene supports at most 24 vehicles, including road traffic.")
        if self._identified_item_count() + count > _ITEM_LIMIT:
            raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items.")
        old = set(previous)
        used = {e.get("id") for e in self.root.iter() if e not in old and e.get("id")}
        rails = self._railway_ids()
        proposed = {}
        for train in trains:
            identifier = train.get("id", "")
            if train.tag != "vehicle" or not re.fullmatch(r"[a-zA-Z0-9_.-]{1,48}", identifier):
                raise ValueError("Give each train a valid vehicle ID of 1–48 letters, digits, dots, dashes or underscores.")
            if identifier in used or identifier in proposed:
                raise ValueError(f"Scene ID {identifier} is already in use.")
            _validate_train(train, rails)
            proposed[identifier] = train
        removed = {v.get("id") for v in previous} - proposed.keys()
        for camera in self.root.findall("cameras/camera"):
            if camera.get("target") in removed:
                raise ValueError(f"Camera {camera.get('id')} still targets train {camera.get('target')}.")

        # Match by ID so removing the first train does not shift another in front of a car or comment.
        section = self.root.find("vehicles")
        children = []
        changed = bool(removed)
        for item in section if section is not None else ():
            if item not in old:
                children.append(item)
            elif (replacement := proposed.pop(item.get("id"), None)) is not None:
                if ET.tostring(item) == ET.tostring(replacement):
                    children.append(item)
                else:
                    children.append(copy.deepcopy(replacement))
                    changed = True
        if not changed and not proposed:
            return False
        children.extend(copy.deepcopy(train) for train in proposed.values())
        self.checkpoint()
        if section is None:
            section = ET.SubElement(self.root, "vehicles")
        section[:] = children
        self._edited()
        return True

    def add_signal(self, railway: str, station: float, aspect: str = "red", reverse: bool = False,
                   *, checkpoint=False) -> ET.Element:
        if not isinstance(railway, str) or not railway.strip():
            raise ValueError("A railway segment is required for a signal")
        station = _number(station, "Signal station")
        if not -500 <= station <= 500:
            raise ValueError("Signal station must be within -500..500 metres")
        if aspect not in {"red", "green"}:
            raise ValueError("Signal aspect must be 'red' or 'green'")
        if not isinstance(reverse, bool):
            raise ValueError("Signal reverse must be true or false")
        infrastructure = self.root.find("infrastructure")
        rail = next((element for element in (infrastructure if infrastructure is not None else ())
                     if element.tag == "railway" and element.get("id") == railway), None)
        if rail is None:
            raise ValueError(f"Signal needs an existing railway named {railway}")
        try:
            length = float(rail.get("length", "100"))
        except ValueError as error:
            raise ValueError(f"Railway {railway} has an invalid length") from error
        if not math.isfinite(length) or not 1 <= length <= 1000 or abs(station) >= length / 2:
            raise ValueError(f"Signal station must lie inside railway {railway}")
        for existing in infrastructure.findall("signal"):
            existing_reverse = existing.get("reverse") in ("true", "1")
            if (existing.get("railway") == railway and existing_reverse == reverse
                    and abs(float(existing.get("station", 0)) - station) < .01):
                raise ValueError("A signal already exists in this direction at that station")
        if self._identified_item_count() >= _ITEM_LIMIT:
            raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items")
        if checkpoint:
            self.checkpoint()
        element = ET.SubElement(infrastructure, "signal", {
            "id": f"signal_{self._next_id('signal')}",
            "railway": railway,
            "station": self._fmt(station),
            "aspect": aspect,
            "reverse": "true" if reverse else "false",
        })
        self._edited()
        return element

    def add_building(self, render_config: str, x: float, z: float, yaw: float = 0, y: float = 0,
                     *, checkpoint=False) -> ET.Element:
        if not isinstance(render_config, str) or not render_config.strip():
            raise ValueError("A building render configuration is required")
        x, z = _number(x, "Building X coordinate"), _number(z, "Building Z coordinate")
        yaw, y = _number(yaw, "Building yaw"), _number(y, "Building height")
        if max(abs(x), abs(z)) > self.size / 2:
            raise ValueError("Building position must be inside the world")
        if not -360 <= yaw <= 360:
            raise ValueError("Building yaw must be within -360..360 degrees")
        if not -500 <= y <= 500:
            raise ValueError("Building height must be within -500..500 metres")
        if self._identified_item_count() >= _ITEM_LIMIT:
            raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items")
        if checkpoint:
            self.checkpoint()
        section = self.root.find("buildings")
        if section is None:
            section = ET.SubElement(self.root, "buildings")
        element = ET.SubElement(section, "building", {
            "id": f"building_{self._next_id('building')}",
            "renderConfig": render_config,
            "x": self._fmt(x),
            "z": self._fmt(z),
            "yaw": self._fmt(yaw),
            "y": self._fmt(y),
        })
        self._edited()
        return element

    def lights(self) -> list[ET.Element]:
        """XML order controls wire connections and parent fixture references."""
        return self.root.findall("lights/light")

    def add_lights(self, placements: list[dict[str, str]]) -> list[ET.Element]:
        """Insert a single fixture or a whole row as one undoable edit."""
        if not placements:
            return []
        used = self._identifiers()
        for attrs in placements:
            if identifier := attrs.get("id"):
                if identifier in used:
                    raise ValueError(f"Scene ID {identifier} is already in use.")
                used.add(identifier)
        planned = []
        index = 1
        for attrs in placements:
            identifier = attrs.get("id")
            if not identifier:
                while f"light_{index}" in used:
                    index += 1
                identifier = f"light_{index}"
                index += 1
            planned.append(ET.Element("light", {**attrs, "id": identifier}))
        validate_lights(self.root, self.game, self.size, self.lights() + planned)
        self.checkpoint()
        section = self.root.find("lights")
        if section is None:
            section = ET.SubElement(self.root, "lights")
        section.extend(planned)
        self._edited()
        return planned

    def update_light(self, element: ET.Element, values: dict[str, str]) -> bool:
        """Replace the selected light's attributes, retaining its ID and position in the wire."""
        proposed = self.lights()
        if element not in proposed:
            raise ValueError("Select a light in this scene.")
        attrs = {**values, "id": element.get("id")}
        if element.attrib == attrs:
            return False
        proposed[proposed.index(element)] = ET.Element("light", attrs)
        validate_lights(self.root, self.game, self.size, proposed)
        self.checkpoint()
        element.attrib = attrs
        self._edited()
        return True

    def plazas(self) -> list[ET.Element]:
        return self.root.findall("plazas/plaza")

    def add_plaza(self, values: dict[str, str], points=()) -> ET.Element:
        """Insert a rectangle or one brush stroke as a single undoable edit."""
        attrs = dict(values)
        attrs.setdefault("id", f"plaza_{self._next_id('plaza')}")
        shape = ET.Element("plaza", attrs)
        for x, z in points:
            ET.SubElement(shape, "point", {"x": self._fmt(x), "z": self._fmt(z)})
        validate_plazas(self.root, self.size, self.plazas() + [shape])
        self.checkpoint()
        section = self.root.find("plazas")
        if section is None:
            section = ET.SubElement(self.root, "plazas")
        section.append(shape)
        self._edited()
        return shape

    def update_plaza(self, element: ET.Element, values: dict[str, str]) -> bool:
        """Change surface or dimensions without replacing the stroke's points."""
        proposed = self.plazas()
        if element not in proposed:
            raise ValueError("Select a plaza in this scene.")
        attrs = {**element.attrib, **values, "id": element.get("id")}
        if attrs == element.attrib:
            return False
        replacement = copy.copy(element)
        replacement.attrib = attrs
        proposed[proposed.index(element)] = replacement
        validate_plazas(self.root, self.size, proposed)
        self.checkpoint()
        element.attrib = attrs
        self._edited()
        return True

    def start_camera(self):
        cameras = self.root.find("cameras")
        if cameras is not None and cameras.get("start"):
            return next((camera for camera in cameras.findall("camera")
                         if camera.get("id") == cameras.get("start")), None)

    def set_camera_start(self, eye, aim, height, look_height, fov):
        """Store a one-shot view, leaving the active scripted shot intact."""
        x, z, u, v = (_number(n, "Camera coordinate") for n in (*eye, *aim))
        height = _number(height, "Camera height")
        look_height = _number(look_height, "Target height")
        fov = _number(fov, "Field of view")
        if not .1 <= height <= 1000 or not 0 <= look_height <= 1000:
            raise ValueError("Camera height must be 0.1–1000 m and target height 0–1000 m.")
        _validate_fov(fov)
        if math.hypot(u-x, v-z) < .01:
            raise ValueError("Click a different point to aim the camera.")
        values = {"time": "0", "x": self._fmt(x), "y": self._fmt(10 + self.height_at(x, z) + height),
                  "z": self._fmt(z), "lookX": self._fmt(u), "lookZ": self._fmt(v),
                  "lookY": self._fmt(10 + self.height_at(u, v) + look_height), "fov": self._fmt(fov)}
        cameras = self.root.find("cameras")
        current = self.start_camera()
        if current is None or not current.get("id").startswith("map_start_") or cameras.get("active") == current.get("id"):
            if self._identified_item_count() >= _ITEM_LIMIT:
                raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items.")
            current = None
        self.checkpoint()
        if cameras is None:
            cameras = ET.SubElement(self.root, "cameras")
        if current is None:
            name = f"map_start_{self._next_id('map_start')}"
            current = ET.SubElement(cameras, "camera", id=name)
            cameras.set("start", name)
        else:
            current.remove(current.find("key"))
        ET.SubElement(current, "key", values)
        self._edited()

    def remove_camera_start(self):
        camera = self.start_camera()
        if camera is None:
            return
        self.checkpoint()
        cameras = self.root.find("cameras")
        cameras.attrib.pop("start")
        if camera.get("id").startswith("map_start_") and cameras.get("active") != camera.get("id"):
            cameras.remove(camera)
        if not len(cameras) and not cameras.attrib:
            self.root.remove(cameras)
        self._edited()

    def building_config(self, element: ET.Element) -> str:
        """Resolve local render configs beside the XML, as NativeViewer does."""
        value = element.get("renderConfig", "")
        if value and self.path and _local_resource(value):
            return str(self.path.parent / value)
        return value

    def height_at(self, x: float, z: float) -> float:
        """Interpolate the four terrain samples under a world point, including map edges."""
        last = _SAMPLES - 1
        u = min(last, max(0., (.5 + x/self.size) * last))
        v = min(last, max(0., (.5 - z/self.size) * last))
        i, j = min(int(u), last - 1), min(int(v), last - 1)
        fx, fz = u - i, v - j
        h = self.heights
        return ((1-fz) * ((1-fx)*float(h[j, i]) + fx*float(h[j, i+1])) +
                fz * ((1-fx)*float(h[j+1, i]) + fx*float(h[j+1, i+1])))

    def level(self, start, end, radius: float, height: float, *, checkpoint=True) -> bool:
        """Flatten a swept circle to the height sampled at the beginning of the stroke."""
        radius, height = _number(radius, "Brush radius"), _number(height, "Level height")
        if not 0 < radius <= self.size or abs(height) > _HEIGHT_LIMIT:
            raise ValueError("Invalid brush radius or terrain height")
        if any(not math.isfinite(c) or abs(c) > self.size/2 + 1e-6 for p in (start, end) for c in p):
            raise ValueError("Brush centre must be inside the world")
        spacing = self.size / (_SAMPLES - 1)
        half = self.size / 2
        def bounds(a, b):
            lo = max(0, math.floor((half + min(a, b) - radius) / spacing))
            hi = min(_SAMPLES, math.ceil((half + max(a, b) + radius) / spacing) + 1)
            return slice(lo, hi)
        rows, cols = bounds(-start[1], -end[1]), bounds(start[0], end[0])
        rr, cc = np.ogrid[rows, cols]
        mask = stroke_mask(cc*spacing - half, half - rr*spacing, start, end, radius)
        patch = self.heights[rows, cols]
        height = np.float32(height)
        if not np.any(mask & (patch != height)):
            return False
        if checkpoint:
            self.checkpoint()
        patch[mask] = height
        self.min_height = min(self.min_height, float(height))
        self.max_height = max(self.max_height, float(height))
        self._edited()
        return True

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
        return self.add_trees(((x, z, tree_type),), checkpoint=False)[0]

    def add_trees(self, placements, *, checkpoint=True) -> list[ET.Element]:
        """Insert an iterable of (x, z, tree type) placements as one edit."""
        remaining = TREE_LIMIT - self.tree_count()
        identifiers = self._identifiers()
        next_tree_id = self._tree_id
        planned = []
        for x, z, tree_type in placements:
            x, z = _number(x, "Tree X coordinate"), _number(z, "Tree Z coordinate")
            if not isinstance(tree_type, str) or not tree_type.strip():
                raise ValueError("Tree type is required")
            if len(tree_type) > 63:
                raise ValueError("Tree type cannot exceed 63 characters")
            if max(abs(x), abs(z)) > self.size / 2:
                raise ValueError("Tree position must be inside the world")
            if len(planned) >= remaining:
                raise ValueError(f"Vegetation is limited to {TREE_LIMIT} trees")
            while f"tree_{next_tree_id}" in identifiers:
                next_tree_id += 1
            planned.append(ET.Element("tree", {
                "id": f"tree_{next_tree_id}", "type": tree_type, "x": self._fmt(x), "z": self._fmt(z),
            }))
            next_tree_id += 1

        if not planned:
            return planned
        if checkpoint:
            self.checkpoint()
        vegetation = self.root.find("vegetation")
        if vegetation is None:
            vegetation = ET.SubElement(self.root, "vegetation")
        vegetation.extend(planned)
        self._tree_id = next_tree_id
        self._edited()
        return planned

    def tree_count(self) -> int:
        return self._count_trees(self.root)

    @staticmethod
    def _count_trees(root) -> int:
        vegetation = root.find("vegetation")
        if vegetation is None:
            return 0
        total = len(vegetation.findall("tree"))
        for grove in vegetation.findall("grove"):
            count = SceneDocument._xml_number(grove, "count", 1.0)
            if not 1 <= count <= TREE_LIMIT or not count.is_integer():
                raise ValueError(f"Grove count must be an integer from 1 to {TREE_LIMIT}")
            total += int(count)
        if total > TREE_LIMIT:
            raise ValueError(f"Vegetation is limited to {TREE_LIMIT} trees")
        return total

    def add_segment(self, kind: str, definition: str, x1: float, z1: float, x2: float, z2: float,
                    curve: float = 0, height: float = 0, *, end_height: float | None = None) -> ET.Element:
        return self.add_run(kind, definition, [((x1, z1), (x2, z2))], curve, height,
                            checkpoint=False, end_height=end_height)[0]

    def add_run(self, kind, definition, segments, curve, height, *, checkpoint=True, widths=None,
                end_height=None, heights=None):
        """Add segments with endpoint heights measured above their respective arc midpoints.

        A sequence of (start, end) height pairs overrides the common heights.
        """
        if kind == "road" and widths is not None and (self.root.find("infrastructure/road") is not None
                                                     or self.root.find("infrastructure/junction") is not None):
            from scene_editor_junctions import find_joins, fit_join
            draft = self._road_draft()
            added = draft._add_lines(kind, definition, segments, curve, height, checkpoint=False,
                                     widths=widths, end_height=end_height, heights=heights)
            changed = {element.get("id") for element in added}
            joins = []
            # Re-evaluate the remaining stroke after each split. The next
            # junction may be on either of the two new approach pieces.
            while True:
                plans = find_joins(draft, widths, changed)
                plan = next(plans, None)
                if plan is None:
                    break
                joins.append(fit_join(draft, widths, plan, changed, plans))
            self._accept_roads(draft, checkpoint)
            return [e for e in self.root.findall("infrastructure/road") if e.get("id") in changed] + joins
        return self._add_lines(kind, definition, segments, curve, height, checkpoint=checkpoint,
                               widths=widths, end_height=end_height, heights=heights)

    def _road_draft(self):
        # Terrain is unchanged. Stage the XML separately so a rejected
        # junction also rolls back the new line, crossings and road IDs.
        draft = copy.copy(self)
        draft.root = copy.deepcopy(self.root)
        draft.world = draft.root.find("world")
        return draft

    def _accept_roads(self, draft, checkpoint):
        protect_light_hosts(self, draft)
        if checkpoint:
            self.checkpoint()
        self.root, self.world = draft.root, draft.world
        self._segment_id = draft._segment_id
        self._edited()

    def make_junction(self, point, widths, enabled=True, green="main"):
        """Convert an existing map contact only when the user chooses its marker."""
        from scene_editor_junctions import find_joins, fit_join
        draft = self._road_draft()
        plans = list(find_joins(draft, widths))
        plan = next((p for p in plans if math.dist(p.centre, point) < .1), None)
        if plan is None:
            raise ValueError("These roads no longer meet here.")
        element = fit_join(draft, widths, plan, set(), plans)
        draft.set_junction_lights(element, enabled, green, checkpoint=False)
        self._accept_roads(draft, True)
        return element

    def set_junction_lights(self, element, enabled, green, *, checkpoint=True):
        if element not in self.root.findall("infrastructure/junction"):
            raise ValueError("Select a junction in this scene.")
        if green not in ("main", "side", "none"):
            raise ValueError("Choose main road green, side road green or all red.")
        equal_phase = element.get("green", "main") == green if enabled else "green" not in element.attrib
        if (element.get("trafficLights") == "true") == enabled and equal_phase:
            return
        if checkpoint:
            self.checkpoint()
        element.set("trafficLights", "true" if enabled else "false")
        if enabled:
            element.set("green", green)
        else:
            element.attrib.pop("green", None)
        self._edited()

    def upgrade(self, element: ET.Element, kind: str, asset: Asset, widths: dict[str, float]) -> bool:
        """Change one infrastructure definition, retaining its placement and references."""
        from scene_editor_map import sweep

        tags = {"road": ("road", "junction"), "railway": ("railway",), "footpath": ("footpath",)}.get(kind, ())
        infrastructure = self.root.find("infrastructure")
        if infrastructure is None or element not in infrastructure or element.tag not in tags:
            raise ValueError("Select a road, junction, railway or footpath matching the upgrade type.")
        if not asset.value.strip():
            raise ValueError("A game-relative segment definition is required.")
        previous = element.get("definition", "")
        if PureWindowsPath(previous) == PureWindowsPath(asset.value):
            return False

        length = None
        if kind == "railway":
            rails = {rail.get("id"): rail for rail in infrastructure.findall("railway") if rail.get("id")}
            height, end_height = self._railway_heights(element, rails)
            if (height > 0) != (asset.height > 0):
                form = "raised guideway" if height else "surface railway"
                raise ValueError(f"Choose a {form} type for this element.")
            if height:
                if any(not asset.min_height <= h <= asset.max_height for h in (height, end_height)):
                    raise ValueError(f"This guideway requires a height of {asset.min_height:g}–{asset.max_height:g} m at both ends.")
                length = _number(element.get("length", "100"), "Segment length")
                if not 1 <= length <= 1000:
                    raise ValueError("Segment length must be between 1 and 1000 metres")
                # The XML coordinates and lengths are rounded for the viewer.
                if abs(end_height - height) > length * asset.max_grade / 100 + 1e-4:
                    raise ValueError(f"This guideway requires a grade of at most {asset.max_grade:g}%.")
        elif asset.height:
            raise ValueError(f"Choose a {kind} type for this element.")

        minimum = max(asset.min_radius, asset.width / 2)
        turn = _number(sweep(element), "Curve")
        if turn:
            if length is None:
                length = _number(element.get("length", "100"), "Segment length")
            if length / abs(math.radians(turn)) + .001 < minimum:
                raise ValueError(f"This type needs a curve radius of at least {minimum:g} m.")
        if kind in {"road", "railway"}:
            self._check_upgrade_crossings(element, kind, asset, widths, infrastructure)
        self.checkpoint()
        element.set("definition", asset.value)
        self._edited()
        return True

    @staticmethod
    def _railway_heights(element: ET.Element, rails: dict[str, ET.Element]) -> tuple[float, float]:
        # A chain shares the terrain datum at the first piece's midpoint.
        # An omitted start inherits the preceding end, and an omitted end stays level.
        chain = []
        visited = set()
        while element not in visited:
            visited.add(element)
            chain.append(element)
            after = element.get("after")
            if not after:
                break
            if after not in rails:
                raise ValueError(f"Cannot find the preceding railway {after}.")
            element = rails[after]
        else:
            raise ValueError("Circular railway connection.")

        end_height = 0.0
        for element in reversed(chain):
            height = end_height
            if "height" in element.attrib:
                height = _number(element.get("height"), "Railway height")
                if not 1 <= height <= 100:
                    raise ValueError("Raised railway height must be between 1 and 100 m.")
                if element.get("after") and np.float32(height) != np.float32(end_height):
                    raise ValueError("A chained railway must start at the preceding railway's end height.")
            end_height = height
            if "endHeight" in element.attrib:
                end_height = _number(element.get("endHeight"), "Railway end height")
                if not height or not 1 <= end_height <= 100:
                    raise ValueError("End height requires a raised railway and must be between 1 and 100 m.")
        return height, end_height

    def _check_upgrade_crossings(self, element, kind, asset, widths, infrastructure):
        from scene_editor_map import Track, crossing_point

        if element.tag == "junction" or not element.get("id"):
            return
        crossings = [crossing for crossing in infrastructure.findall("crossing")
                     if crossing.get(kind) == element.get("id")]
        if not crossings:
            return
        by_definition = {PureWindowsPath(definition): width for definition, width in widths.items()}

        def width(definition, tag):
            return by_definition.get(PureWindowsPath(definition or "")) or (3.0 if tag == "railway" else 9.2)

        old_width = width(element.get("definition"), kind)
        new_width = asset.width or width(asset.value, kind)
        if old_width == new_width:
            return
        lines = {item.get("id"): (item, Track.from_path(item, ends))
                 for item, ends in self.segments() if item.get("id")}
        for crossing in crossings:
            road = lines.get(crossing.get("road"))
            rail = lines.get(crossing.get("railway"))
            if road is None or road[0].tag != "road" or rail is None or rail[0].tag != "railway":
                raise ValueError(f"Crossing {crossing.get('id', '')} needs an existing road and railway.")
            road_width = new_width if kind == "road" else width(road[0].get("definition"), "road")
            rail_width = new_width if kind == "railway" else width(rail[0].get("definition"), "railway")
            if crossing_point(road[1], rail[1], road_width, rail_width) is None:
                raise ValueError(f"Crossing {crossing.get('id', '')} needs more clearance for {asset.label}.")

    def _add_lines(self, kind, definition, segments, curve, height, *, checkpoint, widths,
                   end_height=None, heights=None):
        segments = tuple(segments)
        if not segments:
            raise ValueError("A run needs at least one segment")
        if heights is None:
            heights = ((height, end_height),) * len(segments)
        else:
            heights = tuple(heights)
            if len(heights) != len(segments):
                raise ValueError("Provide one pair of endpoint heights for each segment")
        rows = []
        for (start, end), pair in zip(segments, heights):
            try:
                start_height, finish_height = pair
            except (TypeError, ValueError) as error:
                raise ValueError("Each segment needs a start height and an end height") from error
            rows.append(self._segment_attributes(kind, definition, *start, *end, curve,
                                                 start_height, end_height=finish_height))
        identified = self._identifiers()
        next_segment_id = self._segment_id
        planned = []
        for attributes in rows:
            while f"{kind}_{next_segment_id}" in identified:
                next_segment_id += 1
            identifier = f"{kind}_{next_segment_id}"
            identified.add(identifier)
            planned.append(ET.Element(kind, {"id": identifier, **attributes}))
            next_segment_id += 1

        new_crossings = []
        surface = [(element, ends) for element, ends in zip(planned, segments)
                   if "height" not in element.attrib]
        if kind in {"road", "railway"} and widths is not None and surface:
            # Test surface segments against existing opposite-kind lines before the checkpoint.
            from scene_editor_map import Track, crossing_point
            existing = {element.get("id"): (element, ends) for element, ends in self.segments()
                        if element.get("id")}
            rails = {identifier: element for identifier, (element, _) in existing.items()
                     if element.tag == "railway"}

            def line(element, ends):
                width = widths.get(element.get("definition")) or (3 if element.tag == "railway" else 9.2)
                return Track.from_path(element, ends), width

            opposing_kind = "railway" if kind == "road" else "road"
            for other, ends in existing.values():
                if other.tag != opposing_kind:
                    continue
                if other.tag == "railway" and self._railway_heights(other, rails)[0]:
                    continue
                old_line = line(other, ends)
                for element, new_ends in surface:
                    new_line = line(element, new_ends)
                    road, rail = (new_line, old_line) if kind == "road" else (old_line, new_line)
                    if crossing_point(road[0], rail[0], road[1], rail[1]) is not None:
                        ids = element.get("id"), other.get("id")
                        new_crossings.append(ids if kind == "road" else ids[::-1])

        if self._identified_item_count() + len(planned) + len(new_crossings) > _ITEM_LIMIT:
            raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items, including crossings")
        if checkpoint:
            self.checkpoint()
        infrastructure = self.root.find("infrastructure")
        if infrastructure is None:
            infrastructure = ET.SubElement(self.root, "infrastructure")
        infrastructure.extend(planned)
        next_crossing_id = 1
        for road_id, rail_id in new_crossings:
            while f"crossing_{next_crossing_id}" in identified:
                next_crossing_id += 1
            identifier = f"crossing_{next_crossing_id}"
            identified.add(identifier)
            ET.SubElement(infrastructure, "crossing", {
                "id": identifier, "road": road_id, "railway": rail_id,
            })
            next_crossing_id += 1
        self._segment_id = next_segment_id
        self._edited()
        return planned

    def _segment_attributes(self, kind, definition, x1, z1, x2, z2, curve, height, *, end_height=None):
        if kind not in {"road", "railway", "footpath"}:
            raise ValueError("Segment kind must be 'road', 'railway' or 'footpath'")
        if not definition or not definition.strip():
            raise ValueError("A game-relative segment definition is required")
        x1, z1, x2, z2 = (_number(v, "Endpoint coordinate") for v in (x1, z1, x2, z2))
        curve, height = _number(curve, "Curve"), _number(height, "Height")
        if height < 0 or height > 100 or (kind != "railway" and height != 0):
            raise ValueError("Only railway segments may have a positive raised height")
        if kind == "railway" and height not in (0,) and height < 1:
            raise ValueError("Raised railway height must be at least one metre")
        if end_height is not None:
            end_height = _number(end_height, "End height")
            if end_height != height and (not height or not 1 <= end_height <= 100):
                raise ValueError("End height requires a raised railway and must be between 1 and 100 m.")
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
        attributes = {
            "definition": definition,
            "x": self._fmt(mx), "z": self._fmt(mz), "yaw": self._fmt(yaw),
            "length": self._fmt(length),
        }
        if curve:
            attributes["curve"] = self._fmt(curve)
        if kind == "railway" and height:
            attributes["height"] = self._fmt(height)
            if end_height is not None and self._fmt(end_height) != attributes["height"]:
                attributes["endHeight"] = self._fmt(end_height)
        return attributes

    def remove(self, element: ET.Element, *, checkpoint=False) -> None:
        self.remove_many((element,), checkpoint=checkpoint)

    def remove_many(self, elements, *, checkpoint=False) -> None:
        """Validate all links before removing a marker and its underlying XML records."""
        targets = set(elements)
        if self.root in targets or self.world in targets:
            raise ValueError("The scene root and world settings cannot be removed")
        parents = {child: parent for parent in self.root.iter() for child in parent if child in targets}
        if not targets or len(parents) != len(targets):
            raise ValueError("Element is not part of this scene")
        ids = {e.get("id") for target in targets for e in target.iter() if e.get("id")}
        for other in self.root.iter():
            if other in targets or other.get("id") in ids:
                continue
            for key in ("after", "road", "railway", "from", "to", "target", "route", "hostId", "parentFixture"):
                target_id = other.get(key, "").split(":", 1)[0]
                if target_id in ids:
                    raise ValueError(f"Cannot remove {target_id} while {other.tag} {other.get('id', '')} refers to it")
        if checkpoint:
            self.checkpoint()
        # A broad brush can erase thousands of siblings in one stroke.
        for parent in set(parents.values()):
            parent[:] = [child for child in parent if child not in targets]
            if parent.tag == "flowingWater" and not parent.get("initial") and parent.find("spring") is None:
                self.root.remove(parent)
        self._edited()

    def segments(self):
        elements = [element for element in self.root.findall("./infrastructure/*")
                    if element.tag in {"road", "railway", "footpath"}]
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
                    previous_kind = "road" if previous.tag == "junction" else previous.tag
                    if previous_kind != element.tag:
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
        source_folder = self.source_path.parent if self.source_path else None
        if source_folder is not None and xml_path.parent != source_folder:
            for element in root.iter():
                for attribute in _RESOURCES_BY_TAG.get(element.tag, _RESOURCE_ATTRIBUTES):
                    value = element.get(attribute)
                    if not value or not _local_resource(value):
                        continue
                    # Preserve catalogue IDs, named lists and the two built-in clip names.
                    if attribute == "model" and not value.lower().endswith(".nmf"):
                        continue
                    if (attribute == "animation" or element.tag == "animation") and value in ("idle", "walk"):
                        continue
                    source = (source_folder / Path(value)).resolve()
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
            if staged_xml.stat().st_size > SCENE_XML_LIMIT:
                raise ValueError("A scene XML file can be at most 16 MiB")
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
        # Save As can rebase the read-only water reference. An undo must
        # still find the same file from the document's new directory.
        water = root.find("flowingWater")
        if water is not None and water.get("initial"):
            for snapshot, *_ in self._undo + self._redo:
                previous = snapshot.find("flowingWater")
                if previous is not None and previous.get("initial"):
                    previous.set("initial", water.get("initial"))
        self.root = root
        self.world = root.find("world")
        self.path = target
        self.example_path = None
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
