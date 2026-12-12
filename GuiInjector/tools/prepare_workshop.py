"""Build a component Workshop upload folder from an explicit release recipe.

No Steam upload, runtime installation, feed publication or state generation.
Uses Python's standard library. Existing output directories are never replaced.
"""
import argparse
import hashlib
import fnmatch
import json
import os
from pathlib import Path
import re
import shutil
import tempfile


COPY_OPERATIONS = ('copy-only', 'update', 'copy')
DIRECTORY_OPERATIONS = ('remove-dir', 'create-dir')
UPDATER_PATHS = ('.migrated', 'launcher-baseline.json',
                 'state/gui_injector/injector-update-receipt.json', 'worldoverhaul_updater.exe')


def require(condition, message):
    if not condition:
        raise ValueError(message)


def unique_keys(pairs):
    result = {}
    for key, value in pairs:
        require(key not in result, f"Duplicate JSON key: {key}")
        result[key] = value
    return result


def relative(value):
    require(isinstance(value, str) and 0 < len(value) <= 240, "Invalid relative path")
    require(not any(ord(c) < 32 or c in '<>:"\\|?*' for c in value), f"Invalid path: {value}")
    for part in value.split('/'):
        require(part not in ('', '.', '..') and not part.endswith(('.', ' '))
                and not re.match(r'^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)', part, re.I), f"Invalid path: {value}")
    return value


def destination(value, operation, *, writes_file=False):
    relative(value)
    target = value.lower()
    require(not at_or_below(target, 'wo_packages.ini'), 'The launcher manages wo_packages.ini locally')
    require(target.rsplit('/', 1)[-1] != 'worldoverhaul_updater.exe',
            f'The updater manages worldoverhaul_updater.exe: {value}')
    for reserved in UPDATER_PATHS:
        require(not at_or_below(target, reserved)
                and (not (writes_file or operation in ('remove', 'remove-dir')) or not at_or_below(reserved, target)),
                f'The updater manages {reserved}: {value}')


def no_links(path):
    for part in [path, *path.parents]:
        if part.exists() or part.is_symlink():
            stat = part.lstat()
            require(not part.is_symlink() and not getattr(stat, 'st_file_attributes', 0) & 0x400, f"Linked path: {part}")
    return path


def inside(root, value):
    return no_links(root / relative(value))


def digest(path):
    with path.open('rb') as stream:
        return hashlib.file_digest(stream, 'sha256').hexdigest().upper()


def at_or_below(target, parent):
    return target == parent or target.startswith(parent + '/')


def check_destination(target, action, directory, previous):
    for other, other_action in previous:
        if not (at_or_below(target, other) or at_or_below(other, target)):
            continue
        if other_action == 'remove' and target == other and action in COPY_OPERATIONS:
            continue  # Legacy remove followed by a single replacement.
        if action in (*COPY_OPERATIONS, 'create-dir'):
            child = target.startswith(other + '/')
            if other_action == 'create-dir' and (child or (target == other and directory and action in COPY_OPERATIONS)):
                continue
            if other_action == 'remove-dir' and (child or (target == other and directory)):
                continue
        raise ValueError(f'Conflicting destination: {target}')


def prepare(recipe_path, input_root, output, *, release_layout=False):
    input_root = no_links(Path(input_root).absolute()).resolve()
    output = no_links(Path(output).absolute()).resolve()
    require(input_root.is_dir(), "Input root must exist")
    require(not output.exists(), "Output already exists; choose a new release directory")
    require(release_layout or (not output.is_relative_to(input_root) and not input_root.is_relative_to(output)), "Output and input must be separate trees")
    recipe_path = no_links(Path(recipe_path).absolute())
    require(recipe_path.stat().st_size <= 4 * 1024 * 1024, "Recipe exceeds 4 MiB")
    recipe = json.loads(recipe_path.read_text(encoding='utf-8'), object_pairs_hook=unique_keys)
    fields = {'schemaVersion', 'workshopId', 'version', 'operations'} | ({'excludes'} if release_layout else {'workshopConfig', 'previewImage'})
    require(type(recipe) is dict and set(recipe) == fields, "Unexpected recipe fields")
    excludes = recipe.get('excludes', [])
    require(type(excludes) is list and all(type(x) is str and x for x in excludes), "Invalid exclusions")
    def excluded(path):
        return any(fnmatch.fnmatchcase(path.lower(), pattern.lower()) or
                   (pattern.startswith('**/') and fnmatch.fnmatchcase(path.lower(), pattern[3:].lower())) for pattern in excludes)
    require(type(recipe['schemaVersion']) is int and recipe['schemaVersion'] == 1, "Unsupported recipe schema")
    item_id, version = recipe['workshopId'], recipe['version']
    require(type(item_id) is str and re.fullmatch(r'0|[1-9][0-9]*' if release_layout else r'[1-9][0-9]*', item_id) and int(item_id) <= 18446744073709551615, "Invalid Workshop ID")
    require(type(version) is str and re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._+\-]{0,63}', version), "Invalid release version")
    if not release_layout:
        config = inside(input_root, recipe['workshopConfig'])
        preview = inside(input_root, recipe['previewImage'])
        require(config.is_file() and preview.is_file(), "Workshop metadata and preview must exist")
        require(config.stat().st_size <= 1024 * 1024, "Workshop metadata exceeds 1 MiB")
        ids = re.findall(r'^\s*\$ITEM_ID\s+(\d+)\s*$', config.read_text(encoding='utf-8-sig'), re.M | re.I)
        require(ids == [item_id], "workshopconfig.ini must contain the recipe's single $ITEM_ID")
        with preview.open('rb') as stream:
            require(stream.read(8) == b'\x89PNG\r\n\x1a\n', "Preview must be a PNG")
    require(type(recipe['operations']) is list and len(recipe['operations']) <= 10000, "Invalid operations")
    operations, copies, destinations = [], [], []
    for index, instruction in enumerate(recipe['operations']):
        require(type(instruction) is dict, "Operation must be an object")
        action = instruction.get('operation')
        require(action in (*COPY_OPERATIONS, *DIRECTORY_OPERATIONS, 'remove'), "Unknown operation")
        fields = {'operation', 'destination'}
        if action in COPY_OPERATIONS:
            fields.add('source')
        require(set(instruction) == fields, "Unexpected operation fields")
        target = instruction['destination']
        destination(target, action)
        source = inside(input_root, instruction['source']) if action in COPY_OPERATIONS else None
        directory = action == 'create-dir' or (source is not None and source.is_dir())
        check_destination(target.lower(), action, directory, destinations)
        destinations.append((target.lower(), action))
        op = {'operation': action, 'destination': target}
        if source is not None:
            require(source.exists(), f"Missing source: {source}")
            require(not output.is_relative_to(source) and not source.is_relative_to(output), 'Source overlaps output')
            road_state = action in ('update', 'copy') and target.lower() == 'state/infrastructure/roads/type_ids.state'
            require(road_state or not excluded(source.name), f'Explicit source is excluded: {source}')
            packaged = target if release_layout else f'payload/{index:04d}'
            if directory:
                op['source'], op['files'] = packaged, []
                seen = set()
                for directory, dirs, files in os.walk(source, followlinks=False):
                    for name in dirs + files:
                        no_links(Path(directory) / name)
                    for name in sorted(files):
                        path = Path(directory) / name
                        rel = path.relative_to(source).as_posix()
                        if excluded(rel):
                            continue
                        destination(target + '/' + rel, action, writes_file=True)
                        require(rel.lower() not in seen, f"Case-colliding file: {rel}")
                        seen.add(rel.lower())
                        sha = digest(path)
                        op['files'].append({'path': rel, 'sha256': sha})
                        copies.append((path, packaged + '/' + rel, sha))
                op['files'].sort(key=lambda item: item['path'].lower())
            else:
                require(source.is_file(), f"Unsupported source: {source}")
                destination(target, action, writes_file=True)
                require(road_state or not source.name.lower().endswith('.state'), "Generated state files must not be packaged")
                op['source'], op['sha256'] = packaged, digest(source)
                copies.append((source, packaged, op['sha256']))
        operations.append(op)
    require(len(copies) <= 10000, "Package exceeds 10,000 files")
    manifest = {'schemaVersion': 1, 'workshopId': item_id, 'version': version, 'operations': operations}
    manifest_text = json.dumps(manifest, indent=2) + '\n'
    require(len(manifest_text.encode('utf-8')) <= 4 * 1024 * 1024, "Manifest exceeds 4 MiB")
    output.parent.mkdir(parents=True, exist_ok=True)
    staging = Path(tempfile.mkdtemp(prefix='.workshop-prepare-', dir=output.parent))
    try:
        for op in operations:
            if 'files' in op:
                (staging / op['source']).mkdir(parents=True)
        for source, rel, sha in copies:
            target = staging / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(no_links(source), target)
            require(digest(target) == sha, f"Source changed while packaging: {source}")
        if not release_layout:
            shutil.copyfile(config, staging / 'workshopconfig.ini')
            shutil.copyfile(preview, staging / 'previewimage.png')
        (staging / 'manifest.json').write_text(manifest_text, encoding='utf-8')
        require(not output.exists(), "Output appeared while packaging")
        staging.rename(output)
    finally:
        # Only the unique staging directory created by this invocation is eligible for cleanup.
        require(staging.parent.resolve() == output.parent.resolve(), "Unexpected staging location")
        if staging.exists():
            no_links(staging)
            shutil.rmtree(staging)
    return output / 'manifest.json'


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--recipe', required=True, type=Path)
    parser.add_argument('--input-root', required=True, type=Path)
    parser.add_argument('--output', required=True, type=Path)
    args = parser.parse_args()
    manifest_path = prepare(args.recipe, args.input_root, args.output)
    print(f'Prepared {manifest_path}')
