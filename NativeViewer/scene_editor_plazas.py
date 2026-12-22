"""Installed Infrastructure surfaces and plaza shapes for the scene editor."""

from __future__ import annotations

from dataclasses import dataclass
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


@dataclass(frozen=True)
class PlazaSurface:
    id: int
    name: str
    preview: Path
    material: Path


def plaza_surfaces(game) -> list[PlazaSurface]:
    root = (Path(game) / "WorldOverhaul/vfx/infrastructure/content/surfaces").resolve()
    try:
        source = root / "surfaces.json"
        if source.stat().st_size > 16 * 1024 * 1024:
            return []
        data = json.loads(source.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError):
        return []
    if not isinstance(data, dict) or not isinstance(data.get("surfaces"), list):
        return []
    result = {}
    for row in data["surfaces"]:
        try:
            key = row["id"]
            if type(key) is not int or not 1 <= key <= 2147483647 or key in result:
                continue
            name = row.get("name") or row.get("internal_name")
            if not isinstance(name, str) or not name.strip():
                continue
            folder = (root / row["asset_directory"]).resolve()
            if not folder.is_relative_to(root):
                continue
            material = (folder / row["material"]).resolve()
            preview = (folder / (row.get("preview") or "preview.png")).resolve()
            if (material.is_relative_to(folder) and material.suffix.lower() == ".mtl"
                    and material.is_file() and preview.is_relative_to(folder)):
                result[key] = PlazaSurface(key, name.strip(), preview, material)
        except (OSError, KeyError, TypeError, ValueError):
            continue
    return list(result.values())


def validate_plazas(root, size, plazas):
    """Keep rectangles and strokes distinct. Only their centres need to be on the map."""
    if not plazas:
        return
    if len(plazas) > 4096:
        raise ValueError("A scene supports at most 4096 plazas.")
    used = {e.get("id") for e in root.iter() if e.tag not in ("plaza", "model") and e.get("id")}
    total = 0
    for plaza in plazas:
        key = plaza.get("id", "")
        if key in used or not re.fullmatch(r"[a-zA-Z0-9_.-]{1,48}", key):
            raise ValueError(f"Invalid or duplicate plaza ID {key}.")
        used.add(key)
        surface = plaza.get("surface", "")
        if not re.fullmatch("[0-9]+", surface) or not 1 <= int(surface) <= 2147483647:
            raise ValueError(f"Choose a surface for {key}.")
        if not .25 <= float(plaza.get("width", "0")) <= 1000:
            raise ValueError("Plaza width must be between 0.25 and 1000 metres.")
        if not .5 <= float(plaza.get("tileSize", "3.5")) <= 20:
            raise ValueError("Plaza tile size must be between 0.5 and 20 metres.")
        vertices = [p for p in plaza if p.tag is not ET.Comment]
        if vertices:
            if {"x", "z", "yaw", "length"} & plaza.attrib.keys():
                raise ValueError("Use either a plaza rectangle or a brush stroke.")
            if any(p.tag != "point" or not {"x", "z"} <= p.attrib.keys() for p in vertices):
                raise ValueError("Plaza strokes need points with X and Z coordinates.")
            total += len(vertices)
            if total > 32768:
                raise ValueError("A scene supports at most 32,768 plaza brush points.")
        else:
            if not .25 <= float(plaza.get("length", "0")) <= 1000:
                raise ValueError("Plaza length must be between 0.25 and 1000 metres.")
            if not -360 <= float(plaza.get("yaw", 0)) <= 360:
                raise ValueError("Plaza rotation must be between −360 and 360 degrees.")
            vertices = [plaza]
        if any(not abs(float(p.get(axis, 0))) <= size / 2 for p in vertices for axis in ("x", "z")):
            raise ValueError(f"Plaza {key} needs a centre or brush points inside the map.")
