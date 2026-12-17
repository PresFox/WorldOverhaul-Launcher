"""Read installed assets available to the NativeViewer scene editor."""

from __future__ import annotations

from dataclasses import dataclass
import json
import math
from pathlib import Path
import re


@dataclass(frozen=True)
class Asset:
    label: str
    value: str
    height: float = 0.0
    width: float = 0.0
    min_radius: float = 0.0
    parallel_spacing: float = 0.0
    min_height: float = 0.0
    max_height: float = 35.0
    connections: tuple[str, ...] = ("RAIL",)
    max_grade: float = 0.0


_TOKEN = re.compile(r'^\s*\$([A-Z0-9_]+)(?:\s+(.*?))?\s*(?:#.*)?$', re.IGNORECASE)
_QUOTED = re.compile(r'^"(.*)"\s*$')


def _definition(path: Path, *, standalone_lanes=False) -> dict[str, list[str]]:
    """Read the launcher's line-oriented infrastructure authoring tokens."""
    tokens: dict[str, list[str]] = {}
    try:
        text = path.read_text(encoding="utf-8-sig", errors="replace")
    except OSError:
        return tokens
    in_layout = standalone_lanes
    in_lane = False
    lane_widths: list[str] = []
    for line in text.splitlines():
        match = _TOKEN.match(line)
        if not match:
            continue
        key, value = match.group(1).upper(), (match.group(2) or "").strip()
        quoted = _QUOTED.match(value)
        if quoted:
            value = quoted.group(1)
        tokens.setdefault(key, []).append(value)
        if key == "ROAD_LAYOUT_START":
            in_layout = True
        elif key == "ROAD_LAYOUT_END":
            in_layout = standalone_lanes
            in_lane = False
        elif in_layout and key.startswith("LANE") and key != "LANE_ADD":
            in_lane = True
        elif in_layout and key == "LANE_ADD":
            in_lane = False
        elif in_layout and in_lane and key == "WIDTH":
            lane_widths.append(value)
    if lane_widths:
        tokens["__LANE_WIDTHS__"] = lane_widths
    return tokens


def _one(tokens: dict[str, list[str]], key: str, default: str = "") -> str:
    values = tokens.get(key, ())
    return values[-1] if values else default


def _enabled(tokens: dict[str, list[str]]) -> bool:
    # A commented-out token is not matched by _definition. Active $DISABLED is
    # a presence token and may not have a value.
    return not any(key in tokens for key in ("DISABLED", "BUILDER_ONLY", "IS_BUILDER_ONLY"))


def _number(value: str) -> float | None:
    try:
        result = float(value)
    except (TypeError, ValueError):
        return None
    return result if math.isfinite(result) and result > 0 else None


def _lane_width(tokens: dict[str, list[str]]) -> float:
    """Sum the widths of lanes, ignoring unrelated width tokens."""
    widths = tokens.get("__LANE_WIDTHS__", ())
    return sum(value for item in widths if (value := _number(item)) is not None)


def _nonnegative_number(value: str) -> float | None:
    try:
        result = float(value)
    except (TypeError, ValueError):
        return None
    return result if math.isfinite(result) and result >= 0 else None


def _parallel_spacing(width: float, tokens: dict[str, list[str]]) -> float:
    clearance = _nonnegative_number(_one(tokens, "PLACEMENT_CLEARANCE")) or 0.0
    return round(width + max(0.5, clearance), 2)


def _label(name: str, width: float | None = None) -> str:
    name = name.strip() or "Unnamed"
    return f"{name} ({width:g} m)" if width is not None else name


def _game_relative(path: Path, game: Path) -> str | None:
    try:
        return path.resolve().relative_to(game.resolve()).as_posix()
    except (OSError, ValueError):
        return None


def _rail_class_profiles(game: Path) -> dict[str, dict[str, object]]:
    result: dict[str, dict[str, object]] = {}
    current: str | None = None
    try:
        text = (game / "WorldOverhaul" / "config" / "infrastructure" / "rails" / "profiles" / "rail_classes.ini").read_text(
            encoding="utf-8-sig", errors="replace"
        )
    except OSError:
        return result
    for line in text.splitlines():
        match = _TOKEN.match(line)
        if not match:
            continue
        key, value = match.group(1).upper(), (match.group(2) or "").strip()
        if key == "RAIL_CLASS_PROFILE":
            current = value.upper()
            result[current] = {"forms": set(), "connections": []}
        elif key == "RAIL_CLASS_PROFILE_ADD":
            current = None
        elif current:
            if key == "FORM_SUPPORT":
                result[current]["forms"].update(value.upper().split())
            elif key == "COMPATIBLE_CONNECTION":
                result[current]["connections"].extend(value.upper().split())
            elif key in {"MINIMUM_RADIUS", "BRIDGE_MINIMUM_RADIUS", "MIN_BRIDGE_HEIGHT", "TRACK_WIDTH",
                         "MAXIMUM_GRADE", "BRIDGE_MAXIMUM_GRADE"}:
                result[current][key] = value
    return result


def _ini_assets(game: Path, directory: str, kind: str) -> list[Asset]:
    base = game / "WorldOverhaul" / "config" / "infrastructure" / directory
    if not base.is_dir():
        return []
    rail_profiles = _rail_class_profiles(game) if kind == "railway" else {}
    found: list[tuple[str, Asset]] = []
    for path in base.rglob("*.ini"):
        # rails/profiles/rail_classes.ini defines profiles, not selectable track.
        if kind == "railway" and "profiles" in path.relative_to(base).parts:
            continue
        tokens = _definition(path, standalone_lanes=kind == "footpath")
        if not tokens or not _enabled(tokens):
            continue
        form = _one(tokens, "FORM").upper()
        internal = _one(tokens, "INTERNAL_NAME")
        display = _one(tokens, "NAME_STR")
        relative = _game_relative(path, game)
        if not relative or not internal or not display:
            continue
        normalized_path = path.relative_to(base).as_posix().casefold()
        if "tunnel" in normalized_path or "tunnel" in form:
            continue
        if kind in {"road", "footpath"}:
            if kind == "road" and not {"ROAD_LAYOUT_START", "ROAD_LAYOUT_END"} <= tokens.keys():
                continue
            if not tokens.get("__LANE_WIDTHS__"):
                continue
            width = _lane_width(tokens)
            if kind == "footpath" and not width:
                continue
            width = round(width, 2) if width else 8.0
            found.append((relative.casefold(), Asset(_label(display, width), relative, 0.0, width,
                0.0, _parallel_spacing(width, tokens))))
        else:
            rail_class = _one(tokens, "RAIL_CLASS").upper()
            profile = rail_profiles.get(rail_class, {})
            supported_forms = profile.get("forms", set())
            if not rail_class:
                continue
            if form == "SURFACE" and "SURFACE" in supported_forms:
                width = _number(profile.get("TRACK_WIDTH")) or 0.0
                minimum_radius = _number(profile.get("MINIMUM_RADIUS")) or 0.0
                found.append((relative.casefold(), Asset(display, relative, 0.0, width,
                    minimum_radius, _parallel_spacing(width, tokens) if width else 0.0,
                    connections=tuple(profile["connections"]) or ("RAIL",))))

    # The two elevated guideways are bridge definitions stored separately from
    # surface rail. Match their rail classes explicitly so unsupported bridges
    # and tunnels cannot leak into this picker.
    if kind == "railway":
        bridge_root = game / "WorldOverhaul" / "config" / "infrastructure" / "rail_bridges"
        for path in bridge_root.rglob("*.ini") if bridge_root.is_dir() else ():
            tokens = _definition(path)
            if not tokens or not _enabled(tokens):
                continue
            rail_class = _one(tokens, "RAIL_CLASS").upper()
            profile = rail_profiles.get(rail_class, {})
            supported_forms = profile.get("forms", set())
            if _one(tokens, "FORM").upper() != "BRIDGE" or "BRIDGE" not in supported_forms or rail_class not in {"MONORAIL", "MAGLEV"}:
                continue
            if not all(_one(tokens, key) for key in ("PRIMARY_MODEL", "PILLAR_MODEL", "NAME_STR")):
                continue
            relative = _game_relative(path, game)
            if not relative:
                continue
            height = 10.0 if rail_class == "MONORAIL" else 15.0
            width = 4.0 if rail_class == "MONORAIL" else 6.0
            minimum_radius = _number(profile.get("BRIDGE_MINIMUM_RADIUS")) or _number(profile.get("MINIMUM_RADIUS")) or 0.0
            maximum_grade = _nonnegative_number(profile.get("BRIDGE_MAXIMUM_GRADE"))
            if maximum_grade is None:
                maximum_grade = _nonnegative_number(profile.get("MAXIMUM_GRADE")) or 0.0
            minimum_height = _nonnegative_number(_one(tokens, "MIN_HEIGHT", profile.get("MIN_BRIDGE_HEIGHT", "0")))
            maximum_height = _nonnegative_number(_one(tokens, "MAX_END_HEIGHT", "35"))
            if minimum_height is None or maximum_height is None or minimum_height > maximum_height:
                continue
            found.append((relative.casefold(), Asset(_label(_one(tokens, "NAME_STR"), width), relative,
                height, width, minimum_radius, _parallel_spacing(width, tokens), minimum_height, maximum_height,
                tuple(profile["connections"]) or (rail_class,), maximum_grade)))

    found.sort(key=lambda pair: (pair[1].label.casefold(), pair[0]))
    return [asset for _, asset in found]


def _trees(game: Path) -> list[Asset]:
    source = game / "WorldOverhaul" / "vfx" / "core" / "trees" / "trees.json"
    try:
        document = json.loads(source.read_text(encoding="utf-8-sig"))
    except (OSError, UnicodeError, json.JSONDecodeError):
        return []
    items = document.get("trees", []) if isinstance(document, dict) else []
    result: list[Asset] = []
    seen: set[str] = set()
    for item in items if isinstance(items, list) else ():
        if not isinstance(item, dict) or str(item.get("type", "")).casefold() != "tree":
            continue
        identifier = item.get("id")
        name = item.get("name") or item.get("internal_name")
        model, material = item.get("model"), item.get("material")
        if not isinstance(identifier, (int, str)) or not isinstance(name, str) or not name.strip():
            continue
        if not isinstance(model, str) or not isinstance(material, str):
            continue
        # XML tree types use catalogue names. Numeric IDs belong to the live JSON API.
        key = item.get("internal_name")
        if not isinstance(key, str) or not key or key in seen:
            continue
        location = str(item.get("location", "native")).casefold()
        owner = game / "media_soviet" if location == "native" else source.parent / f"{item.get('internal_name', '')}_{identifier}"
        if not (owner / model).is_file() or not (owner / material).is_file():
            continue
        seen.add(key)
        result.append(Asset(name.strip(), key, 0.0, 0.0))
    result.sort(key=lambda asset: (asset.label.casefold(), asset.value))
    return result


def catalogue(game: Path) -> dict[str, list[Asset]]:
    """Return installed scene-editor assets from a selected game installation."""
    game = Path(game)
    roads = _ini_assets(game, "roads", "road")
    rails = _ini_assets(game, "rails", "railway")
    footpaths = _ini_assets(game, "footpaths", "footpath")
    trees = _trees(game)

    def select(items: list[Asset], default: str) -> list[Asset]:
        return sorted(items, key=lambda asset: (asset.value.casefold() != default.casefold(), asset.label.casefold(), asset.value.casefold()))

    return {
        "road": select(roads, "WorldOverhaul/config/infrastructure/roads/native/road_asphalt/road_asphalt.ini"),
        "railway": select(rails, "WorldOverhaul/config/infrastructure/rails/native/rail_concrete/rail_concrete.ini"),
        "footpath": select(footpaths, "WorldOverhaul/config/infrastructure/footpaths/native/pedestrianway_asplhalt/pedestrianway_asplhalt.ini"),
        "tree": select(trees, "pine2"),
    }
