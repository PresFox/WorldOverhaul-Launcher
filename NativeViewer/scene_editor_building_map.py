"""Building and platform markings on the scene editor's top-down map."""
from __future__ import annotations

import math
from pathlib import Path


def dimensions(model):
    if model is None:
        return "Model dimensions unavailable"
    return f"{model.width:.1f} × {model.depth:.1f} m   ·   {model.height:.1f} m high"


def draw_footprint(canvas, view, model, config, x, z, yaw, preview, *, compact=False):
    """Project the actual hull around the authored origin, including asymmetric models."""
    border = "#ffe18b" if preview else "#f7f1fd"
    roof = "#70557f"
    font = "Segoe UI"
    u, v = view.screen(x, z)
    if not model or len(model.footprint) < 3:
        # Keep a broken asset selectable without inventing dimensions.
        return [canvas.create_oval(u-8, v-8, u+8, v+8, fill=roof, outline=border),
                canvas.create_text(u, v, text="?", fill=border, font=(font, 9, "bold"))]
    angle = math.radians(yaw)
    c, s = math.cos(angle), math.sin(angle)
    points = [view.screen(x + dx*c + dz*s, z + dz*c - dx*s) for dx, dz in model.footprint]
    items = [canvas.create_polygon(points, fill=roof, outline=border, width=2 if preview else 1,
                                   stipple="gray75" if preview else "")]
    # Use the projected area's centroid. A station's origin can be on a
    # platform edge, including outside of its model.
    area = cx = cy = 0.
    for (a, b), (d, e) in zip(points, points[1:] + points[:1]):
        weight = a*e - b*d
        area += weight
        cx += weight * (a+d)
        cy += weight * (b+e)
    if abs(area) > 1e-8:
        u, v = cx/(3*area), cy/(3*area)
    pixels = view.scale * min(model.width, model.depth)
    if pixels >= 34:
        # A small orientation tick sits inside the front edge.
        front = max(dz for _, dz in model.footprint)
        edge = [dx for dx, dz in model.footprint if front - dz < .001]
        mid = (min(edge) + max(edge))/2
        a, b = view.screen(x + mid*c + front*s, z + front*c - mid*s)
        items.append(canvas.create_line(a-10*s, b+10*c, a, b, fill=border, width=2, arrow="last"))
    size = 10 if pixels >= 35 else 8
    height = f"{model.height:.1f}".removesuffix(".0") + " m"
    title = Path(config).parent.name.replace("_", " ")
    if not compact and pixels >= 62 and title and len(title)*7 < pixels:
        height = title + "\n" + height
    # Compact roofs still get a readable height, without enlarging the footprint.
    text = canvas.create_text(u, v, text=height, font=(font, size, "bold"), fill=border,
                              justify="center", tags="roof")
    left, top, right, bottom = canvas.bbox(text)
    badge = canvas.create_rectangle(left-3, top-1, right+3, bottom+1, fill="#493955",
                                    outline="", tags="roof")
    canvas.tag_lower(badge, text)
    items.append(badge)
    items.append(text)
    return items


def draw_socket(canvas, view, target, connected, active=False):
    """Draw the direction of travel and a clickable port or pair midpoint."""
    u, v = view.screen(*target.point)
    r = 6 if active else 4
    dx, dy = math.sin(target.heading), -math.cos(target.heading)
    color = "#ffe18b" if active else "#77eac3" if connected else "#fff6d8"
    tags = ("cursor",) if active else ("station",)
    if target.spacing:
        first, second = target.ports
        canvas.create_line(*view.screen(first.x, first.z), *view.screen(second.x, second.z),
                           width=3, fill="#19383d", tags=tags)
    for port in target.ports:
        a, b = view.screen(port.x, port.z)
        for width, fill in ((4, "#19383d"), (2, color)):
            canvas.create_line(a, b, a+12*dx, b+12*dy, width=width, fill=fill, tags=tags)
    canvas.create_oval(u-r, v-r, u+r, v+r, fill=color, outline="#19383d", width=2, tags=tags)
