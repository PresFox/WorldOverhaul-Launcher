"""Read installed building render configurations for the scene editor."""

from __future__ import annotations

from pathlib import Path
import re

from scene_editor_assets import Asset


_DIRECTIVE = re.compile(r'^\s*(MODEL|MATERIAL)\s+(.+)$', re.IGNORECASE)
_SOURCES = (
    ("Stock · CWC", "cwc/buildings"),
    ("Stock · DLC 1", "dlc1/buildings"),
    ("Stock · DLC 2", "dlc2/buildings"),
    ("Stock · DLC 3", "dlc3/buildings"),
    ("Stock · DLC 4", "dlc4/buildings"),
    ("Stock · DLC 5", "dlc5/buildings"),
    ("Workshop subscribed", "workshop_subscribed"),
    ("Workshop WIP", "workshop_wip"),
)


def _values(config: Path) -> tuple[list[str], list[str]]:
    models: list[str] = []
    materials: list[str] = []
    try:
        lines = config.read_text(encoding="utf-8-sig", errors="replace").splitlines()
    except OSError:
        return models, materials
    for line in lines:
        match = _DIRECTIVE.match(line)
        if not match:
            continue
        key, value = match.group(1).upper(), match.group(2).strip()
        value = value.split("//", 1)[0].split(" ;", 1)[0].split(" #", 1)[0].strip()
        if value[:1] == '"' and value.endswith('"'):
            value = value[1:-1]
        elif value[:1] == "'" and value.endswith("'"):
            value = value[1:-1]
        if not value:
            continue
        if key == "MODEL":
            models.append(value)
        elif key == "MATERIAL":
            materials.append(value)
    return models, materials


def _asset_exists(value: str, game: Path, config_dir: Path) -> bool:
    candidate = Path(value)
    if candidate.is_absolute():
        return candidate.is_file()
    media_root = game / "media_soviet"
    return any(path.is_file() for path in (config_dir / candidate, media_root / candidate, game / candidate))


def _human_name(value: str) -> str:
    value = value.replace("_", " ").replace("-", " ").strip()
    return re.sub(r"\s+", " ", value).title() or "Unnamed building"


def building_asset(game: Path, config: Path, source="Local") -> Asset:
    models, materials = _values(config)
    if not models or not materials:
        raise ValueError("Choose a renderconfig.ini with MODEL and MATERIAL entries.")
    for name in [*models, materials[0]]:
        if not _asset_exists(name, game, config.parent):
            raise ValueError(f"Building asset missing: {name}")
    path = config
    for directory in ("media_soviet", "WorldOverhaul"):
        if config.is_relative_to(game / directory):
            path = config.relative_to(game)
            break
    name = _human_name(config.parent.name)
    return Asset(f"{name} [{source}]", path.as_posix())


def installed_buildings(game: Path) -> list[Asset]:
    """List usable installed building renderconfigs without modifying the installation.

    Only the known stock, subscribed Workshop, and Workshop WIP building roots
    are inspected. Saves, caches, screenshots, and unrelated media are skipped.
    Values are paths relative to the selected game root for scene XML.
    """
    game = Path(game)
    media = game / "media_soviet"
    if not media.is_dir():
        return []

    found = []
    for source_label, source_path in _SOURCES:
        source_root = media / Path(source_path)
        if not source_root.is_dir():
            continue
        for config in source_root.rglob("renderconfig.ini"):
            package = config.parent.relative_to(source_root).as_posix()
            try:
                found.append(building_asset(game, config, f"{source_label} · {package}"))
            except (OSError, ValueError):
                continue
    return sorted(found, key=lambda a: (a.label.casefold(), a.value.casefold()))
