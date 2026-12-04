#!/usr/bin/env python3
"""Compare launcher-owned native readers with a frozen executable baseline.

All writes are beneath explicit, previously absent fixture/capture directories.
The game installation is read only. No game, viewer, shell, or build is launched.
"""
from __future__ import annotations

import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import itertools
import json
from pathlib import Path
import re
import shutil
import subprocess
import sys
import threading
import time
import uuid

FAMILIES = {
    "roads", "road_bridges", "rails", "rail_bridges", "footpaths", "electricity",
    "pipes", "heating", "fences", "foot_bridges", "road_tunnels",
    "factory_connections", "conveyors", "industrial_pipes", "cableways", "airports",
    "foot_tunnels",
}
ERAS = ("default", "old", "mid", "late")
DEFINITION = re.compile(r"(?mi)^\s*\$INTERNAL_NAME\s+\S+")
ASSET_TOKEN = re.compile(r'[^\s"<>|=,:;{}\[\]]+\.(?:dds|png|tga|bmp|jpg|nmf|mtl)', re.I)


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig", errors="replace")


def save(path: Path, value: object) -> None:
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def absent_directory(path: Path, forbidden: Path | None = None) -> Path:
    path = path.resolve()
    if path.exists():
        raise ValueError(f"Choose a new output directory; already exists: {path}")
    if forbidden and path.is_relative_to(forbidden.resolve()):
        raise ValueError(f"Output must be outside the installation: {path}")
    path.mkdir(parents=True)
    return path


def prepare(game: Path, destination: Path) -> None:
    game = game.resolve(strict=True)
    destination = absent_directory(destination, game)
    files: list[dict[str, str]] = []
    definitions: list[dict[str, str]] = []
    copied: set[Path] = set()

    def copy(source: Path, target: Path) -> None:
        if source in copied:
            return
        if source.is_symlink() or not source.resolve().is_relative_to(game):
            raise ValueError(f"Fixture input is not a normal installation file: {source}")
        before = digest(source)
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(source, target)
        if digest(source) != before or digest(target) != before:
            raise RuntimeError(f"Fixture input changed while copying: {source}")
        files.append({"source": str(source), "fixture": str(target.relative_to(destination)), "sha256": before})
        copied.add(source)

    infrastructure = game / "WorldOverhaul/config/infrastructure"
    for relative in ("WorldOverhaul/config/infrastructure", "WorldOverhaul/vfx/infrastructure"):
        for source in sorted((game / relative).rglob("*")):
            if not source.is_file():
                continue
            target = destination / source.relative_to(game)
            if source.suffix.lower() == ".ini" and source.is_relative_to(infrastructure):
                family = source.relative_to(infrastructure).parts[0]
                if family in FAMILIES and DEFINITION.search(read(source)):
                    # The editor validates .bak candidates; profile discovery must
                    # not accidentally load every other fixture definition.
                    target = target.with_name(target.name + ".candidate.bak")
                    definitions.append({"family": family, "file": str(target.relative_to(destination)),
                                        "source": str(source.relative_to(game))})
            copy(source, target)
    for name in ("vehicle_skills.ini", "construction_phases.ini", "settings.ini"):
        source = game / "WorldOverhaul/config/core" / name
        if source.is_file():
            copy(source, destination / source.relative_to(game))

    # Native materials refer to textures relative to media_soviet. Copy that
    # closure, including recursively found MTL references, instead of the game.
    media = game / "media_soviet"
    scanned: set[Path] = set()
    while True:
        inputs = [p for p in destination.rglob("*") if p.is_file() and p not in scanned
                  and p.suffix.lower() in {".ini", ".bak", ".mtl", ".json"}]
        if not inputs:
            break
        for target in inputs:
            scanned.add(target)
            for token in ASSET_TOKEN.findall(read(target)):
                token = token.replace("\\", "/").lstrip("/")
                for prefix in ("media_soviet/", "../media_soviet/", "../../media_soviet/"):
                    if token.startswith(prefix):
                        token = token[len(prefix):]
                        break
                candidate = media / token
                if candidate.is_file() and candidate.resolve().is_relative_to(media):
                    copy(candidate, destination / "media_soviet" / candidate.relative_to(media))

    (destination / "media_soviet").mkdir(exist_ok=True)
    plan = {"schema": 1, "game": str(game), "definitions": definitions, "files": files}
    save(destination / "fixture.json", plan)
    print(f"Prepared {len(files)} verified files and {len(definitions)} definitions at {destination}", flush=True)


def verify_fixture(fixture: Path, source: bool = False) -> None:
    plan = json.loads(read(fixture / "fixture.json"))
    for entry in plan["files"]:
        file = Path(entry["source"]) if source else fixture / entry["fixture"]
        if not file.is_file() or digest(file) != entry["sha256"]:
            raise RuntimeError(f"Fixture preservation failed: {file}")


def prepare_synthetic(fixture: Path) -> Path:
    """A positive era fixture even if editable installed catalogues are broken."""
    target = fixture.parent / "synthetic-eras"
    marker = target / "fixture.json"
    if marker.is_file():
        verify_fixture(target)
    else:
        absent_directory(target)
    source_content = fixture / "WorldOverhaul/vfx/infrastructure/content/lights"
    catalogue = json.loads(read(source_content / "lights.json"))
    entry = next(item for item in catalogue["lights"] if item["internal_name"] == "pedestrian")
    dest_content = target / "WorldOverhaul/vfx/infrastructure/content/lights"
    dest_content.mkdir(parents=True, exist_ok=True)
    if not (dest_content / entry["asset_directory"]).exists():
        shutil.copytree(source_content / entry["asset_directory"], dest_content / entry["asset_directory"])
    # Keep the actual known-valid authored four-era assets; the small document
    # owns only this one synthetic test entry and never changes installed data.
    catalogue["lights"] = [entry]
    if not (dest_content / "lights.json").exists():
        save(dest_content / "lights.json", catalogue)
    (target / "WorldOverhaul/config/infrastructure").mkdir(parents=True, exist_ok=True)
    if not (target / "media_soviet").exists():
        shutil.copytree(fixture / "media_soviet", target / "media_soviet",
                        ignore=lambda directory, names: [n for n in names if (Path(directory) / n).is_dir()])
    for family in ("junctions", "rail_crossings", "rail_signals"):
        source = source_content.parent / family
        destination = dest_content.parent / family
        if not destination.exists():
            shutil.copytree(source, destination)
    files = [{"fixture": str(p.relative_to(target)), "source": str(p), "sha256": digest(p)}
             for p in sorted(target.rglob("*")) if p.is_file() and p != marker]
    save(marker, {"schema": 1, "definitions": [], "files": files})
    return target


def canonical_output(text: str) -> str:
    # Intentional terminology change only. Do not discard parser diagnostics,
    # paths, ordering, handles, IDs, construction values, or required assets.
    return text.replace("production definition parser", "definition parser").replace(
        "launcher definition parser", "definition parser").replace(
        "production parser", "definition parser").replace("local definition parser", "definition parser").replace(
        "launcher parser", "definition parser")


def prepare_synthetic_rails(fixture: Path) -> tuple[Path, list[Path]]:
    """Positive rail cases exclude unsupported display-only profile additions."""
    target = fixture.parent / "synthetic-rails"
    config = target / "WorldOverhaul/config/infrastructure"
    manifest = target / "fixture.json"
    if manifest.is_file():
        verify_fixture(target)
        data = json.loads(read(manifest))
    else:
        absent_directory(target)
    source_config = fixture / "WorldOverhaul/config/infrastructure"
    for name in ("_profiles", "connections", "rails/profiles"):
        if not (config / name).exists():
            shutil.copytree(source_config / name, config / name)
    profile = config / "rails/profiles/rail_classes.ini"
    if not manifest.exists():
        profile.write_text(re.sub(r"(?mi)^\$(?:NAME|BADGE)\s+[^\r\n]+[\r\n]*", "", read(profile)), encoding="utf-8")
    core_config = target / "WorldOverhaul/config/core"
    if not core_config.exists():
        shutil.copytree(fixture / "WorldOverhaul/config/core", core_config)
    data = json.loads(read(fixture / "fixture.json"))
    definitions: list[str] = []
    for family in ("rails", "rail_bridges"):
        definition = next(d for d in data["definitions"] if d["family"] == family and
                          "/native/" in d["source"].replace("\\", "/"))
        source = fixture / definition["file"]
        destination = target / definition["file"]
        if not destination.parent.exists():
            shutil.copytree(source.parent, destination.parent)
        definitions.append(str(destination.relative_to(target)))
    for family in ("rails", "poles", "junctions", "rail_crossings", "rail_signals"):
        relative = Path("WorldOverhaul/vfx/infrastructure/content") / family
        if not (target / relative).exists():
            shutil.copytree(fixture / relative, target / relative)
    if not (target / "media_soviet").exists():
        shutil.copytree(fixture / "media_soviet", target / "media_soviet",
                       ignore=lambda directory, names: [n for n in names if (Path(directory) / n).is_dir()])
    files = [{"fixture": str(p.relative_to(target)), "source": str(p), "sha256": digest(p)}
             for p in sorted(target.rglob("*")) if p.is_file() and p != manifest]
    save(manifest, {"schema": 1, "definitions": definitions, "files": files,
                    "transformation": "Synthetic positive fixture only: omit unsupported $NAME and missing $BADGE display metadata; preserve all operational/cost/asset selections."})
    return config, [target / value for value in definitions]


def capture(helpers: Path, fixture: Path, output: Path, resume: bool = False, retry_prefix: str = "") -> None:
    helpers, fixture = helpers.resolve(strict=True), fixture.resolve(strict=True)
    plan = json.loads(read(fixture / "fixture.json"))
    output = output.resolve()
    if output.is_relative_to(fixture):
        raise ValueError("Capture output must be separate from fixture inputs")
    if output.is_relative_to(Path(plan["game"]).resolve()):
        raise ValueError("Capture output must be outside the installed game")
    if not resume:
        absent_directory(output)
    validator = helpers / "WorldOverhaul.DefinitionValidator.exe"
    core = helpers / "WorldOverhaul.CoreValidator.exe"
    if not validator.is_file() or not core.is_file():
        raise FileNotFoundError("Both native validators are required")
    identities = {p.name: digest(p) for p in (validator, core)}
    if resume:
        receipt = json.loads(read(output / "summary.json"))
        if receipt["helpers"] != identities or receipt["fixture_manifest_sha256"] != digest(fixture / "fixture.json"):
            raise ValueError("Resume requires unchanged helper binaries and fixture manifest")
    verify_fixture(fixture)
    synthetic = prepare_synthetic(fixture)
    rail_config, synthetic_rails = prepare_synthetic_rails(fixture)
    config, vfx, media = (fixture / p for p in ("WorldOverhaul/config/infrastructure",
                                               "WorldOverhaul/vfx/infrastructure", "media_soviet"))
    results: list[dict] = json.loads(read(output / "results.json")) if resume else []
    serial = itertools.count(len(results))
    previous = {entry["name"]: entry for entry in results}
    result_lock = threading.Lock()

    def run(name: str, executable: Path, arguments: list[str | Path], report: bool = True,
            expected: str = "parity") -> dict:
        old = previous.get(name)
        if old and not (old["expected"] == "success" and old["exit"] != 0) and not (retry_prefix and name.startswith(retry_prefix)):
            return old
        number = next(serial)
        report_path = output / f"{number:04d}-{uuid.uuid4().hex}.report"
        command = [str(executable), *(str(x) for x in arguments)]
        if report:
            command.append(str(report_path))
        started = time.monotonic()
        process = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.PIPE,
                                 timeout=90, creationflags=subprocess.CREATE_NO_WINDOW)
        stdout, stderr = (part.decode("utf-8", errors="replace").replace("\r\n", "\n")
                          for part in (process.stdout, process.stderr))
        record = {"name": name, "exit": process.returncode, "expected": expected,
                  "stdout": canonical_output(stdout), "stderr": canonical_output(stderr),
                  "report": report_path.read_text(encoding="utf-8") if report and report_path.exists() else None,
                  "seconds": round(time.monotonic() - started, 3), "command": command}
        with result_lock:
            results[:] = [item for item in results if item["name"] != name]
            results.append(record)
            save(output / "results.json", sorted(results, key=lambda r: r["name"]))
            print(f"{number + 1}: {name}: exit {process.returncode}", flush=True)
        return record

    def batch(cases: list[tuple[str, list[str | Path]]]) -> None:
        with ThreadPoolExecutor(max_workers=4) as pool:
            list(pool.map(lambda case: run(case[0], validator, case[1]), cases))

    for era in ERAS:
        run(f"catalogue/{era}", validator, ["--catalogues", config, vfx, media, era])
        run(f"catalogue-synthetic/{era}", validator,
            ["--catalogues", synthetic / "WorldOverhaul/config/infrastructure",
             synthetic / "WorldOverhaul/vfx/infrastructure", synthetic / "media_soviet", era], expected="success")
    batch([("definition/" + d["source"], [config, fixture / d["file"], vfx, media])
           for d in plan["definitions"]])
    profiles = config / "rails/profiles/rail_classes.ini"
    for name in re.findall(r"(?mi)^\s*\$RAIL_CLASS_PROFILE\s+(\S+)", read(profiles)):
        run("rail-class/" + name, validator, ["--rail-classes", profiles, config, name], report=False)
    for name in re.findall(r"(?mi)^\s*\$RAIL_CLASS_PROFILE\s+(\S+)", read(profiles)):
        run("rail-class-synthetic/" + name, validator,
            ["--rail-classes", rail_config / "rails/profiles/rail_classes.ini", rail_config, name],
            report=False, expected="success")
    for candidate in synthetic_rails:
        family = candidate.relative_to(rail_config).parts[0]
        run("definition-synthetic/" + family, validator, [rail_config, candidate, vfx, media], expected="success")
        for era in ERAS:
            run("cost-synthetic/" + family + "/" + era, validator,
                ["--costs", rail_config, candidate, vfx, media, era], expected="success")

    # Costs for native and custom examples of every family, plus definitions
    # carrying era-aware lights/poles/trees. Base/era/total are all compared.
    selected: dict[str, dict] = {}
    for definition in plan["definitions"]:
        tier = "custom" if "/custom/" in definition["source"].replace("\\", "/") else "native"
        selected.setdefault(definition["family"] + "/" + tier, definition)
    for definition in plan["definitions"]:
        if re.search(r"(?mi)^\s*\$(?:LIGHT|POLE|TREE|CATANARY_SET)\b", read(fixture / definition["file"])):
            selected.setdefault(definition["family"] + "/era-aware", definition)
    batch([(f"cost/{key}/{era}", ["--costs", config, fixture / definition["file"], vfx, media, era])
           for key, definition in selected.items() for era in ERAS])

    # Mutations live beside the candidate so relative asset resolution remains
    # identical. Only newly-created .bak files are touched and they are removed.
    road = next(d for d in plan["definitions"] if d["family"] == "roads")
    source = fixture / road["file"]
    original = read(source)
    cases = {
        "invalid-width": re.sub(r"(?m)^\$WIDTH\s+[^\r\n]+", "$WIDTH -1", original, count=1),
        "missing-icon": re.sub(r"(?m)^\$ICON\s+[^\r\n]+", "$ICON parity-missing.png", original, count=1),
        "missing-surface": re.sub(r"(?m)^\$SURFACE\s+[^\r\n]+", "$SURFACE parity_missing_999999", original, count=1),
        "duplicate-identity": original + "\n$INTERNAL_NAME parity_duplicate\n",
        "unknown-token": original + "\n$PARITY_FUTURE_SETTING 123\n",
        "repeated-phase": original + "\n$PHASE SOVIET_CONSTRUCTION_GRAVEL_LAYING\n$COST_RESOURCE gravel 0.125\n",
    }
    for key, text in cases.items():
        candidate = source.with_name("parity-" + key + ".bak")
        if candidate.exists():
            raise ValueError(f"Refusing existing mutation candidate: {candidate}")
        try:
            candidate.write_text(text, encoding="utf-8")
            run("mutation/" + key, validator, [config, candidate, vfx, media])
            if key in {"unknown-token", "repeated-phase"}:
                run("mutation-cost/" + key, validator, ["--costs", config, candidate, vfx, media, "mid"])
        finally:
            candidate.unlink(missing_ok=True)

    core_config = fixture / "WorldOverhaul/config/core"
    skills, phases = core_config / "vehicle_skills.ini", core_config / "construction_phases.ini"
    run("core/installed", core, [skills, phases], expected="success")
    invalid = core_config / "parity-invalid-phases.bak"
    if invalid.exists():
        raise ValueError(f"Refusing existing mutation candidate: {invalid}")
    try:
        invalid.write_text("$PHASE parity_invalid\n$SKILL missing_parity_skill 1\n$ADD_PHASE\n", encoding="utf-8")
        run("core/unknown-skill", core, [skills, invalid], expected="failure")
    finally:
        invalid.unlink(missing_ok=True)
    verify_fixture(fixture)
    verify_fixture(fixture, source=True)
    if identities != {p.name: digest(p) for p in (validator, core)}:
        raise RuntimeError("A helper binary changed during capture; do not compare mixed builds")
    summary = {"cases": len(results), "accepted": sum(r["exit"] == 0 for r in results),
               "rejected": sum(r["exit"] != 0 for r in results),
               "helpers": identities,
               "fixture_manifest_sha256": digest(fixture / "fixture.json"), "preserved": True}
    save(output / "summary.json", summary)
    print(json.dumps(summary), flush=True)


def compare(baseline: Path, current: Path, report: Path) -> bool:
    before, after = (sorted(json.loads(read(p / "results.json")), key=lambda r: r["name"])
                     for p in (baseline, current))
    differences = []
    if [r["name"] for r in before] != [r["name"] for r in after]:
        differences.append({"case": "case-list", "reason": "Different ordered case names"})
    else:
        for old, new in zip(before, after):
            changed = [key for key in ("exit", "stdout", "stderr", "report") if old[key] != new[key]]
            if changed:
                differences.append({"case": old["name"], "fields": changed})
            if new["expected"] == "success" and new["exit"] != 0:
                differences.append({"case": new["name"], "reason": "Required success case failed"})
            if new["expected"] == "failure" and new["exit"] == 0:
                differences.append({"case": new["name"], "reason": "Required rejection case passed"})
    result = {"passed": not differences, "cases": len(before), "differences": differences,
              "comparison": "exit, diagnostics, exact dependency/catalogue/cost reports; parser banner wording only normalized"}
    save(report, result)
    print(json.dumps(result, indent=2), flush=True)
    return not differences


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    prepare_parser = commands.add_parser("prepare")
    prepare_parser.add_argument("--game-root", type=Path, required=True)
    prepare_parser.add_argument("--fixture", type=Path, required=True)
    capture_parser = commands.add_parser("capture")
    capture_parser.add_argument("--helpers", type=Path, required=True)
    capture_parser.add_argument("--fixture", type=Path, required=True)
    capture_parser.add_argument("--output", type=Path, required=True)
    capture_parser.add_argument("--resume", action="store_true", help="Retain completed cases; retry required-success failures")
    capture_parser.add_argument("--retry-prefix", default="", help="With --resume, rerun matching case names")
    compare_parser = commands.add_parser("compare")
    compare_parser.add_argument("--baseline", type=Path, required=True)
    compare_parser.add_argument("--current", type=Path, required=True)
    compare_parser.add_argument("--report", type=Path, required=True)
    args = parser.parse_args()
    if args.action == "prepare":
        prepare(args.game_root, args.fixture)
    elif args.action == "capture":
        capture(args.helpers, args.fixture, args.output, args.resume, args.retry_prefix)
    else:
        return 0 if compare(args.baseline, args.current, args.report) else 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
