import json
from pathlib import Path
import tempfile
import unittest
from prepare_workshop import prepare, digest


class Packaging(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.source = self.root / 'input'
        (self.source / 'config/example').mkdir(parents=True)
        (self.source / 'config/example/definition.ini').write_text('editable')
        (self.source / 'core.dll').write_bytes(b'test payload only')
        (self.source / 'workshopconfig.ini').write_text('$ITEM_ID 42\n$ITEM_NAME "Fixture"\n$ITEM_TYPE WORKSHOP_ITEMTYPE_SCRIPT\n')
        (self.source / 'preview.png').write_bytes(b'\x89PNG\r\n\x1a\nfixture')
        self.recipe = {'schemaVersion': 1, 'workshopId': '42', 'version': '1.0.0', 'workshopConfig': 'workshopconfig.ini',
                       'previewImage': 'preview.png', 'operations': [
                           {'operation': 'copy-only', 'source': 'config/example', 'destination': 'config/example'},
                           {'operation': 'update', 'source': 'core.dll', 'destination': 'bin/core.dll'},
                           {'operation': 'remove', 'destination': 'vfx/obsolete'}]}
        self.recipe_path = self.root / 'recipe.json'
        self.output = self.root / 'output'

    def run_recipe(self):
        self.recipe_path.write_text(json.dumps(self.recipe))
        return prepare(self.recipe_path, self.source, self.output)

    def test_package_and_hashes(self):
        manifest_path = self.run_recipe()
        self.assertEqual(manifest_path, self.output / 'manifest.json')
        manifest = json.loads(manifest_path.read_text(encoding='utf-8'))
        self.assertEqual((manifest['schemaVersion'], manifest['workshopId'], manifest['version']), (1, '42', '1.0.0'))
        definitions, binary, removal = manifest['operations']
        entry, = definitions['files']
        packaged_definition = self.output / definitions['source'] / entry['path']
        self.assertEqual(packaged_definition.read_text(), 'editable')
        self.assertEqual(entry['sha256'], digest(packaged_definition))
        packaged_binary = self.output / binary['source']
        self.assertEqual(packaged_binary.read_bytes(), (self.source / 'core.dll').read_bytes())
        self.assertEqual(binary['sha256'], digest(packaged_binary))
        self.assertEqual(removal, self.recipe['operations'][2])
        for packaged, original in [('workshopconfig.ini', 'workshopconfig.ini'), ('previewimage.png', 'preview.png')]:
            self.assertEqual((self.output / packaged).read_bytes(), (self.source / original).read_bytes())
        with self.assertRaises(ValueError):
            self.run_recipe()
        self.assertTrue((self.output / 'manifest.json').exists())

    def test_reject_before_output(self):
        for path in ['../escape', 'bin/CON.dll', 'C:/escape', 'config/../../escape']:
            with self.subTest(path=path):
                self.recipe['operations'][1]['destination'] = path
                with self.assertRaises(ValueError):
                    self.run_recipe()
                self.assertFalse(self.output.exists())

    def test_local_registry_is_reserved(self):
        for action in ['copy-only', 'update', 'copy', 'remove', 'remove-dir', 'create-dir']:
            for path in ['wo_packages.ini', 'WO_PACKAGES.INI', 'wo_packages.ini/child']:
                with self.subTest(action=action, path=path):
                    operation = {'operation': action, 'destination': path}
                    if action in ('copy-only', 'update', 'copy'):
                        operation['source'] = 'config/example/definition.ini'
                    self.recipe['operations'] = [operation]
                    with self.assertRaisesRegex(ValueError, 'manages wo_packages.ini locally'):
                        self.run_recipe()
                    self.assertFalse(self.output.exists())

    def test_exact_road_state_update_only(self):
        from prepare_workshop import destination
        path = 'state/infrastructure/roads/type_ids.state'
        (self.source / 'type_ids.state').write_text('authored IDs')
        self.recipe['operations'] = [{'operation': 'update', 'source': 'type_ids.state', 'destination': path}]
        self.run_recipe()
        op = json.loads((self.output / 'manifest.json').read_text())['operations'][0]
        self.assertEqual(op['destination'], path)
        self.assertEqual(op['operation'], 'update')
        self.assertEqual((self.output / op['source']).read_text(), 'authored IDs')
        for candidate in ['state', 'state/infrastructure/roads', path + '/child', 'state/infrastructure/roads/other.state']:
            destination(candidate, 'update')
        for action in ['remove', 'copy-only']:
            destination(path, action)

    def test_road_state_release_update_overrides_state_exclusion(self):
        path = 'state/infrastructure/roads/type_ids.state'
        (self.source / 'type_ids.state').write_text('authored IDs')
        recipe = {'schemaVersion': 1, 'workshopId': '42', 'version': '1.0.0',
                  'excludes': ['**/*.state'], 'operations': [
                      {'operation': 'update', 'source': 'type_ids.state', 'destination': path}]}
        self.recipe_path.write_text(json.dumps(recipe))
        prepare(self.recipe_path, self.source, self.output, release_layout=True)
        self.assertEqual((self.output / path).read_text(), 'authored IDs')
        recipe['operations'][0]['source'] = 'config/example'
        self.recipe_path.write_text(json.dumps(recipe))
        prepare(self.recipe_path, self.source, self.root / 'other-output', release_layout=True)

    def test_directory_reset_pair(self):
        for target in ['config/infrastructure/roads', 'config/infrastructure/road_bridges', 'vfx/infrastructure', 'src', 'logs', 'state/infrastructure', 'config/other']:
            with self.subTest(target=target):
                self.output = self.root / target.replace('/', '_')
                self.recipe['operations'] = [
                    {'operation': 'remove', 'destination': target},
                    {'operation': 'copy-only', 'source': 'config/example', 'destination': target}]
                self.run_recipe()
                ops = json.loads((self.output / 'manifest.json').read_text())['operations']
                self.assertEqual([op['operation'] for op in ops], ['remove', 'copy-only'])
        for operations in [list(reversed(self.recipe['operations'])),
                           self.recipe['operations'] + [self.recipe['operations'][1]]]:
            self.output = self.root / 'invalid-reset'
            self.recipe['operations'] = operations
            with self.assertRaises(ValueError): self.run_recipe()

    def test_remove_dir_then_repopulate_cache(self):
        for recreate in (False, True):
            with self.subTest(recreate=recreate):
                self.output = self.root / f'cache-{recreate}'
                operations = [{'operation': 'remove-dir', 'destination': 'cache'}]
                if recreate:
                    operations.append({'operation': 'create-dir', 'destination': 'CACHE'})
                operations += [{'operation': 'copy', 'source': 'core.dll', 'destination': 'cache/bin/core.dll'},
                               {'operation': 'update', 'source': 'config/example', 'destination': 'cache/config'}]
                self.recipe['operations'] = operations
                manifest = json.loads(self.run_recipe().read_text(encoding='utf-8'))
                published = manifest['operations']
                self.assertEqual(published[:-2], operations[:-2])
                self.assertEqual(published[-2]['operation'], 'copy')
                self.assertEqual(published[-2]['sha256'], digest(self.output / published[-2]['source']))
                self.assertEqual(published[-1]['files'][0]['path'], 'definition.ini')

    def test_reject_unrelated_overlaps_and_directory_sources(self):
        create = {'operation': 'create-dir', 'destination': 'cache'}
        remove = {'operation': 'remove-dir', 'destination': 'cache'}
        copy = {'operation': 'copy', 'source': 'core.dll', 'destination': 'cache/core.dll'}
        for operations in ([create, dict(copy, destination='cache')], [copy, remove],
                           [remove, dict(copy, destination='cache')], [remove, create, copy, copy],
                           [dict(remove, source='config/example')], [dict(create, source='config/example')]):
            with self.subTest(operations=operations):
                self.recipe['operations'] = operations
                with self.assertRaises(ValueError):
                    self.run_recipe()
                self.assertFalse(self.output.exists())

    def test_updater_paths_and_destructive_ancestors_are_reserved(self):
        for path in ['.migrated', 'launcher-baseline.json', 'worldoverhaul_updater.exe', 'bin/WorldOverhaul_Updater.exe',
                     'STATE/gui_injector/Injector-Update-Receipt.JSON', 'state', 'state/gui_injector']:
            with self.subTest(path=path):
                self.recipe['operations'] = [{'operation': 'remove-dir', 'destination': path}]
                with self.assertRaisesRegex(ValueError, 'The updater manages'):
                    self.run_recipe()
                self.assertFalse(self.output.exists())
        self.recipe['operations'] = [{'operation': 'copy', 'source': 'core.dll', 'destination': 'state/gui_injector'}]
        with self.assertRaisesRegex(ValueError, 'The updater manages'):
            self.run_recipe()

    def test_config_update_rules(self):
        self.recipe['operations'] = [
            {'operation': 'update', 'source': 'config/example/definition.ini', 'destination': 'config/infrastructure/settings.ini'},
            {'operation': 'update', 'source': 'config/example', 'destination': 'config/gui'}]
        self.run_recipe()
        manifest = json.loads((self.output / 'manifest.json').read_text())
        self.assertEqual([op['operation'] for op in manifest['operations']], ['update', 'update'])
        from prepare_workshop import destination
        for action in ['copy-only', 'update', 'remove']:
            destination('configuration.ini', action)
            destination('bin/WorkshopManager.dll', action)
        destination('bin', 'remove')
        destination('config/gui', 'remove')

    def test_wrong_id_and_missing_source(self):
        self.recipe['workshopId'] = '43'
        with self.assertRaises(ValueError):
            self.run_recipe()
        self.recipe['workshopId'] = '42'
        self.recipe['operations'][1]['source'] = 'missing.dll'
        with self.assertRaises(ValueError):
            self.run_recipe()
        self.assertFalse(self.output.exists())

    def test_state_inside_directory(self):
        (self.source / 'config/example/generated.state').write_text('runtime')
        self.run_recipe()
        self.assertTrue(self.output.exists())


if __name__ == '__main__':
    unittest.main()
