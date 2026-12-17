"""Fit the viewer's centred T and X pieces into roads drawn on the map."""
from __future__ import annotations

from dataclasses import dataclass, replace
import math
import xml.etree.ElementTree as ET

from scene_editor_document import _ITEM_LIMIT
from scene_editor_junction_map import junction_arms
from scene_editor_map import Track, crossing_point, intersections


MIN_ARM = 20.0  # NativeViewer requires at least 40 m across a junction.
NORMAL_ARM = 27.0
JOIN_GAP = .15


def _dot(a, b):
    return a[0]*b[0] + a[1]*b[1]


def _direction(yaw):
    return math.sin(yaw), math.cos(yaw)


@dataclass(frozen=True)
class Road:
    element: ET.Element
    track: Track
    width: float

    @property
    def key(self):
        return self.element.get("id")


@dataclass(frozen=True)
class Leg:
    heading: float
    # Each step records the road, direction away from the centre, and the
    # cumulative distance from the centre to that piece's outside endpoint.
    steps: tuple

    @property
    def reach(self):
        return self.steps[-1][2]


@dataclass(frozen=True)
class Join:
    centre: tuple
    yaw: float
    main: Road
    legs: tuple
    half: float
    upgrade: ET.Element | None = None

    @property
    def kind(self):
        return "X" if len(self.legs) == 4 or self.upgrade is not None else "T"

    def preview(self):
        if self.upgrade is not None:
            return ET.Element("junction", {**self.upgrade.attrib, "type": "X"})
        return ET.Element("junction", {
            "type": self.kind, "definition": self.main.element.get("definition"),
            "x": f"{self.centre[0]:.9g}", "z": f"{self.centre[1]:.9g}",
            "yaw": f"{math.degrees(self.yaw):.9g}", "length": f"{2*max(self.half, MIN_ARM):.9g}",
            "trafficLights": "true", "green": "main",
        })


def _leg(roads, road, station, sign, edge):
    heading = road.track.at(station)[2] + (math.pi if sign < 0 else 0)
    reach = road.track.length/2 - sign*station
    steps = [(road, sign, reach)]
    # A user can draw an approach as several short strokes. Follow a
    # continuous run past its seams, but never consume a fork or a corner.
    while reach < NORMAL_ARM:
        x, z, end_yaw = road.track.at(sign*road.track.length/2)
        onward = []
        for other in roads:
            if any(other is step[0] for step in steps):
                continue
            for direction in (1, -1):
                a, b, yaw = other.track.at(-direction*other.track.length/2)
                if math.hypot(a-x, b-z) <= JOIN_GAP and sign*direction*math.cos(end_yaw-yaw) > .99:
                    onward.append((other, direction))
        if len(onward) != 1:
            break
        road, sign = onward[0]
        reach += road.track.length
        steps.append((road, sign, reach))
    return Leg(heading, tuple(steps)) if reach > edge else None


def _contacts(a, b):
    # A stroke ending at the visible edge of a road meets its centreline
    # just beyond the pointer. Permit that short extension on either road.
    for centre in intersections(a.track, b.track):
        da, sa = a.track.project(centre, margin=-(b.width/2+.5)*1.5)
        db, sb = b.track.project(centre, margin=-(a.width/2+.5)*1.5)
        if max(da, db) > .001:
            continue
        angle = a.track.at(sa)[2] - b.track.at(sb)[2]
        sine = abs(math.sin(angle))
        if sine < math.sin(math.pi/4) - 1e-6:
            continue
        edge_a, edge_b = (b.width/2+.5)/sine, (a.width/2+.5)/sine
        if abs(sa) <= a.track.length/2 + edge_a and abs(sb) <= b.track.length/2 + edge_b:
            yield centre, sa, sb, edge_a, edge_b


def _plan(roads, a, b, centre, sa, sb, edge_a, edge_b):
    def legs(road, station, edge):
        return [leg for sign in (-1, 1) if (leg := _leg(roads, road, station, sign, edge))]

    main, side = legs(a, sa, edge_a), legs(b, sb, edge_b)
    if len(main) < 2:
        main, side, a, sa = side, main, b, sb
    if len(main) != 2 or not side:
        return None  # Two ends form a corner.
    yaw = a.track.at(sa)[2]
    # The native T always branches towards local -X. Turn the whole
    # junction through 180 degrees if the stem comes from the right.
    if len(side) == 1 and math.sin(side[0].heading-yaw) > 0:
        yaw += math.pi
    all_legs = tuple(main + side)
    half = min(NORMAL_ARM, *(leg.reach for leg in all_legs))
    return Join(centre, math.remainder(yaw, 2*math.pi), a, all_legs, half)


def find_joins(doc, widths, changed=None):
    """Find contacts without editing the document, including old drawn layouts."""
    roads = [Road(e, Track.from_path(e, ends), widths.get(e.get("definition")) or 9.2)
             for e, ends in doc.segments() if e.tag == "road" and e.get("id")]
    existing = doc.root.findall("infrastructure/junction")
    seen = []
    for index, a in enumerate(roads):
        for b in roads[index+1:]:
            if changed is not None and a.key not in changed and b.key not in changed:
                continue
            for contact in _contacts(a, b):
                centre = contact[0]
                if any(math.dist(centre, p) < JOIN_GAP for p in seen):
                    continue
                plan = _plan(roads, a, b, *contact)
                if plan:
                    seen.append(centre)
                    yield plan
    # Drawing up to an existing T from its unused side completes an X.
    for junction in existing:
        if junction.get("type") != "T":
            continue
        centre = float(junction.get("x", 0)), float(junction.get("z", 0))
        yaw = math.radians(float(junction.get("yaw", 0)))
        half = float(junction.get("length", 100))/2
        for road in roads:
            if changed is not None and road.key not in changed:
                continue
            distance, station = road.track.project(centre, margin=0)
            if distance > (widths.get(junction.get("definition")) or 9.2)/2 + .5:
                continue
            sign = 1 if station < 0 else -1
            leg = _leg(roads, road, station, sign, 0)
            if leg and math.sin(leg.heading-yaw) > .95:
                yield Join(centre, yaw, road, (leg,), half, junction)
                break


def _remap_crossings(doc, widths, replaced, leftovers):
    # A railway crossing on the far half of a split road must follow the
    # surviving half, including its set, state and original crossing ID.
    crossings = [c for c in doc.root.findall("infrastructure/crossing") if c.get("road") in replaced]
    if not crossings:
        return
    lines = {e.get("id"): (Track.from_path(e, ends), widths.get(e.get("definition")))
             for e, ends in doc.segments()}
    for c in crossings:
        rail, rw = lines[c.get("railway")]
        candidates = []
        for key in leftovers.get(c.get("road"), ()):
            road, width = lines[key]
            if crossing_point(road, rail, width or 9.2, rw or 3) is not None:
                candidates.append(key)
        if len(candidates) != 1:
            raise ValueError("Leave more space between the junction and the railway crossing.")
        c.set("road", candidates[0])


def _reserve_arms(doc, plan, others):
    # Reserve room for the next intersection before trimming the shared
    # approach. Otherwise the first cut can swallow a second contact.
    half = plan.half
    for other in others:
        if other is not plan:
            reserve = other.half if other.upgrade is not None else MIN_ARM
            half = min(half, math.dist(plan.centre, other.centre) - reserve)
    for junction in doc.root.findall("infrastructure/junction"):
        if junction is not plan.upgrade:
            centre = float(junction.get("x", 0)), float(junction.get("z", 0))
            half = min(half, math.dist(plan.centre, centre) - float(junction.get("length", 100))/2)
    if half < MIN_ARM-.0001 or (plan.upgrade is not None and half < plan.half-.0001):
        raise ValueError("Junctions need more space. Leave at least 40 m between centres.")
    if plan.upgrade is not None:
        return plan
    # Roads in the XML must be at least one metre long. Pull the mouth
    # back slightly when it would leave a sliver just before a seam.
    for reach in sorted((step[2] for leg in plan.legs for step in leg.steps), reverse=True):
        if .001 <= reach - half < 1.001 and reach - 1.001 >= MIN_ARM:
            half = reach - 1.001
    return replace(plan, half=max(MIN_ARM, half))


def fit_join(doc, widths, plan, changed, others):
    """Trim the approaches on a staged copy. The caller owns undo and publication."""
    if plan.half < MIN_ARM-.0001 or any(leg.reach < plan.half-.0001 for leg in plan.legs):
        raise ValueError("A junction needs at least 20 m of road on each arm.")
    plan = _reserve_arms(doc, plan, others)
    net = doc.root.find("infrastructure")
    junction = plan.upgrade
    if junction is None:
        main = plan.main.element
        junction = plan.preview()
        junction.set("id", f"junction_{doc._next_id('junction')}")
        if main.get("era"):
            junction.set("era", main.get("era"))
        net.append(junction)
    else:
        junction.set("type", "X")
    arms = list(junction_arms(junction))
    if plan.upgrade is not None:
        arms = arms[-1:]
    removed, leftovers = {}, {}
    for leg in plan.legs:
        heading = _direction(leg.heading)
        mouth = max(arms, key=lambda p: _dot(heading, (p[0]-plan.centre[0], p[1]-plan.centre[1])))
        arms.remove(mouth)
        for road, sign, reach in leg.steps:
            removed[road.key] = road.element
            if reach >= plan.half-.0001:
                break
        remaining = reach - plan.half
        if remaining < .001:
            continue
        outer = road.track.at(sign*road.track.length/2)[:2]
        start, end = (mouth, outer) if sign > 0 else (outer, mouth)
        bend = math.degrees(road.track.turn)*remaining/road.track.length
        attrs = doc._segment_attributes("road", road.element.get("definition"), *start, *end, bend, 0)
        key = road.key if road.key not in leftovers else f"road_{doc._next_id('road')}"
        if road.element.get("era"):
            attrs["era"] = road.element.get("era")
        net.append(ET.Element("road", {"id": key, **attrs}))
        leftovers.setdefault(road.key, []).append(key)
        if road.key in changed:
            changed.add(key)

    for item in doc.root.iter():
        if item in removed.values():
            continue
        for attr in ("after", "from", "to", "route", "target"):
            if item.get(attr, "").split(":", 1)[0] in removed:
                raise ValueError("A route or chained segment uses this road. Move the junction clear of it.")
    for element in removed.values():
        net.remove(element)
    _remap_crossings(doc, widths, removed, leftovers)
    if doc._identified_item_count() > _ITEM_LIMIT:
        raise ValueError(f"Scene supports at most {_ITEM_LIMIT} identified items, including junctions.")
    return junction
