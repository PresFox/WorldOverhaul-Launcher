"""Map geometry and drawing for road junctions in the Scene Editor."""

from __future__ import annotations

import math


ROAD_EDGE = "#c8c6ae"
ROAD_SURFACE = "#49565a"
MARKING = "#f5eac5"
SIGNAL_GREEN = "#217356"
SIGNAL_RED = "#aa403d"
BADGE = "#a87d45"
BADGE_OUTLINE = "#23383d"


def junction_arms(element):
    """Return main start/end and side endpoints in world metres."""
    kind = (element.get("type") or "").upper()
    if kind not in {"T", "X"}:
        raise ValueError("Junction type must be T or X")
    try:
        x = float(element.get("x", 0))
        z = float(element.get("z", 0))
        yaw = math.radians(float(element.get("yaw", 0)))
        length = float(element.get("length", 100))
    except (TypeError, ValueError) as error:
        raise ValueError("Junction position, yaw and length must be numbers") from error
    if not all(math.isfinite(value) for value in (x, z, yaw, length)) or length <= 0:
        raise ValueError("Junction position, yaw and length must be finite and length positive")

    half = length / 2
    main_x, main_z = math.sin(yaw), math.cos(yaw)
    side_x, side_z = -math.cos(yaw), math.sin(yaw)
    main_start = (x - half * main_x, z - half * main_z)
    main_end = (x + half * main_x, z + half * main_z)
    side_negative = (x + half * side_x, z + half * side_z)
    if kind == "T":
        return main_start, main_end, side_negative
    side_positive = (x - half * side_x, z - half * side_z)
    return main_start, main_end, side_negative, side_positive


def draw_junction(canvas, view, element, width):
    """Draw a labelled junction and return every created canvas item ID.

    ``width`` is the road's world-space width in metres.
    """
    width = float(width)
    if not math.isfinite(width) or width <= 0:
        raise ValueError("Junction road width must be a finite positive number")
    arms = junction_arms(element)
    kind = element.get("type", "T").upper()
    center = (float(element.get("x", 0)), float(element.get("z", 0)))
    main_start, main_end, side_negative = arms[:3]
    side_arms = [side_negative]
    if kind == "X":
        side_arms.append(arms[3])

    screen_center = view.screen(*center)
    scale = max(1e-6, view.scale)
    road_width = max(3.0, width * scale)
    badge_radius = max(8.0, min(15.0, 6.5 + road_width * .12))
    items = []

    def screen(point):
        return view.screen(*point)

    def line(points, stroke, color, *, dash=None):
        coords = [coordinate for point in points for coordinate in screen(point)]
        items.append(canvas.create_line(*coords, width=stroke, fill=color,
                                        capstyle="butt", dash=dash))

    # Draw pavement first so junction markings and the centre badge stay crisp.
    for stroke, color in ((road_width + 2, ROAD_EDGE), (road_width, ROAD_SURFACE)):
        line((main_start, main_end), stroke, color)
        for endpoint in side_arms:
            line((center, endpoint), stroke, color)

    # Main and branch centre markings use different dash rhythms so the
    # junction's hierarchy remains visible at both overview and close zoom.
    for endpoint in (main_start, main_end):
        line((center, endpoint), max(1.0, min(2.0, scale)), MARKING, dash=(8, 6))
    for endpoint in side_arms:
        line((center, endpoint), max(1.0, min(2.0, scale)), MARKING, dash=(4, 4))

    lights = element.get("trafficLights", "false").casefold() == "true"
    green = (element.get("green") or "main").casefold()
    if lights:
        approaches = [(endpoint, green == "main") for endpoint in (main_start, main_end)]
        approaches.extend((endpoint, green == "side") for endpoint in side_arms)
        bar_width = max(2.0, min(4.0, road_width * .45))
        for endpoint, is_green in approaches:
            dx, dz = endpoint[0] - center[0], endpoint[1] - center[1]
            magnitude = math.hypot(dx, dz)
            direction = dx / magnitude, dz / magnitude
            normal = -direction[1], direction[0]
            stop_distance = min(max(width * 1.55, badge_radius / scale + 1.0), magnitude * .7)
            bar_center = (center[0] + direction[0] * stop_distance,
                          center[1] + direction[1] * stop_distance)
            half_road = width / 2
            bar_ends = ((bar_center[0] - normal[0] * half_road, bar_center[1] - normal[1] * half_road),
                        (bar_center[0] + normal[0] * half_road, bar_center[1] + normal[1] * half_road))
            line(bar_ends, bar_width, MARKING)

            signal_offset = half_road + max(1.0, 2.0 / scale)
            signal_center = (bar_center[0] + normal[0] * signal_offset,
                             bar_center[1] + normal[1] * signal_offset)
            u, v = screen(signal_center)
            radius = max(3.0, min(5.5, 3.5 * math.sqrt(scale)))
            color = SIGNAL_GREEN if is_green else SIGNAL_RED
            items.append(canvas.create_oval(u - radius, v - radius, u + radius, v + radius,
                                            fill=color, outline="white", width=1.2))

    # A two-part outlined badge sits above every arm and carries the clickable
    # T/X identity without obscuring more of the road than necessary.
    radius = badge_radius
    u, v = screen_center
    items.append(canvas.create_oval(u - radius - 2, v - radius - 2, u + radius + 2, v + radius + 2,
                                    fill="white", outline=BADGE_OUTLINE, width=1.5))
    items.append(canvas.create_oval(u - radius, v - radius, u + radius, v + radius,
                                    fill=BADGE, outline=BADGE_OUTLINE, width=1.2))
    items.append(canvas.create_text(u, v, text=kind, fill="white",
                                    font=("Segoe UI", max(8, min(11, round(radius * .95))), "bold")))
    return items
