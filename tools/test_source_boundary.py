import tempfile
import json
from pathlib import Path
import unittest

from audit_source_boundary import audit_reads, audit_sources, audit_managed_items, inside


class SourceBoundaryTests(unittest.TestCase):
    def test_source_includes_and_build_references(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / 'launcher'
            root.mkdir()
            (root / 'ok.h').write_text('#pragma once\n')
            (root / 'main.cpp').write_text('#include "ok.h"\n')
            self.assertEqual([], audit_sources(root)[1])
            (root / 'main.cpp').write_text('#include "../../src_experimental/main/core/json.cpp"\n')
            self.assertEqual(2, len(audit_sources(root)[1]))
            (root / 'main.cpp').write_text('#include "ok.h"\n')
            (root / 'CMakeLists.txt').write_text('add_library(bad ../../src/core/json.cpp)\n')
            self.assertTrue(any('Foreign build input' in e for e in audit_sources(root)[1]))

    def test_actual_read_records_reject_sibling_source(self):
        with tempfile.TemporaryDirectory() as directory:
            base = Path(directory)
            root, build, foreign = (base / n for n in ('launcher', 'build', 'other'))
            for path in (root, build, foreign):
                path.mkdir()
            local = root / 'main.cpp'
            local.write_text('')
            outside = foreign / 'secret.h'
            outside.write_text('')
            log = build / 'CL.read.1.tlog'
            log.write_text(f'^{local}\n{outside}\n', encoding='utf-16')
            evidence, errors = audit_reads([build], [root, build])
            self.assertEqual(2, evidence['sourceReads'])
            self.assertEqual(1, len(errors))
            self.assertIn(str(outside), errors[0])
            log.write_text(f'^{local}\n{local}\n', encoding='utf-16')
            self.assertEqual([], audit_reads([build], [root, build])[1])

    def test_missing_evidence_is_not_a_pass(self):
        with tempfile.TemporaryDirectory() as directory:
            self.assertTrue(audit_reads([Path(directory)], [Path(directory)])[1])

    def test_managed_items_reject_foreign_project(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory) / 'launcher'
            root.mkdir()
            export = Path(directory) / 'items.json'
            export.write_text(json.dumps({'Items': {
                'Compile': [{'FullPath': str(root / 'main.cs')}],
                'ProjectReference': [{'FullPath': str(Path(directory) / 'other.csproj')}]
            }}))
            count, errors = audit_managed_items([export], [root])
            self.assertEqual(2, count)
            self.assertEqual(1, len(errors))
            self.assertIn('ProjectReference', errors[0])

    def test_prefix_is_not_containment(self):
        self.assertFalse(inside(Path('launcher-other/a.h'), Path('launcher')))


if __name__ == '__main__':
    unittest.main()
