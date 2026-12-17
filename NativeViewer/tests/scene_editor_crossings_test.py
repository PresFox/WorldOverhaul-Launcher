from pathlib import Path
import sys
import unittest
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_crossings import crossing_groups
from scene_editor_document import SceneDocument
from scene_editor_map import Track


class SceneEditorCrossingGroupsTests(unittest.TestCase):
    def setUp(self):
        self.doc = SceneDocument(Path("."))
        self.widths = {"street.ini": 8, "narrow.ini": 1.8, "main.ini": 4.2}

    def groups(self, xml):
        existing = self.doc.root.find("infrastructure")
        if existing is not None:
            self.doc.root.remove(existing)
        self.doc.root.append(ET.fromstring(f"<infrastructure>{xml}</infrastructure>"))
        roads, tracks = {}, {}
        for element, ends in self.doc.segments():
            target = roads if element.tag == "road" else tracks
            target[element.get("id")] = Track.from_path(element, ends)
        return crossing_groups(self.doc, roads, tracks, self.widths)

    @staticmethod
    def ids(groups):
        return [tuple(element.get("id") for element in elements) for elements, _ in groups]

    def test_narrow_pair_five_point_eight_metres_apart_shares_hardware(self):
        groups = self.groups('''
            <road id="road" definition="street.ini"/>
            <railway id="a" definition="narrow.ini" yaw="90"/>
            <railway id="b" definition="narrow.ini" yaw="-90" z="5.8"/>
            <crossing id="first" road="road" railway="a"/>
            <crossing id="second" road="road" railway="b" closed="false"/>
        ''')
        self.assertEqual(self.ids(groups), [("first", "second")])
        self.assertAlmostEqual(groups[0][1][0], 0)
        self.assertAlmostEqual(groups[0][1][1], 2.9)

    def test_centre_uses_edges_of_unequal_track_widths(self):
        groups = self.groups('''
            <road id="road" definition="street.ini"/>
            <railway id="a" definition="narrow.ini" yaw="90"/>
            <railway id="b" definition="main.ini" yaw="90" z="5.8"/>
            <crossing id="first" road="road" railway="a"/>
            <crossing id="second" road="road" railway="b"/>
        ''')
        self.assertEqual(self.ids(groups), [("first", "second")])
        self.assertAlmostEqual(groups[0][1][1], 3.5)

    def test_set_and_closed_state_must_match(self):
        for attributes in ('closed="true"', 'set="custom"'):
            with self.subTest(attributes=attributes):
                groups = self.groups(f'''
                    <road id="road" definition="street.ini"/>
                    <railway id="a" definition="narrow.ini" yaw="90"/>
                    <railway id="b" definition="narrow.ini" yaw="90" z="5.8"/>
                    <crossing id="a1" road="road" railway="a"/>
                    <crossing id="b1" road="road" railway="b" {attributes}/>
                ''')
                self.assertEqual(self.ids(groups), [("a1",), ("b1",)])
                self.assertAlmostEqual(groups[1][1][1], 5.8)

    def test_transitive_two_by_two_group_returns_members_in_xml_order(self):
        groups = self.groups('''
            <road id="r" definition="street.ini" x="-4.25"/>
            <road id="s" definition="street.ini" x="4.25"/>
            <railway id="a" definition="narrow.ini" yaw="90" z="-2.9"/>
            <railway id="b" definition="narrow.ini" yaw="-90" z="2.9"/>
            <crossing id="ra" road="r" railway="a"/>
            <crossing id="sb" road="s" railway="b"/>
            <crossing id="rb" road="r" railway="b"/>
            <crossing id="sa" road="s" railway="a"/>
        ''')
        self.assertEqual(self.ids(groups), [("ra", "sb", "rb", "sa")])
        self.assertAlmostEqual(groups[0][1][0], 0)
        self.assertAlmostEqual(groups[0][1][1], 0)

    def test_wide_gap_distance_cap_and_divergence_keep_tracks_separate(self):
        for first_yaw, second_yaw, separation in ((90, 90, 8), (45, 45, 9), (90, 99, 5.8)):
            with self.subTest(yaws=(first_yaw, second_yaw), separation=separation):
                groups = self.groups(f'''
                    <road id="road" definition="street.ini"/>
                    <railway id="a" definition="narrow.ini" yaw="{first_yaw}"/>
                    <railway id="b" definition="narrow.ini" yaw="{second_yaw}" z="{separation}"/>
                    <crossing id="a1" road="road" railway="a"/>
                    <crossing id="b1" road="road" railway="b"/>
                ''')
                self.assertEqual(self.ids(groups), [("a1",), ("b1",)])

    def test_roads_still_use_three_metre_clear_gap(self):
        groups = self.groups('''
            <road id="r" definition="street.ini"/>
            <road id="s" definition="street.ini" x="11.5"/>
            <railway id="a" definition="narrow.ini" yaw="90"/>
            <crossing id="ra" road="r" railway="a"/>
            <crossing id="sa" road="s" railway="a"/>
        ''')
        self.assertEqual(self.ids(groups), [("ra",), ("sa",)])


if __name__ == "__main__":
    unittest.main()
