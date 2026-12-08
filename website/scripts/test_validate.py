import contextlib
import copy
import io
import json
import tempfile
import unittest
from pathlib import Path

from validate import validate, validate_version, validate_workshop


def component(item_id, *paths):
    return {
        'workshopId': item_id, 'version': '2.1.0',
        'dlls': [{'path': path, 'version': '1.0.0.0', 'sha256': 'a' * 64} for path in paths],
    }


def catalogue():
    core = component('10', 'WorldOverhaulLoader.dll', 'bin-exp/wo_core.dll')
    return {
        'schemaVersion': 5,
        'injector': {'version': '0.1.0', 'downloadUrl': 'https://example.com/launcher.msi'},
        'launcherPackage': {'workshopId': '40', 'version': '0.1.0', 'manifestSha256': 'b' * 64},
        'releaseUrl': 'https://example.com/releases', 'backupBackendUrl': '',
        'branches': {
            'stable': {'components': {'core': core, 'diagnostics': component('11', 'bin/diagnostics.dll')}},
            'beta': {'components': {'core': copy.deepcopy(core), 'diagnostics': component('21', 'bin-exp/diagnostics.dll')}},
        },
    }


class VersionCatalogue(unittest.TestCase):
    def test_only_new_schema_and_two_modular_channels(self):
        self.assertEqual(validate_version(catalogue()), {'10', '11', '21', '40'})
        for value in (1, 2, 3, 4, 6, True, '5', 5.0):
            with self.subTest(schema=value), self.assertRaises(ValueError):
                validate_version({**catalogue(), 'schemaVersion': value})
        for extra in ('loader', 'workshopManager', 'downloadUrl'):
            with self.subTest(extra=extra), self.assertRaises(ValueError):
                validate_version({**catalogue(), extra: ''})
        feed = catalogue()
        del feed['launcherPackage']
        with self.assertRaises(ValueError):
            validate_version(feed)
        feed = catalogue()
        for extra in ('experimental', 'dev', 'nightly'):
            with self.subTest(branch=extra), self.assertRaises(ValueError):
                validate_version({**feed, 'branches': {**feed['branches'], extra: feed['branches']['beta']}})
        for branch in ('stable', 'beta'):
            feed = catalogue()
            del feed['branches'][branch]
            with self.subTest(missing=branch), self.assertRaises(ValueError):
                validate_version(feed)
            feed = catalogue()
            feed['branches'][branch]['injector'] = feed['launcherPackage']
            with self.subTest(extra_injector=branch), self.assertRaises(ValueError):
                validate_version(feed)

    def test_components_are_extensible_and_have_generic_binary_paths(self):
        feed = catalogue()
        components = feed['branches']['stable']['components']
        del components['diagnostics']
        components['new_component'] = component('30', 'bin/new.dll')
        self.assertIn('30', validate_version(feed))
        for name in ('', 'New', '../bad', 'x' * 65):
            components[name] = components.pop('new_component')
            with self.subTest(name=name), self.assertRaises(ValueError):
                validate_version(feed)
            components['new_component'] = components.pop(name)

    def test_only_core_owns_the_loader_and_a_component_binary(self):
        for paths in (('bin/wo_core.dll',), ('WorldOverhaulLoader.dll',)):
            feed = catalogue()
            stable = feed['branches']['stable']['components']
            stable['core'] = component('31', *paths)
            missing_path = 'WorldOverhaulLoader.dll' if len(paths[0].split('/')) == 2 else 'bin/wo_core.dll'
            stable['other'] = component('32', missing_path)
            with self.subTest(paths=paths), self.assertRaises(ValueError):
                validate_version(feed)
        feed = catalogue()
        del feed['branches']['beta']['components']['core']
        with self.assertRaises(ValueError):
            validate_version(feed)

    def test_shared_id_requires_same_component_and_identical_file_metadata(self):
        feed = catalogue()
        core = feed['branches']['beta']['components']['core']
        core['dlls'].reverse()
        core['dlls'][0]['path'] = 'BIN-EXP/WO_CORE.DLL'
        core['published'] = True
        validate_version(feed)
        for target, key, value in (
            ('component', 'version', '2.2.0'), ('component', 'published', False),
            ('dll', 'path', 'bin/wo_core.dll'), ('dll', 'version', '1.0.1.0'), ('dll', 'sha256', 'f' * 64),
        ):
            changed = copy.deepcopy(feed)
            row = changed['branches']['beta']['components']['core']
            (row if target == 'component' else row['dlls'][0])[key] = value
            with self.subTest(key=key), self.assertRaisesRegex(ValueError, 'Shared Workshop ID'):
                validate_version(changed)
        core['dlls'].append({'path': 'bin/extra.dll', 'version': '1.0.0', 'sha256': 'f' * 64})
        with self.assertRaisesRegex(ValueError, 'Shared Workshop ID'):
            validate_version(feed)
        feed = catalogue()
        beta = feed['branches']['beta']['components']
        beta['new_owner'] = copy.deepcopy(feed['branches']['stable']['components']['diagnostics'])
        del beta['diagnostics']
        with self.assertRaisesRegex(ValueError, 'Shared Workshop ID'):
            validate_version(feed)

    def test_each_published_component_requires_real_values(self):
        values = {
            'workshopId': ('', '0', '01', '-1', '18446744073709551616', 12, None),
            'version': ('', 'latest', '1.2', '1.2.3.4', '1.' + '0' * 64 + '.3', False),
            'published': ('false', None, 1),
            'dlls': ([], 'x', None),
        }
        for key, invalid in values.items():
            for value in invalid:
                feed = catalogue()
                feed['branches']['stable']['components']['diagnostics'][key] = value
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    validate_version(feed)
        for key, invalid in {
            'version': ('', 'latest', '1.0', '2147483648.0.0', None),
            'sha256': ('', 'A' * 64, 'z' * 64, 'a' * 63, 'a' * 65, None),
        }.items():
            for value in invalid:
                feed = catalogue()
                feed['branches']['stable']['components']['diagnostics']['dlls'][0][key] = value
                with self.subTest(key=key, value=value), self.assertRaises(ValueError):
                    validate_version(feed)

    def test_unpublished_rows_can_record_only_known_values(self):
        feed = catalogue()
        row = feed['branches']['stable']['components']['diagnostics']
        row.update(published=False, workshopId='', version='')
        validate_version(feed)
        row['dlls'][0].update(version='', sha256='')
        validate_version(feed)
        row['workshopId'] = '18446744073709551615'
        self.assertIn(row['workshopId'], validate_version(feed))
        row['dlls'][0]['sha256'] = 'z' * 64
        with self.assertRaises(ValueError):
            validate_version(feed)
        row['dlls'][0]['sha256'] = ''
        del row['published']
        with self.assertRaises(ValueError):
            validate_version(feed)

    def test_paths_stay_in_the_registry_and_have_one_owner_per_channel(self):
        for path in ('../bad.dll', 'other.dll', '/x.dll', 'include/x.dll', 'bin-exp/../x.dll',
                     'bin/CON.dll', 'bin/sub/x.dll', 'bin/my file.dll', 'bin/x.dll ', 'bin\\x.dll',
                     'bin/WO_CORE.dll', 'BIN-EXP/WO_CORE.DLL', 'worldoverhaulloader.dll',
                     'bin/WorldOverhaulLoader.dll', 'bin-exp/WorkshopManager.dll', 'bin/WorldOverhaul.dll'):
            feed = catalogue()
            feed['branches']['stable']['components']['diagnostics']['dlls'][0]['path'] = path
            with self.subTest(path=path), self.assertRaises(ValueError):
                validate_version(feed)

    def test_shared_launcher_package_complete_or_unavailable(self):
        feed = catalogue()
        empty = dict.fromkeys(('workshopId', 'version', 'manifestSha256'), '')
        self.assertNotIn('40', validate_version({**feed, 'launcherPackage': empty}))
        for field in empty:
            for value in ('', 'x', None):
                bad = {**feed['launcherPackage'], field: value}
                with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                    validate_version({**feed, 'launcherPackage': bad})
        for field, value in (('workshopId', '21'), ('workshopId', '0'), ('version', '1.2.3.4'),
                             ('version', '2147483648.0.0'), ('manifestSha256', 'F' * 64)):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, 'launcherPackage': {**feed['launcherPackage'], field: value}})

    def test_installer_urls_banner_and_bug_endpoint(self):
        feed = catalogue()
        validate_version({**feed, 'injector': {'version': '', 'downloadUrl': ''}, 'releaseUrl': '',
                          'launcherPackage': dict.fromkeys(feed['launcherPackage'], '')})
        validate_version({**feed, 'injector': {'version': '1.2.3', 'downloadUrl': ''}})
        for version, url in (('', 'https://example.com/file'), ('latest', ''), ('1.2.3.4', ''), ('1.2.3', None),
                             ('1.2.3', 'http://example.com/file'), ('1.2.3', 'https://example.com/file#frag')):
            with self.subTest(version=version, url=url), self.assertRaises(ValueError):
                validate_version({**feed, 'injector': {'version': version, 'downloadUrl': url}})
        banner = {'enabled': True, 'img': 'images/banner.png', 'href': 'https://example.com/news', 'height': 160}
        validate_version({**feed, 'banner': banner, 'Bughook': 'https://discord.com/api/webhooks/example'})
        for field, value in (('img', ''), ('img', '../x.png'), ('height', True), ('href', 'http://example.com')):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, 'banner': {**banner, field: value}})
        for field, value in (('releaseUrl', 'http://example.com'), ('Bughook', 42),
                             ('backupBackendUrl', 'https://example.com/?query')):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, field: value})


def workshop_rules():
    return {'schemaVersion': 4, 'requiredWorkshopIds': [{'type': 'content', 'id': '91'}],
            'incompatibleWorkshopIds': ['92']}


class WorkshopRules(unittest.TestCase):
    def test_only_current_content_schema(self):
        rules = workshop_rules()
        validate_workshop(rules, set())
        for field, value in (
            ('schemaVersion', 3), ('schemaVersion', True),
            ('requiredWorkshopIds', [{'type': 'component', 'id': '93', 'version': '1.2.3'}]),
            ('requiredWorkshopIds', [{'id': '91'}]), ('requiredWorkshopIds', ['91']),
            ('requiredWorkshopIds', [{'id': '0', 'type': 'content'}]),
            ('requiredWorkshopIds', rules['requiredWorkshopIds'] * 2),
            ('incompatibleWorkshopIds', ['91']), ('incompatibleWorkshopIds', [92]),
            ('incompatibleWorkshopIds', ['92', '92']), ('incompatibleWorkshopIds', ['01']),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_workshop({**rules, field: value}, set())

    def test_component_and_launcher_ids_are_reserved_even_for_pending_components(self):
        feed = catalogue()
        feed['branches']['beta']['components']['diagnostics']['published'] = False
        runtime_ids = validate_version(feed)
        for item_id in ('10', '11', '21', '40'):
            for rules in ({**workshop_rules(), 'requiredWorkshopIds': [{'type': 'content', 'id': item_id}]},
                          {**workshop_rules(), 'incompatibleWorkshopIds': [item_id]}):
                with self.subTest(id=item_id, rules=rules), self.assertRaises(ValueError):
                    validate_workshop(rules, runtime_ids)


class SiteValidation(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.write('version.json', catalogue())
        self.write('workshop.json', workshop_rules())
        self.write('news.json', {'schemaVersion': 1, 'items': []})
        self.release = {'component': 'dronecam', 'channel': 'beta', 'version': '1.2.3',
                        'releaseUrl': 'https://example.com/release'}
        self.write('updates.json', {'schemaVersion': 1, 'releases': [self.release]})

    def write(self, name, data):
        (self.root / name).write_text(json.dumps(data), encoding='utf-8')

    def test_valid_site_and_cross_feed_ownership(self):
        with contextlib.redirect_stdout(io.StringIO()) as output:
            validate(self.root)
        self.assertIn('1 releases', output.getvalue())
        self.write('workshop.json', {**workshop_rules(), 'incompatibleWorkshopIds': ['40']})
        with self.assertRaises(ValueError):
            validate(self.root)

    def test_single_catalogue_and_unique_keys(self):
        (self.root / 'version.json').write_text('{"schemaVersion":5,"schemaVersion":5}', encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'Duplicate JSON property'):
            validate(self.root)
        (self.root / 'version.json').rename(self.root / 'version-v4.json')
        with self.assertRaises(FileNotFoundError):
            validate(self.root)

    def test_updates_list_current_packages_only_on_stable_and_beta(self):
        for release in ({**self.release, 'channel': 'testers'}, {**self.release, 'channel': 'experimental'},
                        {**self.release, 'component': '../invalid'}):
            self.write('updates.json', {'schemaVersion': 1, 'releases': [release]})
            with self.subTest(release=release), self.assertRaises(ValueError):
                validate(self.root)
        self.write('updates.json', {'schemaVersion': 1, 'releases': [self.release, self.release]})
        with self.assertRaises(ValueError):
            validate(self.root)


if __name__ == '__main__':
    unittest.main()
