"""WorldLight catalogue, XML links and placement in the scene editor's X/Z map."""

from __future__ import annotations

from dataclasses import dataclass
import json
import math
import re
import xml.etree.ElementTree as ET

from scene_editor_junction_map import junction_arms
from scene_editor_map import Track


ERAS = ("default", "old", "mid", "late")
SHAPES = {"point": "Point light", "spot": "Spotlight", "rect": "Floodlight"}
_SEGMENT = {"road", "railway", "footpath", "junction"}
_LINKS = {"hostId", "hostStation", "parentFixture", "parentPart"}


def _catalogue(mod):
    root = (mod / "vfx/worldlight/content/lightfixtures").resolve()
    fixtures = {"NONE": {"name": "Bare bulb", "type": "point", "sizeCategory": "bulb",
                         "mountType": "fixed", "era": {"default": {}}}}
    try:
        file = root / "lightfixtures.json"
        if file.stat().st_size > 16 * 1024 * 1024:
            return fixtures
        data = json.loads(file.read_text(encoding="utf-8-sig"))
        if not isinstance(data, dict) or data.get("schemaVersion") != 2 or not isinstance(data.get("fixtures"), list):
            return fixtures
    except (OSError, ValueError):
        return fixtures
    for entry in data["fixtures"]:
        try:
            key = entry["id"]
            if (not re.fullmatch("[a-z0-9_]{1,63}", key) or key == "none" or key in fixtures
                    or entry["type"] not in SHAPES or entry["sizeCategory"] not in ("tiny", "small", "medium", "large")
                    or entry["mountType"] not in ("fixed", "pan", "pan_rotate")):
                continue
            folder = (root / entry["asset_directory"]).resolve()
            if not folder.is_relative_to(root):
                continue
            variants = {}
            for era in ERAS:
                part = entry["era"].get(era)
                if not part or not part.get("emitters"):
                    continue
                paths = [(folder / part[name]).resolve() for name in ("model", "material")]
                if not all(path.is_relative_to(folder) and path.is_file() for path in paths):
                    continue
                preview = (folder / part.get("preview", "")).resolve()
                variants[era] = {**part, "picture": preview if preview.is_relative_to(folder) else None}
            if variants:
                fixtures[key] = {**entry, "name": str(entry.get("name") or key), "era": variants}
        except (OSError, TypeError, KeyError, ValueError, AttributeError):
            continue
    return fixtures


def validate_lights(root, game, size, lights):
    """Check all links before publishing a draft, including children of an edited fixture."""
    if not lights:
        return
    if len(lights) > 4096:
        raise ValueError("A scene supports at most 4096 lights.")
    hosts = {e.get("id"): e for e in root.findall("infrastructure/*") if e.tag in _SEGMENT}
    hosts.update((e.get("id"), e) for e in root.findall("buildings/building"))
    hosts.update((e.get("id"), e) for e in root.findall("vegetation/*") if e.tag in {"tree", "grove"})
    used = {e.get("id") for e in root.iter() if e.tag not in ("light", "model") and e.get("id")}
    fixtures = _catalogue(game / "WorldOverhaul") if any("parentPart" in e.attrib for e in lights) else {}
    previous = {}
    for lamp in lights:
        key = lamp.get("id", "")
        if key in previous or key in used or not re.fullmatch(r"[a-zA-Z0-9_.-]{1,48}", key):
            raise ValueError(f"Invalid or duplicate light ID {key}.")
        if not re.fullmatch(r"[A-Za-z0-9_]{1,63}", lamp.get("fixture", "")):
            raise ValueError(f"Choose a fixture or NONE for {key}.")
        if "group" in lamp.attrib and not re.fullmatch(r"[A-Za-z0-9_]{1,63}", lamp.get("group")):
            raise ValueError(f"Light {key} needs a group name of 1–63 letters, digits or underscores.")
        if lamp.get("era", "default") not in ERAS or lamp.get("mode", "night") not in ("night", "always", "off"):
            raise ValueError(f"Invalid lighting mode or era on {key}.")
        if any(lamp.get(flag, "false") not in ("true", "false") for flag in ("noShadows", "farLight")):
            raise ValueError(f"Use true or false for the shadow and far light flags on {key}.")
        bulb = lamp.get("fixture").upper() == "NONE"
        far = lamp.get("farLight") == "true"
        cap = 50 if bulb else 300000 if far else 12000
        if not 0 <= float(lamp.get("strength", 0)) <= cap:
            raise ValueError(f"Light {key} needs strength between 0 and {cap}.")
        if "glowRadius" in lamp.attrib and (not bulb or not 0 <= float(lamp.get("glowRadius")) <= .5):
            raise ValueError(f"Only bare bulbs accept a glow radius, from 0 to 0.5 m ({key}).")
        angles = {"coneAngle", "horizontalAngle", "verticalAngle"} & lamp.attrib.keys()
        if angles and (angles not in ({"coneAngle"}, {"horizontalAngle", "verticalAngle"})
                       or any(not 0 < float(lamp.get(a)) < 180 for a in angles)):
            raise ValueError(f"Use a cone or two beam angles between 0 and 180 degrees for {key}.")
        if bulb and (far or angles or any(float(lamp.get(k, 0)) for k in ("swivel", "tilt", "rotate"))):
            raise ValueError(f"Bare bulb {key} cannot aim, rotate or act as a far light.")
        for field in ("color", "wireColor"):
            if field in lamp.attrib:
                parts = lamp.get(field).split()
                if len(parts) != 3 or any(not re.fullmatch("[0-9]+", c) or int(c) > 255 for c in parts):
                    raise ValueError(f"Use three values from 0 to 255 for {field} on {key}.")
        wire = lamp.get("wire", "0")
        if not re.fullmatch("[0-9]+", wire) or int(wire) > 4294967295:
            raise ValueError(f"Use a wire number from 0 to 4294967295 for {key}.")
        thickness = float(lamp.get("wireThickness", 0))
        if thickness and not .002 <= thickness <= .1:
            raise ValueError(f"Use 0 or a wire thickness of 0.002 to 0.1 m for {key}.")
        if "blinkEvery" in lamp.attrib:
            period = float(lamp.get("blinkEvery"))
            if not .05 <= period <= 3600 or not 0 < float(lamp.get("blinkLitFor", period / 2)) <= period:
                raise ValueError(f"Light {key} needs a 0.05–3600 second blink cycle and a positive lit duration within it.")
            if "blinkPhase" in lamp.attrib and "blinkStart" in lamp.attrib:
                raise ValueError(f"Choose blinkStart in seconds or blinkPhase in cycles for {key}.")
            if not 0 <= float(lamp.get("blinkStart", 0)) < period or not 0 <= float(lamp.get("blinkPhase", 0)) < 1:
                raise ValueError(f"Light {key} needs a blink start or phase within one cycle.")
        elif {"blinkLitFor", "blinkStart", "blinkPhase"} & lamp.attrib.keys():
            raise ValueError(f"Light {key} needs blinkEvery before specifying blink timing.")
        if any(not lamp.get(field) for field in _LINKS & lamp.attrib.keys()):
            raise ValueError(f"Remove empty attachment fields from {key}.")
        parent, part = lamp.get("parentFixture"), lamp.get("parentPart")
        host_id, station = lamp.get("hostId"), lamp.get("hostStation")
        if parent:
            if host_id or parent not in previous:
                raise ValueError(f"Light {key} must have an earlier parent fixture and no separate host.")
            if part:
                source = previous[parent]
                model = source.get("fixture").lower()
                if model == "none" or len(part.encode()) > 63:
                    raise ValueError(f"Light {parent} cannot supply part {part} for {key}.")
                # Missing game assets need not prevent opening a scene to repair it.
                if model in fixtures:
                    eras = fixtures[model]["era"]
                    variant = eras.get(source.get("era", "default")) or eras.get("default", {})
                    if not any(node.get("node") == part for node in variant.get("parts", [])):
                        raise ValueError(f"Light {key} needs part {part} on {parent}.")
        elif part:
            raise ValueError(f"Choose a parent fixture before specifying a part on {key}.")
        if host_id:
            base, colon, index = host_id.partition(":")
            host = hosts.get(base)
            if (host is None or (host.tag == "grove") != bool(colon)
                    or (colon and (not re.fullmatch(r"[1-9][0-9]{0,4}", index)
                                   or int(index) > float(host.get("count", 1))))):
                raise ValueError(f"Light {key} needs an existing building, segment or tree named {host_id}.")
            if station and (host.tag not in _SEGMENT or not 0 <= float(station) <= float(host.get("length", 100))):
                raise ValueError(f"Light {key} needs a station between the start and end of {host_id}.")
        elif station:
            raise ValueError(f"Light {key} needs a segment for hostStation.")
        edge = 2000 if parent or host_id else size / 2
        for field, limit in (("x", edge), ("z", edge), ("y", 500), ("yaw", 360), ("pitch", 360), ("roll", 360),
                             ("tilt", 360), ("swivel", 360), ("rotate", 120)):
            if not abs(float(lamp.get(field, 0))) <= limit:
                raise ValueError(f"Light {key} needs {field} between {-limit:g} and {limit:g}.")
        previous[key] = lamp


@dataclass(frozen=True)
class _Anchor:
    x: float = 0.
    z: float = 0.
    yaw: float = 0.    # radians
    pitch: float = 0.
    roll: float = 0.

    def world(self, attrs):
        x, y, z = (float(attrs.get(k, 0)) for k in ("x", "y", "z"))
        right = x * math.cos(self.roll) - y * math.sin(self.roll)
        up = x * math.sin(self.roll) + y * math.cos(self.roll)
        forward = z * math.cos(self.pitch) + up * math.sin(self.pitch)
        c, s = math.cos(self.yaw), math.sin(self.yaw)
        return _Anchor(self.x + c * right + s * forward, self.z + c * forward - s * right,
                       self.yaw + math.radians(float(attrs.get("yaw", 0))),
                       self.pitch + math.radians(float(attrs.get("pitch", 0))),
                       self.roll + math.radians(float(attrs.get("roll", 0))))

    def local(self, point, height):
        """Invert the horizontal projection at fixed local Y, even on a grade."""
        dx, dz = point[0] - self.x, point[1] - self.z
        c, s = math.cos(self.yaw), math.sin(self.yaw)
        right, forward = dx * c - dz * s, dx * s + dz * c
        x = (right + height * math.sin(self.roll)) / math.cos(self.roll)
        up = x * math.sin(self.roll) + height * math.cos(self.roll)
        z = (forward - up * math.sin(self.pitch)) / math.cos(self.pitch)
        return x, z


def _tracks(doc):
    for element, ends in doc.segments():
        yield element, Track.from_path(element, ends)
    for junction in doc.root.findall("infrastructure/junction"):
        yield junction, Track.from_path(junction, junction_arms(junction)[:2])


def _segment_anchor(doc, element, track, station):
    # Match fixture_network.h. A hostStation starts at zero while Track uses the midpoint.
    x, z, yaw = track.at(station - track.length * .5)
    if element.tag == "railway" and ("height" in element.attrib or "after" in element.attrib):
        rails = {r.get("id"): r for r in doc.root.findall("infrastructure/railway")}
        start, end = doc._railway_heights(element, rails)
        if start:
            return _Anchor(x, z, yaw, -math.atan((end - start) / track.length))
    dx = doc.height_at(x + .5, z) - doc.height_at(x - .5, z)
    dz = doc.height_at(x, z + .5) - doc.height_at(x, z - .5)
    grade = dx * math.sin(yaw) + dz * math.cos(yaw)
    crossfall = dx * math.cos(yaw) - dz * math.sin(yaw)
    return _Anchor(x, z, yaw, -math.atan(grade), math.atan2(crossfall, math.hypot(1., grade)))


def _origin(element):
    return _Anchor(float(element.get("x", 0)), float(element.get("z", 0)),
                   math.radians(float(element.get("yaw", 0))))


def light_positions(doc) -> dict[ET.Element, tuple[float, float, float]]:
    """Plan positions (X, Z, yaw in degrees). Only the viewer has animated nodes and scattered grove poses."""
    lights = doc.lights()
    needed = {light.get("hostId").partition(":")[0] for light in lights if light.get("hostId")}
    origins = {}
    if needed:
        # A grove is one region on the map. Its individual trees depend on native mesh clearance.
        for path in ("buildings/building", "vegetation/*"):
            for e in doc.root.iterfind(path):
                if e.get("id") in needed:
                    origins[e.get("id")] = _origin(e)
    lines = {e.get("id"): (e, t) for e, t in _tracks(doc) if e.get("id") in needed} if needed - origins.keys() else {}
    placed = {}
    result = {}
    for light in lights:
        host = light.get("hostId", "").partition(":")[0]
        if host in lines:
            element, track = lines[host]
            anchor = _segment_anchor(doc, element, track, float(light.get("hostStation", track.length / 2)))
        elif host:
            anchor = origins[host]
        else:
            anchor = placed.get(light.get("parentFixture"), _Anchor())
        pose = placed[light.get("id")] = anchor.world(light)
        result[light] = pose.x, pose.z, math.degrees(pose.yaw)
    return result


def place_light(doc, values: dict[str, str], point: tuple[float, float],
                attach: bool, tolerance: float, *, tree_map=None) -> dict[str, str]:
    """Place at a world X/Z, preserving the chosen local mounting height and rotation."""
    attrs = {key: value for key, value in values.items() if key not in _LINKS}
    if not all(-doc.size / 2 <= v <= doc.size / 2 for v in point):
        raise ValueError("Place the light inside the scene.")
    x, z = point
    if attach:
        best = math.inf
        anchor = None
        # Use the map's packed X/Z array when placing rows through large forests.
        if tree_map is not None and tree_map.matches(doc):
            trees = ()
            if tree_map.elements:
                positions = tree_map.positions
                distances = (positions[:, 0] - x)**2 + (positions[:, 1] - z)**2
                trees = (tree_map.elements[distances.argmin()],)
        else:
            trees = doc.root.iterfind("vegetation/tree")
        for candidates in (trees, doc.root.iterfind("buildings/building")):
            for e in candidates:
                distance = math.hypot(float(e.get("x", 0)) - x, float(e.get("z", 0)) - z)
                if distance <= tolerance and distance < best:
                    best, anchor = distance, _origin(e)
                    attrs["hostId"] = e.get("id")
        for e, track in _tracks(doc):
            distance, station = track.project(point, margin=0)
            if e.tag == "junction":
                # A side arm is anchored at the middle of the junction's main axis.
                for end in junction_arms(e)[2:]:
                    cx, cz, _ = track.at(0)
                    dx, dz = end[0] - cx, end[1] - cz
                    t = min(1., max(0., ((x - cx) * dx + (z - cz) * dz) / (dx * dx + dz * dz)))
                    side = math.hypot(x - cx - t * dx, z - cz - t * dz)
                    if side < distance:
                        distance, station = side, 0.
            if distance <= tolerance and distance < best:
                best = distance
                attrs["hostId"] = e.get("id")
                attrs["hostStation"] = doc._fmt(station + track.length / 2)
                anchor = _segment_anchor(doc, e, track, float(attrs["hostStation"]))
        if anchor is None:
            raise ValueError("Click close to a tree, building origin, road, railway or footpath to attach the light.")
        x, z = anchor.local(point, float(attrs.get("y", 0)))
    attrs.update(x=doc._fmt(x), z=doc._fmt(z))
    return attrs


def protect_light_hosts(doc, draft):
    """A junction can shorten a road while reusing its ID, silently displacing its lights."""
    mounted = {e.get("hostId"): e.get("id") for e in doc.lights() if e.get("hostId")}
    if not mounted:
        return
    remaining = {e.get("id"): e for e in draft.root.findall("infrastructure/road")}
    for road in doc.root.findall("infrastructure/road"):
        key = road.get("id")
        if key in mounted and (key not in remaining or remaining[key].attrib != road.attrib):
            raise ValueError(f"Move or detach light {mounted[key]} before splitting road {key}.")
