"""Package explicit prebuilt WorldOverhaul Release artifacts. No compilation or deployment.

$BUILD_DIRECTORY names the prebuilt artifact tree beneath $SOURCE_ROOT; its
bin/Release/WorldOverhaul.dll must already exist. The caller is responsible for
building that DLL for the requested version and branch. Packaging neither stamps
nor verifies the DLL's embedded version or branch.
"""
import argparse
import json
from pathlib import Path
import re
import shlex
import shutil
import tempfile
import uuid

from prepare_workshop import prepare, require, inside, no_links


def read_settings(path):
    path = Path(path).resolve()
    single, operations, excludes = {}, [], []
    arity = {'SOURCE_ROOT': 1, 'BUILD_DIRECTORY': 1, 'OUTPUT': 1, 'VERSION': 1, 'WORKSHOP_ID': 1,
             'COPY_ONLY': 2, 'UPDATE': 2, 'REMOVE': 1, 'EXCLUDE': 1, 'PREVIEW_IMAGE': 1,
             'WORKSHOP_OWNER_ID': 1, 'WORKSHOP_NAME': 1, 'WORKSHOP_DESCRIPTION': 1,
             'WORKSHOP_TYPE': 1, 'WORKSHOP_VISIBILITY': 1}
    for number, line in enumerate(path.read_text(encoding='utf-8-sig').splitlines(), 1):
        line = line.strip()
        if not line or line.startswith('#'):
            continue
        parts = shlex.split(line, posix=True)
        key = parts[0].upper().removeprefix('$')
        require(parts[0].startswith('$') and key in arity and len(parts) == arity[key] + 1,
                f'{path}:{number}: unknown token or wrong argument count')
        if key in {'COPY_ONLY', 'UPDATE', 'REMOVE'}:
            op = {'operation': key.lower().replace('_', '-'), 'destination': parts[-1]}
            if key != 'REMOVE':
                op['source'] = parts[1]
            operations.append(op)
        elif key == 'EXCLUDE':
            excludes.append(parts[1])
        else:
            require(key not in single, f'Duplicate ${key}')
            single[key] = parts[1]
    require(set(single) - {'PREVIEW_IMAGE'} == {'SOURCE_ROOT', 'BUILD_DIRECTORY', 'OUTPUT', 'VERSION', 'WORKSHOP_ID',
            'WORKSHOP_OWNER_ID', 'WORKSHOP_NAME', 'WORKSHOP_DESCRIPTION', 'WORKSHOP_TYPE', 'WORKSHOP_VISIBILITY'},
            'Missing releaser setting')
    require(re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._+\-]{0,63}', single['VERSION']), 'Invalid version')
    number_parts = single['VERSION'].split('.')
    require(re.fullmatch(r'[0-9]+\.[0-9]+\.[0-9]+(?:\.[0-9]+)?', single['VERSION'])
            and all(int(part) <= 65535 for part in number_parts),
            'Package DLL version must be three or four numeric parts, each 0..65535')
    # The release scheme allocates 3-part releases; a nonzero fourth component
    # would otherwise be carried into the version resource unnoticed.
    require(len(number_parts) == 3 or int(number_parts[3]) == 0,
            'Package DLL version must not use a nonzero fourth component')
    require(re.fullmatch(r'0|[1-9][0-9]*', single['WORKSHOP_ID']) and int(single['WORKSHOP_ID']) < 2**64,
            'Invalid Workshop ID')
    metadata = workshop_metadata(single)
    source = no_links((path.parent / single['SOURCE_ROOT']).absolute()).resolve()
    build = inside(source, single['BUILD_DIRECTORY']).resolve()
    output = inside(path.parent, single['OUTPUT']).resolve()
    require(not output.is_relative_to(build) and not build.is_relative_to(output), 'Output overlaps build directory')
    for op in operations:
        require(op['destination'].split('/')[0].lower() != 'configuration.ini', 'configuration.ini belongs to the injector')
        require(op['destination'].split('/')[0].lower() not in {'workshopconfig.ini', 'previewimage.png'},
                'Workshop metadata and preview are not installation operations')
        if 'source' in op:
            target = inside(source, op['source']).resolve()
            require(not output.is_relative_to(target) and not target.is_relative_to(output), 'Source overlaps output')
            require(target.exists(), f'Missing source: {target}')
    dll = (build / 'bin/Release/WorldOverhaul.dll').relative_to(source).as_posix()
    recipe = {'schemaVersion': 1, 'workshopId': single['WORKSHOP_ID'], 'version': single['VERSION'],
              'excludes': excludes, 'operations': [{'operation': 'update', 'source': dll,
              'destination': 'bin/WorldOverhaul.dll'}, *operations]}
    preview = inside(source, single['PREVIEW_IMAGE']) if 'PREVIEW_IMAGE' in single else None
    return source, build, output, recipe, preview, metadata


def workshop_metadata(settings):
    owner = settings['WORKSHOP_OWNER_ID']
    require(re.fullmatch(r'0|[1-9][0-9]*', owner) and int(owner) < 2**64, 'Invalid Workshop owner ID')
    require(settings['WORKSHOP_VISIBILITY'] in {'0', '1', '2', '3'}, 'Invalid Workshop visibility')
    require(settings['WORKSHOP_TYPE'] in {
        'WORKSHOP_ITEMTYPE_TEXT', 'WORKSHOP_ITEMTYPE_VEHICLESKIN', 'WORKSHOP_ITEMTYPE_LANDSCAPE',
        'WORKSHOP_ITEMTYPE_VEHICLE', 'WORKSHOP_ITEMTYPE_BUILDINGSKIN',
        'WORKSHOP_ITEMTYPE_BUILDINGEDITOR_ELEMENT', 'WORKSHOP_ITEMTYPE_BUILDING', 'WORKSHOP_ITEMTYPE_SCRIPT'},
        'Invalid Workshop item type')
    for key in ('WORKSHOP_NAME', 'WORKSHOP_DESCRIPTION'):
        value = settings[key]
        require(value.strip() and len(value) <= 8000 and not any(c == '"' or ord(c) < 32 for c in value),
                f'Invalid ${key}: use nonempty single-line text without double quotes or control characters')
    return ('# Generated by release_component.py from releaser.ini.\n'
            '# Component installation is described separately by manifest.json.\n'
            f'$ITEM_ID {settings["WORKSHOP_ID"]}\n$OWNER_ID {owner}\n'
            f'$ITEM_TYPE {settings["WORKSHOP_TYPE"]}\n$VISIBILITY {settings["WORKSHOP_VISIBILITY"]}\n'
            f'$ITEM_NAME "{settings["WORKSHOP_NAME"]}"\n'
            f'$ITEM_DESC "{settings["WORKSHOP_DESCRIPTION"]}"\n$END\n')


def write_workshop_metadata(output, metadata):
    with inside(output, 'workshopconfig.ini').open('x', encoding='utf-8', newline='\n') as stream:
        stream.write(metadata)


def prune_previous_packages(output, log=print):
    """Delete only generated backups beside a successfully prepared package."""
    output = Path(output).absolute()
    no_links(output)
    require((output / 'manifest.json').is_file(), 'Current component package has no manifest')
    parent = output.parent.resolve()
    removed = []
    for backup in sorted(parent.iterdir()):
        if not re.fullmatch(re.escape(output.name) + r'\.previous-[0-9a-f]{32}', backup.name):
            continue
        try:
            no_links(backup)
            require(backup.resolve().parent == parent and backup.resolve() != output.resolve(),
                    'Backup is outside the component output directory')
            require(backup.is_dir(), 'Backup is not a directory')
            entries = list(backup.iterdir())
            manifest = backup / 'manifest.json'
            # An empty directory may remain after a previous cleanup was interrupted.
            if entries:
                no_links(manifest)
                value = json.loads(manifest.read_text(encoding='utf-8-sig'))
                require(isinstance(value, dict) and value.get('schemaVersion') == 1 and isinstance(value.get('operations'), list),
                        'Backup has no recognized package manifest')
            # Check the complete tree before any recursive deletion. Keep the
            # manifest until last so interrupted cleanup remains identifiable.
            for child in backup.rglob('*'):
                no_links(child)
            for child in entries:
                if child == manifest:
                    continue
                no_links(child)
                if child.is_dir():
                    shutil.rmtree(child)
                else:
                    child.unlink()
            manifest.unlink(missing_ok=True)
            backup.rmdir()
            removed.append(backup)
            log('Removed previous component package: ' + str(backup))
        except (OSError, ValueError) as exc:
            log('Component backup cleanup deferred for ' + str(backup) + ': ' + str(exc))
    return removed


def run(config, branch='stable', *, prebuilt=False):
    require(prebuilt, 'Prebuilt packaging requires explicit opt-in: pass prebuilt=True or --prebuilt. '
            'Build the component separately with the recipe version and requested branch first.')
    require(branch in ('stable', 'beta'), 'Release branch must be stable or beta')
    source, build, output, recipe, preview, metadata = read_settings(config)
    package_dll = no_links(build / 'bin/Release/WorldOverhaul.dll')
    require(package_dll.is_file() and package_dll.stat().st_size > 0,
            f'Missing or empty prebuilt component DLL: {package_dll}. Build it separately before packaging.')
    # Capture before replacing output: the configured preview may live in that folder.
    preview_data = None
    if preview is not None:
        require(preview.is_file() and preview.stat().st_size < 1_000_000, 'Preview must exist and be under 1 MB')
        preview_data = preview.read_bytes()
        require(preview_data.startswith(b'\x89PNG\r\n\x1a\n'), 'Preview must be PNG')
    require(not any(op['destination'].split('/')[0].lower() == 'previewimage.png'
                    for op in recipe['operations']), 'Workshop preview is not an installation operation')
    print(f'Packaging prebuilt DLL for {branch}: {package_dll}', flush=True)
    print('No build or version stamping is performed. The caller must supply the correct version and branch.', flush=True)
    # Prepare outside the final directory. Failures leave the preceding package untouched.
    output.parent.mkdir(parents=True, exist_ok=True)
    pending = output.with_name('.' + output.name + '-pending-' + uuid.uuid4().hex)
    with tempfile.TemporaryDirectory(prefix='worldoverhaul-recipe-') as temporary:
        recipe_path = Path(temporary) / 'recipe.json'
        recipe_path.write_text(json.dumps(recipe), encoding='utf-8')
        prepare(recipe_path, source, pending, release_layout=True)
    write_workshop_metadata(pending, metadata)
    if preview_data is not None:
        with (pending / 'previewimage.png').open('xb') as stream:
            stream.write(preview_data)
        require((pending / 'previewimage.png').read_bytes() == preview_data, 'Preview copy verification failed')
    backup = None
    if output.exists():
        require(output.is_dir(), 'Output is not a directory')
        require(not any(output.iterdir()) or (output / 'manifest.json').is_file(),
                'Refusing to replace a nonempty folder without a previous manifest; prepared files remain at ' + str(pending))
        backup = output.with_name(output.name + '.previous-' + uuid.uuid4().hex)
        output.rename(backup)
    try:
        pending.rename(output)
    except OSError:
        if backup is not None:
            backup.rename(output)
        raise
    # The previous output is only a rollback copy until promotion succeeds.
    # Also sweep backups left by older versions of this tool or a file lock.
    prune_previous_packages(output)
    print('Prepared: ' + str(output))
    print('Version: ' + recipe['version'] + '; Workshop ID: ' + recipe['workshopId'])
    if recipe['workshopId'] == '0':
        print('UNPUBLISHED: set the assigned Workshop ID and rerun before launcher installation.')
    return output


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--config', required=True, type=Path)
    parser.add_argument('--branch', choices=('stable', 'beta'), default='stable',
                        help='Intended branch of the supplied DLL; packaging does not change or verify it')
    parser.add_argument('--prebuilt', action='store_true', required=True,
                        help='Package already built artifacts; the caller guarantees their version and branch')
    args = parser.parse_args()
    run(args.config, args.branch, prebuilt=args.prebuilt)
