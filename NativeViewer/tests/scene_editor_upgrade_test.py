import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_assets import Asset
from scene_editor_document import SceneDocument


class SceneUpgradeTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.scene_path = Path(temporary.name) / "scene.xml"
        self.document = SceneDocument(self.scene_path.parent)
        self.widths = {"road.ini": 6.0, "rail.ini": 3.0}

    def load(self, infrastructure, extra=""):
        self.scene_path.write_text(
            f"<scene><world/><infrastructure>{infrastructure}</infrastructure>{extra}</scene>", encoding="utf-8")
        self.document.load(self.scene_path)

    def test_road_upgrade_preserves_crossing_route_era_and_geometry_through_save(self):
        self.load('<road id="road" definition="road.ini" era="old" length="80"/>'
                  '<railway id="rail" definition="rail.ini" yaw="90"/>'
                  '<crossing id="x" road="road" railway="rail" closed="true" set="old"/>'
                  '<road id="next" after="road" definition="road.ini" length="20"/>',
                  '<vehicles><vehicle id="car" from="road" to="next"/></vehicles>')
        doc = self.document
        road = doc.root.find("infrastructure/road")
        before = ET.tostring(doc.root)
        self.assertTrue(doc.upgrade(road, "road", Asset("Wide road", "wide.ini", width=12), self.widths))
        after = before.replace(b'definition="road.ini"', b'definition="wide.ini"', 1)
        self.assertEqual(ET.tostring(doc.root), after)
        self.assertTrue(doc.dirty)
        self.assertTrue(doc.undo())
        self.assertEqual(ET.tostring(doc.root), before)
        self.assertFalse(doc.undo_available)
        self.assertTrue(doc.redo())
        self.assertEqual(ET.tostring(doc.root), after)
        doc.save(self.scene_path)
        doc.load(self.scene_path)
        self.assertEqual(doc.root.find("infrastructure/road").get("definition"), "wide.ini")
        self.assertEqual(doc.root.find("infrastructure/crossing").get("closed"), "true")

    def test_junction_upgrade_preserves_lights_shape_and_chained_road(self):
        self.load('<junction id="tee" type="T" definition="road.ini" era="late" '
                  'trafficLights="true" green="side" length="44"/>'
                  '<road id="approach" after="tee" definition="road.ini"/>')
        junction = self.document.root.find("infrastructure/junction")
        before = ET.tostring(self.document.root)
        self.assertTrue(self.document.upgrade(junction, "road", Asset("New road", "new.ini"), self.widths))
        self.assertEqual(ET.tostring(self.document.root),
                         before.replace(b'definition="road.ini"', b'definition="new.ini"', 1))

    def test_both_crossing_clearances_are_checked_without_editing(self):
        self.load('<road id="road" definition="road.ini" x="0" z="22" length="50"/>'
                  '<railway id="rail" definition="rail.ini" x="35" yaw="90" length="80"/>'
                  '<crossing id="x" road="road" railway="rail" closed="true"/>')
        doc = self.document
        before = ET.tostring(doc.root)
        for kind, width in (("road", 10), ("railway", 8)):
            with self.subTest(kind=kind), self.assertRaisesRegex(ValueError, "Crossing x needs more clearance"):
                doc.upgrade(doc.root.find(f"infrastructure/{kind}"), kind,
                            Asset("Wide", "wide.ini", width=width), self.widths)
        self.assertEqual(ET.tostring(doc.root), before)
        self.assertFalse(doc.undo_available)
        self.assertFalse(doc.dirty)

    def test_chained_railway_radius_and_signal(self):
        self.load('<railway id="rail" definition="rail.ini"/>'
                  '<railway id="next" after="rail" definition="rail.ini" length="40" radius="-30" era="mid"/>'
                  '<signal id="s" railway="next" station="10" aspect="green" reverse="true"/>')
        doc = self.document
        next_rail = doc.root.find("infrastructure/railway[@id='next']")
        before = ET.tostring(doc.root)
        with self.assertRaisesRegex(ValueError, "curve radius of at least 40 m"):
            doc.upgrade(next_rail, "railway", Asset("Concrete", "concrete.ini", width=4, min_radius=40), self.widths)
        self.assertEqual(ET.tostring(doc.root), before)
        self.assertFalse(doc.undo_available)
        self.assertTrue(doc.upgrade(next_rail, "railway", Asset("Narrow", "narrow.ini", min_radius=30), self.widths))
        self.assertEqual(ET.tostring(doc.root),
                         before.replace(b'after="rail" definition="rail.ini"', b'after="rail" definition="narrow.ini"'))

    def test_raised_upgrade_uses_inherited_actual_height_and_retains_pillars(self):
        self.load('<railway id="tail" after="middle" definition="mono.ini" length="40">'
                  '<pillar station="10"/></railway>'
                  '<railway id="root" definition="mono.ini" height="12"/>'
                  '<railway id="middle" definition="mono.ini" after="root"/>'
                  '<railway id="ground" definition="rail.ini"/>')
        doc = self.document
        tail = doc.root.find("infrastructure/railway[@id='tail']")
        ground = doc.root.find("infrastructure/railway[@id='ground']")
        before = ET.tostring(doc.root)
        maglev = Asset("Maglev", "maglev.ini", height=15, min_height=10, max_height=20)
        with self.assertRaisesRegex(ValueError, "requires a height of 14–20 m"):
            doc.upgrade(tail, "railway", Asset("High guideway", "high.ini", height=15,
                                               min_height=14, max_height=20), self.widths)
        with self.assertRaisesRegex(ValueError, "raised guideway"):
            doc.upgrade(tail, "railway", Asset("Ground", "rail.ini"), self.widths)
        with self.assertRaisesRegex(ValueError, "surface railway"):
            doc.upgrade(ground, "railway", maglev, self.widths)
        self.assertEqual(ET.tostring(doc.root), before)
        self.assertFalse(doc.undo_available)
        self.assertTrue(doc.upgrade(tail, "railway", maglev, self.widths))
        self.assertEqual(ET.tostring(doc.root),
                         before.replace(b'definition="mono.ini"', b'definition="maglev.ini"', 1))

    def test_no_op_and_invalid_selection_preserve_redo_history(self):
        self.load(r'<road id="road" definition="Roads\Road.ini"/>')
        doc = self.document
        road = doc.root.find("infrastructure/road")
        doc.checkpoint()
        doc.undo()
        doc.dirty = False
        current_road = doc.root.find("infrastructure/road")
        same = Asset("Same road", "roads/road.ini")
        self.assertFalse(doc.upgrade(current_road, "road", same, self.widths))
        with self.assertRaisesRegex(ValueError, "matching the upgrade type"):
            doc.upgrade(current_road, "railway", same, self.widths)
        with self.assertRaisesRegex(ValueError, "matching the upgrade type"):
            doc.upgrade(road, "road", same, self.widths)
        self.assertFalse(doc.dirty)
        self.assertFalse(doc.undo_available)
        self.assertTrue(doc.redo_available)


if __name__ == "__main__":
    unittest.main()
