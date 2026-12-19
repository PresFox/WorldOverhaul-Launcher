"""Discover train scripts and drawable cargo for the NativeViewer scene editor."""

from __future__ import annotations

from collections import Counter
from dataclasses import dataclass, replace
from pathlib import Path
import re


@dataclass(frozen=True)
class TrainScript:
    path: str
    label: str
    wagon: bool
    slots: bool
    allowed: tuple[str, ...]


_SCRIPT_LIMIT = 512 * 1024
_RAIL_TYPES = {"VEHICLETYPE_RAIL_LOCOMOTIVE", "VEHICLETYPE_RAIL_VAGON"}
_SLOTS = {"$RESOURCE_VISUALIZATION", "$RESOURCE_VISUALIZATION_JOINT",
          "$RESOURCE_VISUALIZATION_BONE"}
_OPERAND = re.compile(r'^"([^"]+)"|^([^"\s]+)')


def inspect_script(game: Path, path: str) -> TrainScript | None:
    """Read a stock or browsed train script, keeping external files absolute in XML."""
    game = Path(game).absolute()
    file = game / path
    try:
        with file.open("rb") as stream:
            data = stream.read(_SCRIPT_LIMIT + 1)
    except (OSError, ValueError):
        return None
    if len(data) > _SCRIPT_LIMIT or b"\0" in data:
        return None

    kind = name = ""
    slots = False
    allowed = []
    for line in data.decode("utf-8-sig", errors="replace").splitlines():
        parts = line.split(None, 1)
        if not parts:
            continue
        token = parts[0].upper()
        if token in {"END", "$END"}:
            break
        if token in _SLOTS:
            slots = True
        if len(parts) < 2 or token not in {"$TYPE", "$NAME_STR", "$RESOURCE_ALLOW_ONLY"}:
            continue
        value = parts[1].strip()
        if token == "$NAME_STR":
            value = value.removeprefix("=").lstrip()
            if not value.startswith('"'):
                name = re.split(r"(?:^|\s)//", value, maxsplit=1)[0].strip()
                continue
        match = _OPERAND.match(value)
        if not match or value.startswith(("//", "#", ";")):
            continue
        operand = match[1] or match[2]
        if token == "$NAME_STR":
            name = operand
        elif token == "$TYPE":
            kind = operand.upper()
        elif len(allowed) < 256:
            allowed.append(operand)
    if kind not in _RAIL_TYPES:
        return None
    if not name or "\ufffd" in name:
        name = re.sub(r"[_\s-]+", " ", file.parent.name).strip().title()
    if file.is_relative_to(game / "media_soviet") or file.is_relative_to(game / "WorldOverhaul"):
        file = file.relative_to(game)
    return TrainScript(file.as_posix(), name, kind == "VEHICLETYPE_RAIL_VAGON",
                       slots, tuple(dict.fromkeys(allowed)))


def train_scripts(game: Path) -> list[TrainScript]:
    """Search only vehicle package directories, without traversing unrelated media."""
    game = Path(game).absolute()
    media = game / "media_soviet"
    packs = [media, media / "cwc", *media.glob("dlc[0-9]"), *media.glob("elc[0-9]")]
    roots = [pack / family for pack in packs for family in ("trains", "vehicles")]
    roots.extend((media / "workshop_wip").glob("*"))
    found = {}
    for root in roots:
        for file in root.glob("*/script.ini"):
            train = inspect_script(game, str(file))
            if train and (file.parent / "main.nmf").is_file() and (file.parent / "material.mtl").is_file():
                found[train.path.casefold()] = train
    # Stock variants and modded trainsets sometimes share an authored display name.
    counts = Counter(train.label.casefold() for train in found.values())
    trains = []
    for train in found.values():
        if counts[train.label.casefold()] > 1:
            package = Path(train.path).parent.relative_to("media_soviet").as_posix()
            train = replace(train, label=f"{train.label} [{package}]")
        trains.append(train)
    return sorted(trains, key=lambda train: train.label.casefold())


def resources(game: Path) -> list[str]:
    """Mirror VehicleMotion::add_cargo, including the dedicated waste model."""
    root = Path(game) / "media_soviet" / "resources"
    try:
        files = {path.name for path in root.iterdir() if path.is_file()}
    except OSError:
        return []
    ids = set()
    for filename in files:
        if not filename.endswith(".nmf"):
            continue
        resource = filename[:-4].removesuffix("_vehicle")
        if filename == "waste_container.nmf":
            resource = "waste"
        if not re.fullmatch(r"[a-zA-Z0-9_-]{1,80}", resource):
            continue
        if resource == "waste":
            if "waste_container.nmf" in files and "waste.mtl" in files:
                ids.add(resource)
        elif (f"{resource}.mtl" in files or
              (f"{resource}_vehicle.nmf" in files and f"{resource}_vehicle.mtl" in files)):
            ids.add(resource)
    return sorted(ids)
