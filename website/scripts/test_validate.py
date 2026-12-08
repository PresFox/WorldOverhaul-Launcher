import contextlib
import copy
import io
import json
import tempfile
import unittest
from pathlib import Path

from validate import validate, validate_version


def component(item_id, *paths):
    return {
        'workshopId': item_id, 'version': '2.1.0',
        'dlls': [{'path': path, 'version': '1.0.0.0', 'sha256': 'a' * 64} for path in paths],
    }


def catalogue():
    core = component('10', 'WorldOverhaulLoader.dll', 'bin-exp/wo_core.dll')
    return {
        'schemaVersion': 5,
        'launcherPackage': {'workshopId': '40', 'version': '0.1.0', 'manifestSha256': 'b' * 64},
        'backupBackendUrl': '',
        'requiredWorkshopIds': [{'type': 'content', 'id': '91'}],
        'incompatibleWorkshopIds': ['92'],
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
        for field in ('launcherPackage', 'requiredWorkshopIds', 'incompatibleWorkshopIds'):
            feed = catalogue()
            del feed[field]
            with self.subTest(missing=field), self.assertRaises(ValueError):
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

    def test_catalogue_rejects_installer_metadata(self):
        feed = catalogue()
        for field, value in (('injector', {'version': '', 'downloadUrl': ''}),
                             ('injector', {'version': '1.2.3', 'downloadUrl': 'https://example.com/launcher.msi'}),
                             ('releaseUrl', ''), ('releaseUrl', 'https://example.com/releases')):
            with self.subTest(field=field, value=value), self.assertRaisesRegex(ValueError, 'Invalid version.json fields'):
                validate_version({**feed, field: value})

    def test_catalogue_rejects_tag_and_announcement_fields(self):
        release = {'component': 'dronecam', 'channel': 'beta', 'version': '1.2.3', 'releaseUrl': 'https://example.com'}
        for field, value in (('bugReportTags', {}), ('bugReportTags', {'crash': '1'}),
                             ('releases', []), ('releases', [release])):
            with self.subTest(field=field, value=value), self.assertRaisesRegex(ValueError, 'Invalid version.json fields'):
                validate_version({**catalogue(), field: value})

    def test_banner_backup_and_bug_endpoint(self):
        feed = catalogue()
        banner = {'enabled': True, 'img': 'images/banner.png', 'href': 'https://example.com/news', 'height': 160}
        validate_version({**feed, 'banner': banner, 'Bughook': 'https://discord.com/api/webhooks/example'})
        for field, value in (('img', ''), ('img', '../x.png'), ('height', True), ('href', 'http://example.com')):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, 'banner': {**banner, field: value}})
        for field, value in (('Bughook', 42), ('backupBackendUrl', 'https://example.com/?query')):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, field: value})


class WorkshopRules(unittest.TestCase):
    def test_shared_content_requirements_and_exclusions(self):
        feed = catalogue()
        for field, value in (
            ('requiredWorkshopIds', {}), ('incompatibleWorkshopIds', None),
            ('requiredWorkshopIds', [{'type': 'component', 'id': '93', 'version': '1.2.3'}]),
            ('requiredWorkshopIds', [{'id': '91'}]), ('requiredWorkshopIds', ['91']),
            ('requiredWorkshopIds', [{'id': '0', 'type': 'content'}]),
            ('requiredWorkshopIds', feed['requiredWorkshopIds'] * 2),
            ('incompatibleWorkshopIds', ['91']), ('incompatibleWorkshopIds', [92]),
            ('incompatibleWorkshopIds', ['92', '92']), ('incompatibleWorkshopIds', ['01']),
        ):
            with self.subTest(field=field, value=value), self.assertRaises(ValueError):
                validate_version({**feed, field: value})

    def test_component_and_launcher_ids_are_reserved_even_for_pending_components(self):
        feed = catalogue()
        feed['branches']['beta']['components']['diagnostics']['published'] = False
        for item_id in ('10', '11', '21', '40'):
            for field, value in (('requiredWorkshopIds', [{'type': 'content', 'id': item_id}]),
                                 ('incompatibleWorkshopIds', [item_id])):
                with self.subTest(id=item_id, field=field), self.assertRaises(ValueError):
                    validate_version({**feed, field: value})


class SiteValidation(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.announcement = {'id': 'dronecam-beta-123', 'title': 'Dronecam 1.2.3 is available in Beta',
                             'publishedAt': '2026-12-08T12:00:00Z', 'summary': 'This update adds a camera route.',
                             'articleUrl': 'https://example.com/news/dronecam'}
        self.write('news.json', {'schemaVersion': 1, 'items': [self.announcement]})
        self.feed = catalogue()
        self.write('version.json', self.feed)

    def write(self, name, data):
        (self.root / name).write_text(json.dumps(data), encoding='utf-8')

    def check_news(self, items):
        self.write('news.json', {'schemaVersion': 1, 'items': items})
        with contextlib.redirect_stdout(io.StringIO()):
            validate(self.root)

    def test_news_item_count(self):
        items = [{**self.announcement, 'id': str(i)} for i in range(100)]
        self.check_news([])
        self.check_news(items)
        with self.assertRaisesRegex(ValueError, '100 items'):
            self.check_news([*items, {**self.announcement, 'id': '100'}])

    def test_news_text_limits_are_measured_in_utf16_units(self):
        for field, limit in (('id', 120), ('title', 200), ('summary', 20000)):
            boundary = 'x' * (limit - 2) + '\U0001f680'
            with self.subTest(field=field):
                self.check_news([{**self.announcement, field: boundary}])
            for value in (boundary + 'x', 'embedded\0null', ' \t'):
                with self.subTest(field=field, value_length=len(value)), self.assertRaises(ValueError):
                    self.check_news([{**self.announcement, field: value}])

    def test_news_timestamps(self):
        for stamp in ('2024-02-29T23:59:59Z', '2026-01-01T00:00:00.1-14:00',
                      '2026-12-31T23:59:59.1234567+14:00', '0001-01-01T00:00:00Z'):
            with self.subTest(stamp=stamp):
                self.check_news([{**self.announcement, 'publishedAt': stamp}])
        for stamp in ('2026-02-29T12:00:00Z', '2026-12-08 12:00:00Z', '20261208T120000Z',
                      '2026-12-08T12:00Z', '2026-12-08T12:00:00', '2026-12-08T12:00:00.12345678Z',
                      '2026-12-08T12:00:00,1Z', '2026-12-08T12:00:00z', '2026-12-08T12:00:00+1460',
                      '2026-12-08T12:00:00+12:60', '2026-12-08T12:00:00-14:01',
                      '2026-12-08T24:00:00Z', '2016-12-31T23:59:60Z',
                      '0001-01-01T00:00:00+00:01', '9999-12-31T23:59:59-00:01'):
            with self.subTest(stamp=stamp), self.assertRaises(ValueError):
                self.check_news([{**self.announcement, 'publishedAt': stamp}])

    def test_news_link_boundaries(self):
        prefix = 'https://example.com/'
        boundary = prefix + 'a' * (2048 - len(prefix) - 2) + '\U0001f680'
        for field in ('articleUrl', 'imageUrl'):
            self.check_news([{**self.announcement, field: boundary}])
            for url in (boundary + 'a', '', 'http://example.com', prefix + '#', prefix + '"',
                        prefix + '\\path', prefix + 'a\x7fb', prefix + 'a\x80b', 'https://me@example.com'):
                with self.subTest(field=field, url=url[:40]), self.assertRaises(ValueError):
                    self.check_news([{**self.announcement, field: url}])

    def test_valid_site_and_catalogue_ownership(self):
        with contextlib.redirect_stdout(io.StringIO()) as output:
            validate(self.root)
        self.assertIn('1 news items', output.getvalue())
        self.write('version.json', {**self.feed, 'incompatibleWorkshopIds': ['40']})
        with self.assertRaises(ValueError):
            validate(self.root)

    def test_single_catalogue_and_unique_keys(self):
        duplicates = json.dumps(self.feed).replace('"schemaVersion": 5', '"schemaVersion": 5, "schemaVersion": 5')
        (self.root / 'version.json').write_text(duplicates, encoding='utf-8')
        with self.assertRaisesRegex(ValueError, 'Duplicate JSON property'):
            validate(self.root)
        (self.root / 'version.json').unlink()
        with self.assertRaises(FileNotFoundError):
            validate(self.root)

    def test_standalone_feeds_are_rejected(self):
        for name in ('workshop.json', 'updates.json', 'bug-report-tags.json', 'version-v4.json'):
            self.write(name, {})
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, 'Unexpected standalone'):
                validate(self.root)
            (self.root / name).unlink()

    def test_announcements_use_the_news_item_schema(self):
        for extra in ('channel', 'component', 'version', 'releaseUrl'):
            self.write('news.json', {'schemaVersion': 1, 'items': [{**self.announcement, extra: 'extra'}]})
            with self.subTest(extra=extra), self.assertRaisesRegex(ValueError, 'Invalid news fields'):
                validate(self.root)


if __name__ == '__main__':
    unittest.main()
