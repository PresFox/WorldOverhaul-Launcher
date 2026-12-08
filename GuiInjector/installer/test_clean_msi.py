"""Real MSI transactions in a unique per-user fixture, never the game installation.

Usage: python test_clean_msi.py NORMAL_BUILD_DIR CLEAN_BUILD_DIR TEST_OUTPUT_PARENT [WIX_EXE]
Build directories contain Payload.wxs and native/Release/InstallerActions.dll.
Fixture packages use fresh product/upgrade/component GUIDs and a private HKCU key.
They reuse the production sequence, UI, payload policies and compiled actions.
"""
import json
from pathlib import Path
import shutil
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET

normal, clean, parent = (Path(x).resolve() for x in sys.argv[1:4])
source = Path(__file__).resolve().parent
wix = Path(sys.argv[4]).resolve() if len(sys.argv) > 4 else source.parents[1] / 'artifacts/Installer/tools/wix.exe'
identity = uuid.uuid4()
root = parent / ('msi-transaction-fixture-' + identity.hex)
root.mkdir()  # Must not adopt an existing directory.
assert root.parent == parent
game = root / 'Game space unicode é'; game.mkdir()
exe = game / 'SOVIET64.exe'
shutil.copy2(normal / 'payload/worldOverhaul.exe', exe)  # Only used for the PE header.
(game / 'unrelated-save.txt').write_text('untouched')
target = game / 'WorldOverhaul'
ns = '{http://wixtoolset.org/schemas/v4/wxs}'
ET.register_namespace('', ns[1:-1])
upgrade = '{' + str(uuid.uuid5(identity, 'upgrade')) + '}'
key = 'Software\\WorldOverhaulInstallerTests\\' + identity.hex

def fixture(build, version, is_clean):
    folder = root / version; folder.mkdir()
    # No real product/registry identity or shell shortcuts can be touched.
    package = (source / 'Package.wxs').read_text().replace('Scope="perMachine"', 'Scope="perUser"')
    package = package.replace('Name="WorldOverhaul" Manufacturer=', 'Name="WorldOverhaul installer fixture ' + identity.hex + '" Manufacturer=')
    package = package.replace('725BA8DC-E299-43E5-B52C-651064806222', upgrade.strip('{}'))
    package = package.replace('Root="HKLM"', 'Root="HKCU"').replace('Software\\WorldOverhaul\\Installer', key)
    import re
    package = re.sub(r'Guid="([^"]+)"', lambda m: 'Guid="{' + str(uuid.uuid5(identity, m[1])) + '}"', package)
    (folder / 'Package.wxs').write_text(package)
    payload = ET.parse(build / 'Payload.wxs')
    expected = {}
    fixture_files = {'worldOverhaul.exe', 'WorldOverhaulLoader.dll', 'navigation.ini', 'config/launcher/settings.ini', 'README.txt'}
    for group in payload.iter(ns + 'ComponentGroup'):
        for component in list(group):
            sources = [Path(f.get('Source')) for f in component.iter(ns + 'File')]
            paths = [p.relative_to(build / 'payload').as_posix() for p in sources]
            assert 'configuration.ini' not in paths, 'The installer must leave the obsolete registry unowned'
            if any(path not in fixture_files for path in paths):
                group.remove(component); continue
            component.set('Guid', '{' + str(uuid.uuid5(identity, component.get('Guid'))) + '}')
            for path, file in zip(paths, sources):
                expected[path] = file.read_bytes()
            for value in component.iter(ns + 'RegistryValue'):
                value.set('Root', 'HKCU'); value.set('Key', value.get('Key').replace('Software\\WorldOverhaul\\Installer', key))
    assert expected.keys() == fixture_files, 'Missing transaction fixture files: ' + repr(fixture_files - expected.keys())
    payload.write(folder / 'Payload.wxs', encoding='utf-8', xml_declaration=True)
    msi = folder / 'fixture.msi'
    code = '{' + str(uuid.uuid5(identity, version)) + '}'
    subprocess.run([str(wix), 'build', str(folder / 'Package.wxs'), str(source / 'UI.wxs'), str(folder / 'Payload.wxs'),
                    '-arch', 'x64', '-ext', 'WixToolset.UI.wixext/6.0.2', '-d', 'Version=' + version,
                    '-d', 'ProductCode=' + code, '-d', 'Actions=' + str(build / 'native/Release/InstallerActions.dll'),
                    '-d', 'CleanRelease=' + str(int(is_clean)), '-o', str(msi)], check=True, capture_output=True, text=True)
    return msi, code, expected

def install(msi, extra=()):
    log = msi.parent / ('uninstall.log' if extra else 'install.log')
    # MSI parses PROPERTY="value" rather than the CRT's "PROPERTY=value".
    # Paths are fixture-owned Windows filenames, which cannot contain quotes.
    command = ('msiexec.exe /i "{}" /qn /norestart /L*V "{}" GAMEEXE="{}" '
               'CHOICESINITIALIZED=1 {}').format(msi, log, exe, ' '.join(extra))
    result = subprocess.run(command, timeout=120)
    assert result.returncode == 0, (result.returncode, str(log))

first, _, expected = fixture(normal, '1.0.0', False)
second, _, expected_clean = fixture(clean, '1.0.1', True)
third, _, expected_upgrade = fixture(normal, '1.0.2', False)
current = None
try:
    # Fresh normal installation, then deliberately edited/unknown files.
    install(first); current = first
    assert all((target / name).read_bytes() == value for name, value in expected.items())
    assert not (target / 'configuration.ini').exists(), 'A fresh install created the obsolete registry'
    (target / 'config/launcher/settings.ini').write_text('user settings')
    (target / 'configuration.ini').write_text('user component settings')
    (target / 'navigation.ini').write_text('user navigation')
    (target / 'obsolete/nested').mkdir(parents=True)
    (target / 'obsolete/nested/untracked.dll').write_bytes(b'old component')
    (target / 'state/old.state').write_text('old state')
    install(second); current = second
    assert all((target / name).read_bytes() == value for name, value in expected_clean.items()), 'Clean upgrade did not install the complete matching-version payload'
    assert not (target / 'obsolete').exists() and not (target / 'state/old.state').exists()
    assert not (target / 'configuration.ini').exists(), 'A clean upgrade restored the obsolete registry'
    assert all((target / name).is_dir() for name in ('cache', 'dumps', 'logs', 'state'))
    # A subsequent normal release must revert to preserving edited INIs/data.
    (target / 'config/launcher/settings.ini').write_text('keep after clean')
    (target / 'configuration.ini').write_text('keep component selections')
    component_settings = target / 'config/core/settings.ini'
    component_settings.parent.mkdir()
    component_settings.write_text('keep component preferences')
    component_dll = target / 'bin/wo_core.dll'
    component_dll.parent.mkdir(exist_ok=True)
    component_dll.write_bytes(b'installed by Workshop')
    (target / 'state/new.state').write_text('keep state')
    loader = target / 'WorldOverhaulLoader.dll'
    loader.write_bytes(b'obsolete unversioned fixture Loader')
    install(third); current = third
    assert loader.read_bytes() == expected_upgrade['WorldOverhaulLoader.dll'], 'Ordinary upgrade did not replace the obsolete Loader'
    def check_player_files():
        assert (target / 'config/launcher/settings.ini').read_text() == 'keep after clean'
        assert (target / 'configuration.ini').read_text() == 'keep component selections'
        assert component_settings.read_text() == 'keep component preferences'
        assert component_dll.read_bytes() == b'installed by Workshop'
    check_player_files()
    assert (target / 'state/new.state').read_text() == 'keep state'
    assert (game / 'unrelated-save.txt').read_text() == 'untouched'
    install(third, ['REMOVE=ALL']); current = None
    assert not loader.exists(), 'Ordinary uninstall retained the MSI-owned Loader'
    check_player_files()
    # No MSI product is installed now, but user data remains from that uninstall.
    install(second); current = second
    assert all((target / name).read_bytes() == value for name, value in expected_clean.items())
    assert not component_settings.exists() and not component_dll.exists(), 'Clean adoption retained old component files'
    assert not (target / 'configuration.ini').exists(), 'Clean adoption retained the obsolete registry'
    assert not (target / 'state/new.state').exists(), 'Clean adoption retained old data'
    (target / 'state/after-clean.state').write_text('preserve on uninstall')
    install(second, ['REMOVE=ALL']); current = None
    assert not loader.exists(), 'Clean MSI uninstall retained the MSI-owned Loader'
    assert (target / 'state/after-clean.state').read_text() == 'preserve on uninstall', 'Clean MSI uninstall must not recursively clean'
    print('PASS: real isolated MSI fresh install, normal-to-clean upgrade, matching-version payload/default INIs restored, stale files removed, empty folders recreated, next normal upgrade preserves settings/state, clean adoption and non-destructive uninstall.', flush=True)
finally:
    if current:
        install(current, ['REMOVE=ALL'])
    (root / 'evidence.json').write_text(json.dumps({'fixture': str(root), 'upgradeCode': upgrade, 'registryKey': key,
        'normalBuild': str(normal), 'cleanBuild': str(clean)}, indent=2))
    print('Isolated transaction evidence:', root, flush=True)
