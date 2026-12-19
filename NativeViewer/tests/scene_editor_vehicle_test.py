import copy
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_document import SceneDocument


def train(name="freight", **fields):
    return ET.Element("vehicle", {"id": name, "from": "track", "script": "local/engine.ini", **fields})


class SceneTrainTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.folder = Path(temporary.name)
        self.path = self.folder / "source.xml"
        self.doc = SceneDocument(self.folder / "game")
        self.open_scene()

    def open_scene(self, extra=""):
        self.path.write_text(f"""<scene><world size="600"/>
            <infrastructure>
              <railway id="track" definition="track.ini"/>
              <railway id="exit" definition="track.ini" after="track"/>
              <road id="street" definition="street.ini"/>
            </infrastructure>{extra}</scene>""", encoding="utf-8")
        self.doc.load(self.path)

    def test_modal_commit_preserves_mixed_traffic_comments_and_camera(self):
        self.open_scene("""<vehicles>
          <vehicle id="first" from="track" script="first.ini"/>
          <!-- before car -->
          <vehicle id="car" from="street:road_lane_1_ab" script="car.ini" particles="false"/>
          <vehicle id="express" from="exit:rail_track_0_reverse" to="track" script="local/express.ini"
                   soundRole="off" animation="false" acceleration="1.25" volume="0.2">
            <!-- consist --><wagon script="media_soviet/trains/flat/script.ini" count="2"/>
          </vehicle>
          <vehicle id="unknown" from="future" script="ext.ini"/>
          <vehicle id="missing" script="other.ini"/>
        </vehicles>
        <cameras><camera id="follow" target="express"><key time="0" x="0" y="2" z="1"/></camera></cameras>""")
        original = ET.tostring(self.doc.root)
        draft = copy.deepcopy(self.doc.trains())
        self.assertEqual([e.get("id") for e in draft], ["first", "express"])
        self.assertFalse(self.doc.apply_trains(draft))
        self.assertFalse(self.doc.dirty)
        self.assertFalse(self.doc.undo_available)
        draft.pop(0)
        draft[0].set("speedKmh", "86")
        draft[0].find("wagon").set("cargo", "steel")
        draft.append(train(to="exit:rail_track_0", offset="100"))
        self.assertEqual(ET.tostring(self.doc.root), original)
        self.assertTrue(self.doc.apply_trains(draft))
        self.assertTrue(self.doc.dirty)
        section = self.doc.root.find("vehicles")
        self.assertEqual([e.get("id") or e.text.strip() for e in section],
                         ["before car", "car", "express", "unknown", "missing", "freight"])
        self.assertEqual(section[1].get("particles"), "false")
        self.assertEqual(section[3].get("from"), "future")
        self.assertEqual(section[2].get("soundRole"), "off")
        self.assertEqual(section[2].get("animation"), "false")
        self.assertEqual(section[2].get("speedKmh"), "86")
        self.assertEqual(section[2][0].text.strip(), "consist")
        self.assertEqual(section[2][1].get("cargo"), "steel")
        self.assertEqual(self.doc.root.find("cameras/camera").get("target"), "express")
        edited = ET.tostring(self.doc.root)
        draft[0].find("wagon").set("cargo", "coal")
        draft[1].set("id", "later")
        self.assertEqual(ET.tostring(self.doc.root), edited)
        self.assertTrue(self.doc.undo())
        self.assertFalse(self.doc.undo_available)
        self.assertEqual(ET.tostring(self.doc.root), original)
        self.assertTrue(self.doc.redo())
        self.assertEqual(ET.tostring(self.doc.root), edited)

    def test_save_reload_and_preview_export_preserve_cargo_and_rebase_scripts(self):
        freight = train(cargo="coal", fill=".75", speedKmh="600", offset="50000")
        ET.SubElement(freight, "wagon", script="local/car.ini", count="28", fill="0.5")
        ET.SubElement(freight, "wagon", script="media_soviet/trains/flat/script.ini", cargo="Steel_01-A")
        ET.SubElement(freight, "wagon", script="local/car.ini", fill="0")
        ET.SubElement(freight, "wagon", script="local/car.ini", cargo="gravel", fill="1")
        self.assertTrue(self.doc.apply_trains([freight, train("empty", fill="0", speedKmh="1", offset="0")]))
        self.doc.save(self.path)
        self.doc.load(self.path)
        saved = self.doc.trains()[0]
        self.assertEqual(ET.tostring(saved), ET.tostring(freight))
        self.assertIsNone(saved[0].get("cargo"))
        self.assertIsNone(saved[1].get("fill"))
        self.assertEqual(saved[2].get("fill"), "0")
        self.assertEqual(self.doc.trains()[1].get("fill"), "0")
        preview = self.folder / "preview" / "scene.xml"
        self.doc.export(preview)
        exported = ET.parse(preview).find("vehicles/vehicle")
        self.assertEqual(exported.get("script"), str(self.folder / "local/engine.ini"))
        self.assertEqual(exported[0].get("script"), str(self.folder / "local/car.ini"))
        self.assertEqual(exported[1].get("script"), saved[1].get("script"))
        self.assertEqual(exported[1].get("cargo"), "Steel_01-A")
        self.assertEqual(self.doc.path, self.path)
        self.assertFalse(self.doc.dirty)
        self.assertEqual(ET.tostring(saved), ET.tostring(freight))

    def test_targeted_train_cannot_be_removed_or_renamed(self):
        self.open_scene("""<vehicles><vehicle id="a" from="track" script="a.ini"/></vehicles>
            <cameras><camera id="shot" target="a"/></cameras>""")
        original = ET.tostring(self.doc.root)
        for draft in ([], [train("b")]):
            with self.assertRaisesRegex(ValueError, "shot"):
                self.doc.apply_trains(draft)
        self.assertEqual(ET.tostring(self.doc.root), original)
        self.assertFalse(self.doc.dirty)
        self.assertFalse(self.doc.undo_available)

    def test_invalid_drafts_leave_history_and_scene_intact(self):
        self.open_scene("""<vehicles><vehicle id="car" from="street" script="car.ini"/></vehicles>""")
        self.doc.apply_trains([train()])
        self.doc.undo()
        original = ET.tostring(self.doc.root)
        drafts = [[train(name)] for name in ("", "bad name", "x" * 49, "track", "car")]
        drafts.extend([[train(), train()], [ET.Element("wagon")]])
        for key, value in (("from", "street"), ("from", ""), ("from", "track:"),
                           ("to", "missing"), ("to", "exit:road_lane_1_ab"), ("to", ""),
                           ("speedKmh", "0"), ("speedKmh", "601"), ("offset", "-1"),
                           ("offset", "50001"), ("speedKmh", "nan"), ("offset", "1_0")):
            drafts.append([train(**{key: value})])
        for key, value in (("script", " "), ("script", "D:local.ini"), ("cargo", ""), ("cargo", "../coal"),
                           ("cargo", "x" * 81), ("fill", ".2"), ("fill", "-1"), ("fill", "nan"), ("fill", "1.1")):
            drafts.append([train(**{key: value})])
            engine = train()
            ET.SubElement(engine, "wagon", {"script": "car.ini", key: value})
            drafts.append([engine])
        for count in ("0", "1.5", "32", "bogus", "31"):
            engine = train()
            ET.SubElement(engine, "wagon", script="car.ini", count=count)
            ET.SubElement(engine, "wagon", script="car.ini")
            drafts.append([engine])
        for draft in drafts:
            with self.subTest(draft=ET.tostring(draft[0])), self.assertRaises(ValueError):
                self.doc.apply_trains(draft)
        self.assertEqual(ET.tostring(self.doc.root), original)
        self.assertFalse(self.doc.undo_available)
        self.assertTrue(self.doc.redo())

    def test_limits_count_other_vehicle_types_and_non_tree_items(self):
        self.open_scene("""<vehicles><vehicle id="car" from="street" script="c.ini"/></vehicles>""")
        trains = [train(f"train_{i}") for i in range(24)]
        with self.assertRaisesRegex(ValueError, "24"):
            self.doc.apply_trains(trains)
        self.assertFalse(self.doc.undo_available)
        self.assertTrue(self.doc.apply_trains(trains[:-1]))
        self.assertTrue(self.doc.apply_trains([]))
        self.assertEqual(self.doc.root.find("vehicles/vehicle").get("id"), "car")
        self.open_scene("<buildings>" + "".join(f'<building id="b{i}"/>' for i in range(509)) + "</buildings>")
        with self.assertRaisesRegex(ValueError, "512"):
            self.doc.apply_trains([train()])
        self.assertFalse(self.doc.undo_available)


if __name__ == "__main__":
    unittest.main()
