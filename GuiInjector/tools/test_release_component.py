import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

from prepare_workshop import digest
from release_component import read_settings, run, prune_previous_packages


class ReleasePackaging(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.release = self.root / 'release'
        self.release.mkdir()
        self.build = self.root / 'build'
        (self.build / 'bin/Release').mkdir(parents=True)
        (self.build / 'bin/Release/WorldOverhaul.dll').write_bytes(b'release fixture')
        (self.build / 'bin/Release/WorldOverhaul.pdb').write_bytes(b'private symbols')
        (self.root / 'defs').mkdir()
        (self.root / 'defs/a.ini').write_text('editable')
        (self.root / 'defs/a.ini.bak').write_text('backup')
        (self.root / 'defs/session.state').write_text('generated')
        (self.root / 'defs/private.pdb').write_bytes(b'private symbols')
        self.ini = self.release / 'releaser.ini'
        self.ini.write_text('$SOURCE_ROOT ..\n$BUILD_DIRECTORY build\n$OUTPUT component/infrastructure\n'
                            '$VERSION 0.1.0\n$WORKSHOP_ID 0\n$COPY_ONLY defs config/example\n'
                            '$WORKSHOP_OWNER_ID 46586125\n$WORKSHOP_NAME "Infrastructure fixture"\n'
                            '$WORKSHOP_DESCRIPTION "Component package"\n$WORKSHOP_TYPE WORKSHOP_ITEMTYPE_SCRIPT\n'
                            '$WORKSHOP_VISIBILITY 0\n'
                            '$EXCLUDE **/*.bak\n$EXCLUDE **/*.state\n$EXCLUDE **/*.pdb\n')

    def test_prebuilt_layout_without_source_or_cmake_cache_and_repeat(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')) as build:
            output = run(self.ini, prebuilt=True)
            build.assert_not_called()
            self.assertFalse((self.build / 'CMakeCache.txt').exists())
            manifest = json.loads((output / 'manifest.json').read_text())
            self.assertEqual(manifest['workshopId'], '0')
            self.assertEqual(manifest['operations'][0]['source'], 'bin/WorldOverhaul.dll')
            self.assertEqual(manifest['operations'][0]['sha256'], digest(output / 'bin/WorldOverhaul.dll'))
            self.assertEqual([x['path'] for x in manifest['operations'][1]['files']], ['a.ini'])
            self.assertFalse((output / 'config/example/session.state').exists())
            self.assertFalse((output / 'config/example/a.ini.bak').exists())
            self.assertFalse(list(output.rglob('*.pdb')))
            self.assertNotIn('.pdb', json.dumps(manifest))
            self.assertEqual((self.build / 'bin/Release/WorldOverhaul.pdb').read_bytes(), b'private symbols')
            metadata = (output / 'workshopconfig.ini').read_text()
            self.assertIn('$ITEM_ID 0\n', metadata)
            self.assertIn('$OWNER_ID 46586125\n', metadata)
            self.assertIn('$ITEM_NAME "Infrastructure fixture"\n', metadata)
            self.assertIn('$ITEM_DESC "Component package"\n', metadata)
            self.assertFalse(any(op['destination'] == 'workshopconfig.ini' for op in manifest['operations']))
            (output / 'previous-local.txt').write_text('obsolete generated package')
            self.ini.write_text(self.ini.read_text().replace('$WORKSHOP_ID 0\n', '$WORKSHOP_ID 3799262663\n'))
            run(self.ini, prebuilt=True)
            self.assertIn('$ITEM_ID 3799262663\n', (output / 'workshopconfig.ini').read_text())
            self.assertEqual(json.loads((output / 'manifest.json').read_text())['workshopId'], '3799262663')
            self.assertFalse(list(output.parent.glob('infrastructure.previous-*')))
            self.assertFalse((output / 'previous-local.txt').exists())

    def test_failed_promotion_restores_previous_package(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')):
            output = run(self.ini, prebuilt=True)
            before = (output / 'manifest.json').read_bytes()
            (output / 'rollback-proof.txt').write_text('old package')
            rename = Path.rename

            def denied(path, target):
                if path.name.startswith('.infrastructure-pending-') and Path(target) == output:
                    raise PermissionError('locked promotion')
                return rename(path, target)

            with patch.object(Path, 'rename', denied), self.assertRaises(PermissionError):
                run(self.ini, prebuilt=True)
            self.assertEqual((output / 'manifest.json').read_bytes(), before)
            self.assertEqual((output / 'rollback-proof.txt').read_text(), 'old package')

    def test_cleanup_skips_unowned_folders_and_retries_locked_backup(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')):
            output = run(self.ini, prebuilt=True)
        backup = output.with_name('infrastructure.previous-' + 'a' * 32)
        backup.mkdir()
        (backup / 'manifest.json').write_bytes((output / 'manifest.json').read_bytes())
        (backup / 'payload').mkdir()
        (backup / 'payload/data').write_text('obsolete')
        unrelated = output.with_name('infrastructure.previous-manual')
        unrelated.mkdir()
        (unrelated / 'data').write_text('keep')
        unmarked = output.with_name('infrastructure.previous-' + 'b' * 32)
        unmarked.mkdir()
        (unmarked / 'data').write_text('keep')
        logs = []
        with patch('release_component.shutil.rmtree', side_effect=PermissionError('locked')):
            self.assertEqual(prune_previous_packages(output, logs.append), [])
        self.assertTrue((backup / 'manifest.json').is_file())
        self.assertEqual(prune_previous_packages(output, logs.append), [backup])
        self.assertTrue(output.is_dir())
        self.assertTrue((unrelated / 'data').is_file())
        self.assertTrue((unmarked / 'data').is_file())

    def test_backup_with_link_is_not_deleted(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')):
            output = run(self.ini, prebuilt=True)
        backup = output.with_name('infrastructure.previous-' + 'a' * 32)
        backup.mkdir()
        (backup / 'manifest.json').write_bytes((output / 'manifest.json').read_bytes())
        outside = self.root / 'keep.txt'
        outside.write_text('keep')
        try:
            (backup / 'linked.txt').symlink_to(outside)
        except OSError:
            self.skipTest('File symlink creation is unavailable')
        self.assertEqual(prune_previous_packages(output, lambda _: None), [])
        self.assertTrue(backup.is_dir())
        self.assertEqual(outside.read_text(), 'keep')

    def test_preview_in_output_survives_repackaging(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')) as build:
            output = run(self.ini, prebuilt=True)
            image = b'\x89PNG\r\n\x1a\nfixture image'
            (output / 'previewimage.png').write_bytes(image)
            self.ini.write_text(self.ini.read_text() +
                '$PREVIEW_IMAGE release/component/infrastructure/previewimage.png\n')
            run(self.ini, prebuilt=True)
            self.assertEqual((output / 'previewimage.png').read_bytes(), image)
            manifest = json.loads((output / 'manifest.json').read_text())
            self.assertFalse(any(op['destination'] == 'previewimage.png' for op in manifest['operations']))
            before = (output / 'manifest.json').read_bytes()
            (output / 'previewimage.png').write_bytes(b'not PNG')
            build.reset_mock()
            with self.assertRaises(ValueError):
                run(self.ini, prebuilt=True)
            build.assert_not_called()
            self.assertEqual((output / 'manifest.json').read_bytes(), before)

    def test_missing_prebuilt_dll_preserves_output(self):
        output = run(self.ini, prebuilt=True)
        before = {path.relative_to(output): path.read_bytes() for path in output.rglob('*') if path.is_file()}
        (self.build / 'bin/Release/WorldOverhaul.dll').unlink()
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')) as process:
            with self.assertRaisesRegex(ValueError, 'Missing or empty prebuilt component DLL'):
                run(self.ini, prebuilt=True)
            process.assert_not_called()
        self.assertEqual({path.relative_to(output): path.read_bytes() for path in output.rglob('*') if path.is_file()}, before)
        self.assertFalse(list(output.parent.glob('.infrastructure-pending-*')))

    def test_empty_prebuilt_dll_is_rejected_before_output(self):
        (self.build / 'bin/Release/WorldOverhaul.dll').write_bytes(b'')
        with self.assertRaisesRegex(ValueError, 'Missing or empty prebuilt component DLL'):
            run(self.ini, prebuilt=True)
        self.assertFalse((self.release / 'component').exists())

    def test_prebuilt_opt_in_is_required(self):
        with self.assertRaisesRegex(ValueError, 'explicit opt-in'):
            run(self.ini)
        self.assertFalse((self.release / 'component').exists())

    def test_branch_and_version_do_not_modify_prebuilt_binary(self):
        binary = self.build / 'bin/Release/WorldOverhaul.dll'
        before = binary.read_bytes()
        self.ini.write_text(self.ini.read_text().replace('$VERSION 0.1.0', '$VERSION 1.2.3'))
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')) as process:
            output = run(self.ini, 'beta', prebuilt=True)
            process.assert_not_called()
        self.assertEqual(binary.read_bytes(), before)
        self.assertEqual((output / 'bin/WorldOverhaul.dll').read_bytes(), before)
        self.assertEqual(json.loads((output / 'manifest.json').read_text())['version'], '1.2.3')
        with self.assertRaisesRegex(ValueError, 'stable or beta'):
            run(self.ini, 'unknown', prebuilt=True)

    def test_invalid_config_and_overlap(self):
        original = self.ini.read_text()
        for suffix in ['$VERSION 2\n', '$UNKNOWN 1\n', '$UPDATE release component\n', '$REMOVE_DIR cache extra\n']:
            self.ini.write_text(original + suffix)
            with self.assertRaises(ValueError):
                read_settings(self.ini)
        self.ini.write_text(original.replace('component/infrastructure', '../escape'))
        with self.assertRaises(ValueError):
            read_settings(self.ini)

    def test_directory_reset_and_copy_tokens(self):
        self.ini.write_text(self.ini.read_text() + '$REMOVE_DIR cache/data\n$CREATE_DIR cache/data\n'
                            '$COPY defs/a.ini cache/data/default.ini\n$COPY defs/a.ini configuration.ini\n')
        output = run(self.ini, prebuilt=True)
        ops = json.loads((output / 'manifest.json').read_text())['operations']
        self.assertEqual([op['operation'] for op in ops[-4:]], ['remove-dir', 'create-dir', 'copy', 'copy'])
        self.assertEqual(ops[-2]['sha256'], digest(output / 'cache/data/default.ini'))
        self.assertEqual(ops[-1]['sha256'], digest(output / 'configuration.ini'))

    def test_invalid_metadata_rejected_before_packaging(self):
        original = self.ini.read_text()
        for old, new in [('$WORKSHOP_OWNER_ID 46586125', '$WORKSHOP_OWNER_ID -1'),
                         ('WORKSHOP_ITEMTYPE_SCRIPT', 'WORKSHOP_ITEMTYPE_COMPONENT'),
                         ('$WORKSHOP_VISIBILITY 0', '$WORKSHOP_VISIBILITY 9'),
                         ('"Infrastructure fixture"', '""'),
                         ('"Component package"', "'Text with \"quotes\"'")]:
            with self.subTest(new=new), patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')) as build:
                self.ini.write_text(original.replace(old, new))
                with self.assertRaises(ValueError):
                    run(self.ini, prebuilt=True)
                build.assert_not_called()
        for reserved in ('manifest.json', 'workshopconfig.ini', 'previewimage.png'):
            self.ini.write_text(original + f'$UPDATE defs {reserved}\n')
            with self.assertRaises(ValueError):
                read_settings(self.ini)

    def test_conflicts_and_missing_files_do_not_replace(self):
        with patch('subprocess.Popen', side_effect=AssertionError('Packaging must not launch a process')):
            output = run(self.ini, prebuilt=True)
            before = (output / 'manifest.json').read_bytes()
            self.ini.write_text(self.ini.read_text() + '$UPDATE defs bin/WorldOverhaul.dll\n')
            with self.assertRaises(ValueError):
                run(self.ini, prebuilt=True)
            self.assertEqual((output / 'manifest.json').read_bytes(), before)

    def test_release_cannot_supply_the_local_registry(self):
        output = run(self.ini, prebuilt=True)
        original_recipe = self.ini.read_text()
        before = (output / 'manifest.json').read_bytes()
        (self.root / 'wo_packages.ini').write_text('[component.core]\nenabled=1\n')
        self.ini.write_text(original_recipe + '$UPDATE wo_packages.ini wo_packages.ini\n')
        with self.assertRaisesRegex(ValueError, 'manages wo_packages.ini locally'):
            run(self.ini, prebuilt=True)
        self.assertEqual((output / 'manifest.json').read_bytes(), before)
        self.assertFalse((output / 'wo_packages.ini').exists())


if __name__ == '__main__':
    unittest.main()
