"""Tree placement in world space, independently of zoom and mouse event frequency."""
import math
from pathlib import Path
import random
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_document import SceneDocument
from scene_editor_trees import PlantingGround, TreeBrush, row_points


class TreePlacementTests(unittest.TestCase):
    def setUp(self):
        self.doc = SceneDocument(Path("."), 400)

    def test_radius_density_mix_and_retraced_strokes(self):
        brush = TreeBrush(self.doc, {}, 30, 200, ("pine1", "pine2", "topol"), random.Random(7))
        disk = brush.paint((0, 0), 4096)
        self.assertEqual(len(disk), round(math.pi * 30**2 * .02))
        self.assertEqual({name for x, z, name in disk}, {"pine1", "pine2", "topol"})
        self.assertTrue(all(math.hypot(x, z) <= 30 for x, z, _ in disk))
        self.assertTrue(all(math.dist(a[:2], b[:2]) >= brush.ground.clearance
                            for i, a in enumerate(disk) for b in disk[i+1:]))
        self.assertFalse(brush.paint((0, 0), 4096))
        swept = brush.paint((100, 0), 4096)
        self.assertEqual(len(swept), 120)
        self.assertTrue(all(0 <= x <= 130 and abs(z) <= 30 for x, z, _ in swept))
        self.assertFalse(brush.paint((0, 0), 4096))
        self.assertEqual(len(brush.paint((0, 80), 4)), 4)
        self.assertFalse(brush.paint((0, 90), 0))

    def test_paint_does_not_depend_on_pointer_speed(self):
        def stroke(steps):
            brush = TreeBrush(self.doc, {}, 25, 100, ("pine",), random.Random(2))
            return sum(len(brush.paint((x, 0), 4096)) for x in steps)
        self.assertEqual(stroke([0, 120]), stroke(range(121)))
        self.assertEqual(stroke([0, 120]), round((math.pi * 25**2 + 120*50) / 100))

    def test_skip_water_roads_railways_and_outside_world(self):
        self.doc.heights[:, :256] = -1
        self.doc.heights[:, 256:] = 1
        self.doc.set_water_level(0)
        self.doc.add_segment("road", "road.ini", 50, -100, 50, 100)
        self.doc.add_segment("railway", "rail.ini", 10, 30, 120, 30)
        widths = {"road.ini": 8, "rail.ini": 3}
        brush = TreeBrush(self.doc, widths, 95, 250, ("oak",), random.Random(99))
        trees = brush.paint((30, 0), 4096)
        self.assertGreater(len(trees), 100)
        for x, z, _ in trees:
            self.assertGreater(x, -1)
            self.assertGreaterEqual(abs(x-50), 5.5)
            if 10 <= x <= 120:
                self.assertGreaterEqual(abs(z-30), 3)
        edge = brush.paint((199, 100), 4096)
        self.assertTrue(edge)
        self.assertTrue(all(max(abs(x), abs(z)) <= 200 for x, z, _ in edge))

    def test_row_continuation_keeps_exact_spacing_and_skips_duplicate_end(self):
        points, offset = row_points((0, 0), (15, 20), 8)
        self.assertEqual(len(points), 4)
        self.assertAlmostEqual(offset, 7)
        for a, b in zip(points, points[1:]):
            self.assertAlmostEqual(math.dist(a, b), 8)
        points, offset = row_points((15, 20), (15, 35), 8, offset)
        self.assertEqual(points, [(15, 27), (15, 35)])
        self.assertEqual(row_points((15, 35), (15, 45), 8, offset)[0], [(15, 43)])
        self.assertEqual(row_points((1, 1), (1, 1), 8)[0], [])

    def test_curved_track_and_existing_tree_clearance(self):
        self.doc.add_segment("railway", "rail.ini", -30, 0, 30, 0, curve=90)
        self.doc.add_tree(50, 50, "pine")
        ground = PlantingGround(self.doc, {"rail.ini": 3})
        self.assertFalse(ground.clear(ground.lines[0][0].at(0)[:2]))
        self.assertTrue(ground.clear((0, 0)))
        self.assertTrue(ground.crowded((50.5, 50.5)))
        self.assertFalse(ground.crowded((70, 50)))


if __name__ == "__main__":
    unittest.main()
