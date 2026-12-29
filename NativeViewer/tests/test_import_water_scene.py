"""Verify scene axes, saved water and safe output without game data."""
from pathlib import Path
import struct
import sys
import tempfile
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import import_water_scene as importer
from map_water import MapWater
from scene_editor_document import SceneDocument


class ImportWaterSceneTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.game = self.root / "game"
        self.game.mkdir()
        self.target = self.root / "river"
        # A window against the positive edges of a tiny map.
        side = 260
        size = patch.object(importer, "SIDE", side)
        size.start()
        self.addCleanup(size.stop)
        z, x = np.indices((side, side), dtype=np.float32)
        ground = z * .25 + x * .125
        zero = np.zeros_like(ground)
        self.data = MapWater("sample", ground, zero.copy(), zero.copy(), zero.copy(),
                             zero.astype(bool), np.full_like(zero, np.nan), zero.copy())
        self.data.depth[4:, 4:] = 2
        self.data.east[4:, 4:] = -1.75
        self.data.south[4:, 4:] = .75
        self.data.outside[259, 259] = True
        self.data.culvert[43, 107] = -4
        self.data.source[43, 107] = 15

    def test_alignment_and_editor_round_trip(self):
        origin = importer.river_window(self.data)
        self.assertEqual(origin, (4, 4))
        xml = importer.export_window(self.game, self.data, origin, self.target)
        doc = SceneDocument(self.game)
        doc.load(xml)
        self.assertEqual(doc.size, 2500)
        self.assertEqual(float(doc.world.get("waterLevel")), 0)
        self.assertAlmostEqual(doc.height_at(-1250, -1250), self.data.ground[4, 4], delta=.001)
        self.assertAlmostEqual(doc.height_at(1250, 1250), self.data.ground[-1, -1], delta=.001)
        self.assertAlmostEqual(doc.height_at(-25 * importer.CELL_METRES, -89 * importer.CELL_METRES),
                               self.data.ground[43, 107], delta=.001)
        self.assertEqual(doc.root.find("flowingWater").get("initial"), "river.water")
        raw = xml.with_suffix(".water").read_bytes()
        self.assertEqual(len(raw), 12 + 256**2 * 24)
        self.assertEqual(struct.unpack_from("<8sI", raw), (b"WOFLOW01", 256))
        self.assertEqual(struct.unpack_from("<4fIf", raw, 12 + (39 * 256 + 103) * 24),
                         (2., -1.75, .75, 6., 2, 15.))
        self.assertEqual(struct.unpack_from("<4fIf", raw, len(raw) - 24)[4], 1)

    def test_mountains_shift_both_beds(self):
        self.data.ground += 540
        self.data.culvert += 540
        xml = importer.export_window(self.game, self.data, (4, 4), self.target)
        doc = SceneDocument(self.game)
        doc.load(xml)
        shift = float(doc.world.get("waterLevel"))
        self.assertLess(shift, 0)
        self.assertAlmostEqual(doc.height_at(-1250, -1250), 541.5 + shift, delta=.002)
        raw = xml.with_suffix(".water").read_bytes()
        self.assertEqual(struct.unpack_from("<4fIf", raw, 12 + (39 * 256 + 103) * 24)[3], 546 + shift)

    def test_bounds_and_output_protection(self):
        for origin in [(-1, 0), (0, 5)]:
            with self.assertRaises(ValueError):
                importer.export_window(self.game, self.data, origin, self.target)
        with self.assertRaises(ValueError):
            importer.export_window(self.game, self.data, (0, 0), self.game / "map")
        self.assertFalse(self.target.exists())
        self.target.mkdir()
        with self.assertRaises(FileExistsError):
            importer.export_window(self.game, self.data, (0, 0), self.target)
        self.assertFalse(list(self.target.iterdir()))
        self.assertFalse(list(self.game.iterdir()))
