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
    for group in payload.iter(ns + 'ComponentGroup'):
        for component in list(group):
            files = list(component.iter(ns + 'File'))
            if files and any(f.get('Name') not in {'worldOverhaul.exe', 'navigation.ini', 'settings.ini', 'configuration.ini', 'README.txt'} for f in files):
                group.remove(component); continue
            component.set('Guid', '{' + str(uuid.uuid5(identity, component.get('Guid'))) + '}')
            for f in files:
                relative = 'config/launcher/settings.ini' if f.get('Name') == 'settings.ini' else f.get('Name')
                expected[relative] = Path(f.get('Source')).read_bytes()
            for value in component.iter(ns + 'RegistryValue'):
                value.set('Root', 'HKCU'); value.set('Key', value.get('Key').replace('Software\\WorldOverhaul\\Installer', key))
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
third, _, _ = fixture(normal, '1.0.2', False)
current = None
try:
    # Fresh normal installation, then deliberately edited/unknown files.
    install(first); current = first
    assert all((target / name).read_bytes() == value for name, value in expected.items())
    (target / 'config/launcher/settings.ini').write_text('user settings')
    (target / 'configuration.ini').write_text('user component settings')
    (target / 'navigation.ini').write_text('user navigation')
    (target / 'obsolete/nested').mkdir(parents=True)
    (target / 'obsolete/nested/untracked.dll').write_bytes(b'old component')
    (target / 'state/old.state').write_text('old state')
    install(second); current = second
    assert all((target / name).read_bytes() == value for name, value in expected_clean.items()), 'Clean upgrade did not install the complete matching-version payload'
    assert not (target / 'obsolete').exists() and not (target / 'state/old.state').exists()
    assert all((target / name).is_dir() for name in ('cache', 'dumps', 'logs', 'state'))
    # A subsequent normal release must revert to preserving edited INIs/data.
    (target / 'config/launcher/settings.ini').write_text('keep after clean')
    (target / 'state/new.state').write_text('keep state')
    install(third); current = third
    assert (target / 'config/launcher/settings.ini').read_text() == 'keep after clean'
    assert (target / 'state/new.state').read_text() == 'keep state'
    assert (game / 'unrelated-save.txt').read_text() == 'untouched'
    install(third, ['REMOVE=ALL']); current = None
    # No MSI product is installed now, but user data remains from that uninstall.
    install(second); current = second
    assert all((target / name).read_bytes() == value for name, value in expected_clean.items())
    assert not (target / 'state/new.state').exists(), 'Clean adoption retained old data'
    (target / 'state/after-clean.state').write_text('preserve on uninstall')
    install(second, ['REMOVE=ALL']); current = None
    assert (target / 'state/after-clean.state').read_text() == 'preserve on uninstall', 'Clean MSI uninstall must not recursively clean'
    print('PASS: real isolated MSI fresh install, normal-to-clean upgrade, matching-version payload/default INIs restored, stale files removed, empty folders recreated, next normal upgrade preserves settings/state, clean adoption and non-destructive uninstall.', flush=True)
finally:
    if current:
        install(current, ['REMOVE=ALL'])
    (root / 'evidence.json').write_text(json.dumps({'fixture': str(root), 'upgradeCode': upgrade, 'registryKey': key,
        'normalBuild': str(normal), 'cleanBuild': str(clean)}, indent=2))
    print('Isolated transaction evidence:', root, flush=True)
