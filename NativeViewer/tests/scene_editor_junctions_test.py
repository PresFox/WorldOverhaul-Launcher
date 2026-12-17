import math
from pathlib import Path
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_document import SceneDocument
from scene_editor_junctions import find_joins
from scene_editor_junction_map import junction_arms


class JunctionTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.doc = SceneDocument(Path(self.tmp.name), 1000)
        self.widths = {"road.ini": 9.2, "rail.ini": 3}

    def road(self, a, b, bend=0):
        return self.doc.add_run("road", "road.ini", [(a, b)], bend, 0, widths=self.widths)

    def junctions(self):
        return self.doc.root.findall("infrastructure/junction")

    def check_arms(self, junction):
        ends = [p for e, pair in self.doc.segments() if e.tag == "road" for p in pair]
        for mouth in junction_arms(junction):
            self.assertLess(min(math.dist(mouth, p) for p in ends), .001)

    def test_t_join_to_edge_from_either_side_then_complete_x(self):
        self.road((10, -70), (10, 70))
        self.road((110, 0), (14, 0))
        j, = self.junctions()
        self.assertEqual(j.get("type"), "T")
        self.assertAlmostEqual(junction_arms(j)[2][0], 37)
        self.check_arms(j)
        self.doc.set_junction_lights(j, True, "side")
        self.road((-70, 0), (10, 0))
        x, = self.junctions()
        self.assertEqual((x.get("type"), x.get("green"), x.get("id")), ("X", "side", j.get("id")))
        self.check_arms(x)
        self.doc.undo()
        self.assertEqual(self.junctions()[0].get("type"), "T")
        self.doc.redo()
        self.assertEqual(self.junctions()[0].get("type"), "X")

    def test_stroke_starting_on_road_and_side_first(self):
        for a, b in [((0, 0), (0, 100)), ((0, 100), (0, 0))]:
            self.doc = SceneDocument(Path(self.tmp.name))
            self.road(a, b)
            self.road((100, 0), (-100, 0))
            j, = self.junctions()
            self.assertEqual(j.get("type"), "T")
            self.check_arms(j)
            self.assertGreater(junction_arms(j)[2][1], 0)

    def test_diagonal_x_multiple_contacts_and_history(self):
        self.road((-80, -80), (80, 80))
        self.road((-80, 80), (80, -80))
        j, = self.junctions()
        self.assertEqual(j.get("type"), "X")
        self.assertAlmostEqual(float(j.get("yaw")), 45)
        self.check_arms(j)
        self.assertTrue(self.doc.undo())
        self.assertEqual(len(list(self.doc.segments())), 1)
        self.assertFalse(self.junctions())
        self.doc = SceneDocument(Path(self.tmp.name))
        for x in (-50, 50):
            self.road((x, -100), (x, 100))
        self.road((-100, 0), (100, 0))
        self.assertEqual([j.get("type") for j in self.junctions()], ["X", "X"])
        for j in self.junctions():
            self.check_arms(j)
        self.doc.undo()
        self.assertFalse(self.junctions())

    def test_parallel_contacts_cannot_swallow_a_nearby_junction(self):
        for x in (-5, 5):
            self.road((x, -100), (x, 100))
        before = ET.tostring(self.doc.root)
        with self.assertRaisesRegex(ValueError, "40 m"):
            self.road((-100, 0), (100, 0))
        self.assertEqual(ET.tostring(self.doc.root), before)
        self.assertTrue(self.doc.undo())
        self.assertEqual(len(list(self.doc.segments())), 1)

    def test_close_junctions_share_available_road(self):
        for x in (-22, 22):
            self.road((x, -100), (x, 100))
        self.road((-100, 0), (100, 0))
        junctions = self.junctions()
        self.assertEqual(len(junctions), 2)
        self.assertAlmostEqual(sum(float(j.get("length"))/2 for j in junctions), 44)

    def test_approach_just_longer_than_default_arm_keeps_its_endpoint(self):
        self.road((-80, 0), (80, 0))
        self.road((0, -27.3), (0, 0))
        j, = self.junctions()
        self.check_arms(j)
        self.assertLess(float(j.get("length")), 54)
        self.assertAlmostEqual(min(p[1] for _, ends in self.doc.segments() for p in ends), -27.3)

    def test_legacy_strokes_are_suggestions_until_accepted(self):
        for x, z, u, v in [(0, -180, 0, -16), (0, -16, 0, 180),
                           (-190, 0, -17, 0), (-17, 0, -4, .02)]:
            self.doc.add_segment("road", "road.ini", x, z, u, v)
        before = ET.tostring(self.doc.root)
        plan, = find_joins(self.doc, self.widths)
        self.assertEqual(plan.kind, "T")
        self.assertEqual(before, ET.tostring(self.doc.root))
        j = self.doc.make_junction(plan.centre, self.widths, False)
        self.check_arms(j)
        self.assertEqual(len(list(self.doc.segments())), 3)
        self.assertNotIn("green", j.attrib)
        self.doc.undo()
        self.assertEqual(before, ET.tostring(self.doc.root))

    def test_traffic_light_phases_and_round_trip(self):
        self.road((-80, 0), (80, 0))
        self.road((0, -80), (0, 80))
        j, = self.junctions()
        self.assertEqual(j.get("green"), "main")
        self.doc.set_junction_lights(j, True, "none")
        self.doc.set_junction_lights(j, False, "none")
        self.assertNotIn("green", j.attrib)
        self.doc.undo()
        j, = self.junctions()
        self.assertEqual(j.get("green"), "none")
        self.doc.set_junction_lights(j, True, "side")
        file = Path(self.tmp.name)/"roads.xml"
        self.doc.save(file)
        self.doc.load(file)
        saved, = self.junctions()
        self.assertEqual((saved.get("trafficLights"), saved.get("green")), ("true", "side"))
        self.check_arms(saved)
        self.assertFalse(list(find_joins(self.doc, self.widths)))

    def test_track_crossing_follows_split_and_cannot_be_swallowed(self):
        self.road((0, -160), (0, 160))
        self.doc.add_run("railway", "rail.ini", [((-90, 90), (90, 90))], 0, 0, widths=self.widths)
        self.road((-80, 0), (80, 0))
        crossing = self.doc.root.find("infrastructure/crossing")
        arms = dict((e.get("id"), ends) for e, ends in self.doc.segments())
        self.assertGreater(arms[crossing.get("road")][0][1], 0)
        before = ET.tostring(self.doc.root)
        with self.assertRaisesRegex(ValueError, "railway crossing"):
            self.road((-80, 95), (80, 95))
        self.assertEqual(before, ET.tostring(self.doc.root))

    def test_corner_and_parallel_roads_do_not_become_junctions(self):
        self.road((-70, 0), (0, 0))
        self.road((0, 0), (0, 70))
        self.road((70, 0), (70, 70))
        self.assertFalse(self.junctions())

    def test_reject_short_and_referenced_arms_without_mutating_xml(self):
        first, = self.road((-80, 0), (80, 0))
        before = ET.tostring(self.doc.root)
        with self.assertRaisesRegex(ValueError, "20 m"):
            self.road((0, 15), (0, 0))
        self.assertEqual(before, ET.tostring(self.doc.root))
        ET.SubElement(self.doc.root, "vehicle", {"from": first.get("id")})
        before = ET.tostring(self.doc.root)
        with self.assertRaisesRegex(ValueError, "route"):
            self.road((0, 100), (0, 0))
        self.assertEqual(before, ET.tostring(self.doc.root))


if __name__ == "__main__":
    unittest.main()
