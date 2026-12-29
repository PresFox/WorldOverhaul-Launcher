import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET
from pathlib import Path

import numpy as np
from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_assets import Asset
from scene_editor_document import MIN_CAMERA_FOV, SceneDocument, TREE_LIMIT


class SceneDocumentTests(unittest.TestCase):
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory()
        self.root = Path(self.temporary.name)
        self.game = self.root / "game"
        self.game.mkdir()

    def tearDown(self):
        self.temporary.cleanup()

    def test_telephoto_opening_view_survives_save_and_reload(self):
        doc = SceneDocument(self.game)
        doc.set_camera_start((0, 0), (0, 160), 12, 3, MIN_CAMERA_FOV)
        doc.save(self.root / "telephoto.xml")
        doc.load(self.root / "telephoto.xml")
        self.assertEqual(float(doc.start_camera().find("key").get("fov")), MIN_CAMERA_FOV)
        with self.assertRaises(ValueError):
            doc.set_camera_start((0, 0), (0, 160), 12, 3, 1.89)

    def test_water_zero_survives_save_export_and_removal(self):
        doc = SceneDocument(self.game)
        doc.heights[0, 0] = 4
        original = doc.heights.copy()
        self.assertFalse(doc.set_water_level(None))
        for invalid in (float("nan"), float("inf"), -501, 501):
            with self.assertRaises(ValueError):
                doc.set_water_level(invalid)
        self.assertFalse(doc.undo_available)
        self.assertTrue(doc.set_water_level(0))
        self.assertFalse(doc.set_water_level(0))
        np.testing.assert_array_equal(original, doc.heights)
        doc.export(self.root / "preview.xml")
        self.assertEqual(ET.parse(self.root / "preview.xml").find("world").get("waterLevel"), "0")
        doc.save(self.root / "lake.xml")
        doc.load(self.root / "lake.xml")
        self.assertEqual(doc.world.get("waterLevel"), "0")
        self.assertTrue(doc.set_water_level(None))
        self.assertIsNone(doc.world.get("waterLevel"))
        self.assertTrue(doc.undo())
        self.assertEqual(doc.world.get("waterLevel"), "0")

    def test_shore_clearance_only_lifts_low_land_and_can_be_undone(self):
        doc = SceneDocument(self.game)
        doc.min_height = -159.149277
        doc.max_height = 40
        doc.heights[0, :6] = [-10, -.01, -.0000295, 0, .35, 8]
        original = doc.heights.copy()
        self.assertTrue(doc.set_water_level(0, clear_shore=True))
        np.testing.assert_allclose(doc.heights[0, :6], [-10, -.01, .5, .5, .5, 8])
        self.assertFalse(doc.set_water_level(0, clear_shore=True))
        self.assertTrue(doc.undo())
        np.testing.assert_array_equal(original, doc.heights)
        self.assertIsNone(doc.world.get("waterLevel"))
        self.assertTrue(doc.redo())
        self.assertEqual(doc.world.get("waterLevel"), "0")
        self.assertEqual(doc.heights[0, 2], .5)

    def test_springs_roundtrip_separately_from_sea_and_undo_last_removal(self):
        source = self.root / "springs.xml"
        source.write_text('<scene><world size="100" waterLevel="-2"/>'
                          '<flowingWater><!-- source --><spring x="2" z="-10" flow="4e1"/></flowingWater>'
                          '</scene>', encoding="utf-8")
        doc = SceneDocument(self.game)
        doc.load(source)
        self.assertFalse(doc.set_spring(None, 40, 0, 1, 0, index=0))
        self.assertFalse(doc.dirty)
        doc.set_spring((40, -1), 15, 10, 4, 600)
        doc.set_spring(None, 12, 3, 5, 600, index=0)
        for action, path in ((doc.export, self.root / "preview.xml"), (doc.save, source)):
            action(path)
            self.assertIn("<!-- source -->", path.read_text(encoding="utf-8"))
            loaded = SceneDocument(self.game)
            loaded.load(path)
            self.assertEqual(loaded.root.find("flowingWater").attrib, {"speed": "5", "warmup": "600"})
            self.assertEqual([s.attrib for s in loaded.springs()],
                             [dict(x="2", z="-10", flow="12", radius="3"), dict(x="40", z="-1", flow="15", radius="10")])
        doc.remove_many(doc.springs(), checkpoint=True)
        self.assertIsNone(doc.root.find("flowingWater"))
        self.assertEqual(doc.world.get("waterLevel"), "-2")
        self.assertTrue(doc.undo())
        self.assertEqual(len(doc.springs()), 2)
        self.assertTrue(doc.redo())
        self.assertIsNone(doc.root.find("flowingWater"))

    def test_initial_water_stays_linked_across_export_save_as_and_undo(self):
        source = self.root / "source"
        source.mkdir()
        water = source / "map.water"
        water.write_bytes(b"untouched")
        scene = source / "map.xml"
        scene.write_text('<scene><world size="2500"/><flowingWater initial="map.water"/></scene>', encoding="utf-8")
        doc = SceneDocument(self.game)
        doc.load(scene)
        doc.set_spring((0, 0), 30, 2, 1, 0)
        doc.remove(doc.springs()[0], checkpoint=True)
        self.assertEqual(doc.root.find("flowingWater").attrib, {"initial": "map.water"})
        draft = self.root / "draft" / "preview.xml"
        doc.export(draft)
        self.assertEqual(Path(ET.parse(draft).find("flowingWater").get("initial")), water)
        self.assertEqual(doc.root.find("flowingWater").get("initial"), "map.water")
        copy = self.root / "copy" / "out.xml"
        doc.save(copy)
        self.assertTrue(doc.undo())
        self.assertEqual(len(doc.springs()), 1)
        self.assertEqual(Path(doc.root.find("flowingWater").get("initial")), water)
        self.assertTrue(doc.redo())
        doc.save(copy)
        doc.load(copy)
        self.assertFalse(doc.springs())
        self.assertEqual(Path(doc.root.find("flowingWater").get("initial")), water)
        self.assertEqual(water.read_bytes(), b"untouched")
        self.assertFalse((copy.parent / "map.water").exists())

    def test_initial_water_requires_a_path_and_a_matching_world(self):
        doc = SceneDocument(self.game)
        scene = self.root / "import.xml"
        for size, name in ((2500, ""), (2500, "C:bad.water"), (1024, "map.water")):
            scene.write_text(f'<scene><world size="{size}"/><flowingWater initial="{name}"/></scene>', encoding="utf-8")
            with self.assertRaises(ValueError):
                doc.load(scene)

    def test_invalid_springs_do_not_replace_scene_or_change_history(self):
        doc = SceneDocument(self.game, 100)
        source = self.root / "invalid.xml"
        valid = '<spring x="0" z="0" flow="20"/>'
        for attrs, child in (('speed="inf"', valid), ('speed="0"', valid), ('warmup="3601"', valid),
                             ('', ''), ('', valid*129), ('', '<spring z="0" flow="3"/>'),
                             ('', '<spring x="-45" z="0" flow="1" radius="6"/>'),
                             ('', '<spring x="0" z="0" flow="nan"/>'), ('', '<spring x="0" z="0" flow="0"/>')):
            source.write_text(f'<scene><world size="100"/><flowingWater {attrs}>{child}</flowingWater></scene>',
                              encoding="utf-8")
            with self.assertRaises(ValueError):
                doc.load(source)
        with self.assertRaises(ValueError):
            doc.set_spring((48, 0), 10, 3, 1, 0)
        self.assertIsNone(doc.path)
        self.assertFalse(doc.undo_available)
        self.assertFalse(doc.dirty)
        self.assertIsNone(doc.root.find("flowingWater"))

    def test_level_uses_interpolated_centre_and_only_sweeps_inside_the_radius(self):
        doc = SceneDocument(self.game, 512)
        rr, cc = np.ogrid[:513, :513]
        doc.heights[:] = (rr + 2*cc) / 32
        doc.world.set("waterLevel", "0")
        doc.add_tree(0, 0, "pine1")
        doc.add_segment("road", "road.ini", -70, 0, 70, 0)
        original, xml = doc.heights.copy(), ET.tostring(doc.root)
        start, end = (-45.25, 4.5), (86.75, 4.5)
        height = doc.height_at(*start)
        self.assertAlmostEqual(height, (251.5 + 2*210.75)/32)
        self.assertTrue(doc.level(start, end, 6, height))
        expected = original.copy()
        distance = np.hypot(cc - np.clip(cc, 210.75, 342.75), rr - 251.5)
        expected[distance <= 6] = height
        np.testing.assert_array_equal(doc.heights, expected)
        self.assertEqual(ET.tostring(doc.root), xml)
        self.assertTrue(doc.undo())
        np.testing.assert_array_equal(doc.heights, original)
        self.assertTrue(doc.redo())
        path = self.root / "level.xml"
        doc.save(path)
        reopened = SceneDocument(self.game)
        reopened.load(path)
        np.testing.assert_allclose(reopened.heights, expected, atol=doc.shoreline_tolerance)
        self.assertEqual(reopened.world.get("waterLevel"), "0")

    def test_level_clips_at_map_edges_and_skips_empty_history_steps(self):
        doc = SceneDocument(self.game, 512)
        corner = (256, -256)
        self.assertFalse(doc.level(corner, corner, 8, 0))
        self.assertFalse(doc.dirty or doc.undo_available)
        doc.heights[-1, -1] = -4
        self.assertEqual(doc.height_at(*corner), -4)
        self.assertTrue(doc.level(corner, corner, 5, doc.height_at(*corner)))
        self.assertEqual(doc.heights[-4, -5], -4)
        self.assertEqual(doc.heights[-5, -5], 0)
        self.assertEqual(doc.heights[0, 0], 0)
        for end, radius, height in [((257, 0), 5, 0), (corner, 0, 0), (corner, 1, float("nan"))]:
            with self.assertRaises(ValueError):
                doc.level(corner, end, radius, height)
        self.assertTrue(doc.undo())
        self.assertFalse(doc.undo_available)

    def test_brush_undo_redo_and_zero_height_round_trip(self):
        document = SceneDocument(self.game)
        self.assertEqual(document.heights.shape, (513, 513))
        self.assertEqual(document.heights.dtype, np.float32)
        self.assertEqual(float(document.heights.max()), 0)
        document.checkpoint()
        document.brush(0, 0, 2, 5)
        self.assertGreater(float(document.heights[256, 256]), 0)
        self.assertEqual(float(document.heights[256, 256]), 5)
        self.assertEqual(float(document.heights[256, 253]), 0)
        self.assertTrue(document.undo_available)
        self.assertTrue(document.undo())
        self.assertEqual(float(document.heights.max()), 0)
        self.assertTrue(document.redo())
        self.assertEqual(float(document.heights[256, 256]), 5)
        document.brush(0, 0, 2, -10)
        self.assertLess(float(document.heights[256, 256]), 0)
        output = self.root / "flat.xml"
        document.save(output)
        self.assertFalse(document.dirty)
        self.assertEqual(document.path, output.resolve())
        heightmap = output.parent / document.world.get("heightmap")
        with Image.open(heightmap) as image:
            self.assertEqual(image.mode, "I;16")
            pixels = np.asarray(image)
            self.assertEqual(pixels.shape, (513, 513))
        reopened = SceneDocument(self.game)
        reopened.load(output)
        self.assertLess(float(reopened.heights[256, 256]), 0)
        flat = SceneDocument(self.game)
        flat.save(self.root / "zero.xml")
        flat_map = self.root / ET.parse(self.root / "zero.xml").getroot().find("world").get("heightmap")
        with Image.open(flat_map) as image:
            self.assertEqual(int(np.asarray(image)[0, 0]), 0,
                "A flat zero-height document should encode as zero grayscale with minHeight zero")

    def test_load_grayscale8_orientation_and_save_as_resources(self):
        source = self.root / "source"
        target = self.root / "copy"
        source.mkdir()
        target.mkdir()
        values = np.zeros((513, 513), dtype=np.uint8)
        values[0, 0], values[-1, -1] = 255, 128
        Image.fromarray(values, mode="L").save(source / "terrain.png")
        (source / "custom.ini").write_text("definition", encoding="utf-8")
        xml = source / "map.xml"
        xml.write_text(
            '<scene><world size="600" heightmap="terrain.png" minHeight="-10" maxHeight="10"/>'
            '<infrastructure><road id="r" definition="custom.ini" x="0" z="0" yaw="0" length="20"/>'
            '</infrastructure></scene>', encoding="utf-8")
        document = SceneDocument(self.game)
        document.load(xml)
        self.assertEqual(float(document.heights[0, 0]), 10)
        self.assertAlmostEqual(float(document.heights[-1, -1]), -10 + 20 * 128 / 255, places=4)
        original_png = (source / "terrain.png").read_bytes()
        saved = target / "saved.xml"
        document.save(saved)
        self.assertEqual((source / "terrain.png").read_bytes(), original_png)
        self.assertFalse((target / "custom.ini").exists())
        self.assertEqual(Path(ET.parse(saved).find("infrastructure/road").get("definition")), source / "custom.ini")
        self.assertTrue((target / "saved.heightmap.png").exists())
        loaded = ET.parse(saved).getroot()
        self.assertEqual(loaded.find("world").get("size"), "600")

    def test_export_preserves_document_state_and_existing_heightmap(self):
        xml = self.root / "scene.xml"
        source_map = self.root / "scene.heightmap.png"
        Image.fromarray(np.full((513, 513), 7, dtype=np.uint8), mode="L").save(source_map)
        xml.write_text('<scene><world heightmap="scene.heightmap.png" minHeight="0" maxHeight="100"/></scene>',
                       encoding="utf-8")
        document = SceneDocument(self.game)
        document.load(xml)
        before = source_map.read_bytes()
        document.brush(0, 0, 1, 2)
        dirty = document.dirty
        preview = self.root / "preview.xml"
        document.export(preview)
        self.assertEqual(document.path, xml.resolve())
        self.assertEqual(document.dirty, dirty)
        self.assertEqual(source_map.read_bytes(), before)
        self.assertTrue((self.root / ET.parse(preview).getroot().find("world").get("heightmap")).exists())

    def test_curves_chains_trees_and_referenced_removal(self):
        document = SceneDocument(self.game)
        straight = document.add_segment("road", "roads/test.ini", 10, 20, 10, 120)
        self.assertEqual(straight.get("curve"), None)
        curved = document.add_segment("railway", "rails/test.ini", 0, 0, 50, 80, curve=45, height=8)
        _, ends = next((element, points) for element, points in document.segments() if element is curved)
        self.assertAlmostEqual(ends[0][0], 0, places=5)
        self.assertAlmostEqual(ends[0][1], 0, places=5)
        self.assertAlmostEqual(ends[1][0], 50, places=5)
        self.assertAlmostEqual(ends[1][1], 80, places=5)
        following = ET.SubElement(document.root.find("infrastructure"), "railway", {
            "id": "continued", "definition": "rails/test.ini", "after": curved.get("id"),
            "length": "30", "curve": "-10", "height": "8",
        })
        pairs = {element.get("id"): points for element, points in document.segments()}
        self.assertAlmostEqual(pairs[curved.get("id")][1][0], pairs["continued"][0][0], places=5)
        self.assertAlmostEqual(pairs[curved.get("id")][1][1], pairs["continued"][0][1], places=5)
        tree = document.add_tree(4, -5, "spruce_internal")
        self.assertEqual(list(document.trees())[0][1:], (4, -5))
        vehicle = ET.SubElement(document.root, "vehicles")
        ET.SubElement(vehicle, "vehicle", {"id": "train", "from": curved.get("id")})
        with self.assertRaisesRegex(ValueError, "refers to it"):
            document.remove(curved)
        document.remove(tree)
        document.remove(following)

    def test_bulk_tree_validation_and_history(self):
        document = SceneDocument(self.game)
        document.world.set("id", "tree_1")
        before = ET.tostring(document.root)
        self.assertEqual(document.add_trees(iter(())), [])
        for invalid in [(float("nan"), 0, "oak"), (0, 301, "oak"), (0, 0, " "), (0, 0, "x" * 64)]:
            with self.subTest(invalid=invalid), self.assertRaises(ValueError):
                document.add_trees([(1, 2, "birch"), invalid])
        self.assertEqual(ET.tostring(document.root), before)
        self.assertFalse(document.dirty)
        self.assertFalse(document.undo_available)

        trees = document.add_trees(iter([(1, 2, "oak"), (3, 4, "birch")]))
        self.assertEqual([(tree.get("id"), x, z) for tree, x, z in document.trees()],
                         [("tree_2", 1, 2), ("tree_3", 3, 4)])
        self.assertEqual(trees, document.root.findall("vegetation/tree"))
        self.assertTrue(document.undo())
        self.assertEqual(ET.tostring(document.root), before)
        self.assertFalse(document.undo_available)
        self.assertTrue(document.redo())
        self.assertEqual(document.tree_count(), 2)
        self.assertTrue(document.undo())
        self.assertEqual(document.add_trees([], checkpoint=True), [])
        self.assertTrue(document.redo_available)
        new_tree, = document.add_trees([(5, 6, "oak")], checkpoint=False)
        self.assertEqual(new_tree.get("id"), "tree_4")
        self.assertFalse(document.undo_available)

    def test_tree_limit_counts_groves_and_excludes_grass(self):
        document = SceneDocument(self.game)
        vegetation = ET.SubElement(document.root, "vegetation")
        ET.SubElement(vegetation, "grove", id="grove", radius="4", count="2.0", type="oak")
        ET.SubElement(vegetation, "grass", id="grass", radius="4")
        trees = document.add_trees(((i % 200, i // 200, "oak") for i in range(TREE_LIMIT - 3)))
        self.assertEqual(len(trees), TREE_LIMIT - 3)
        self.assertEqual(document.tree_count(), TREE_LIMIT - 1)
        before = ET.tostring(document.root)
        with self.assertRaisesRegex(ValueError, "50000 trees"):
            document.add_trees([(1, 1, "oak"), (2, 2, "oak")])
        self.assertEqual(ET.tostring(document.root), before)

        document.add_tree(2, 2, "oak")
        self.assertEqual(document.tree_count(), TREE_LIMIT)
        with self.assertRaisesRegex(ValueError, "50000 trees"):
            document.add_tree(3, 3, "oak")
        saved = self.root / "forest.xml"
        document.save(saved)
        self.assertGreater(saved.stat().st_size, 1024 * 1024)
        reopened = SceneDocument(self.game)
        reopened.load(saved)
        self.assertEqual(reopened.tree_count(), TREE_LIMIT)
        overflow = self.root / "too-many.xml"
        overflow.write_text(saved.read_text().replace('count="2.0"', 'count="3"'))
        with self.assertRaisesRegex(ValueError, "50000 trees"):
            reopened.load(overflow)
        self.assertEqual(reopened.path, saved)
        self.assertEqual(reopened.tree_count(), TREE_LIMIT)
        with overflow.open("wb") as stream:
            stream.truncate(16 * 1024 * 1024 + 1)
        with self.assertRaisesRegex(ValueError, "16 MiB"):
            reopened.load(overflow)
        self.assertTrue(document.undo())
        self.assertEqual(document.tree_count(), 2)
        self.assertFalse(document.undo_available)

    def test_trees_share_identifiers_and_have_a_separate_capacity(self):
        document = SceneDocument(self.game)
        trees = document.add_trees(((i % 200, i // 200, "oak") for i in range(520)), checkpoint=False)
        for tree, identifier in zip(trees, ("road_1", "crossing_1", "building_1", "signal_1")):
            tree.set("id", identifier)
        vegetation = document.root.find("vegetation")
        ET.SubElement(vegetation, "grove", id="grove", radius="4", count="2", type="oak")
        ET.SubElement(vegetation, "grass", id="grass", radius="4")
        road = document.add_segment("road", "road.ini", -60, 0, 60, 0)
        rail, = document.add_run("railway", "rail.ini", [((0, -60), (0, 60))], 0, 0,
                                 checkpoint=False, widths={})
        crossing = document.root.find("infrastructure/crossing")
        building = document.add_building("render.ini", 80, 80)
        signal = document.add_signal(rail.get("id"), 10)
        self.assertEqual([item.get("id") for item in (road, crossing, building, signal)],
                         ["road_2", "crossing_2", "building_2", "signal_2"])
        for index in range(505):
            ET.SubElement(document.root.find("buildings"), "building", id=f"item_{index}")
        document.add_tree(2, 2, "birch")
        with self.assertRaisesRegex(ValueError, "512 identified"):
            document.add_building("render.ini", 90, 90)
        with self.assertRaisesRegex(ValueError, "512 identified"):
            document.add_signal(rail.get("id"), 20)
        with self.assertRaisesRegex(ValueError, "512 identified"):
            document.add_segment("road", "road.ini", 60, 0, 90, 0)
        identifiers = [item.get("id") for item in document.root.iter() if item.get("id")]
        self.assertEqual(len(identifiers), len(set(identifiers)))

    def test_oversize_scene_save_leaves_the_saved_pair_intact(self):
        doc = SceneDocument(self.game)
        path = self.root / "size.xml"
        doc.save(path)
        image = path.parent / doc.world.get("heightmap")
        before = path.read_bytes(), image.read_bytes()
        doc.root.append(ET.Comment("x" * (16 * 1024 * 1024)))
        with self.assertRaisesRegex(ValueError, "16 MiB"):
            doc.save(path)
        self.assertEqual(before, (path.read_bytes(), image.read_bytes()))

    def test_junction_creation_excludes_trees_from_item_limit(self):
        document = SceneDocument(self.game)
        document.add_trees(((i % 200, i // 200, "oak") for i in range(520)), checkpoint=False)
        document.add_segment("road", "road.ini", -80, 0, 80, 0)
        document.add_run("road", "road.ini", [((0, -80), (0, 80))], 0, 0, widths={"road.ini": 9.2})
        self.assertEqual(len(document.root.findall("infrastructure/junction")), 1)
        self.assertEqual(document.tree_count(), 520)

    def test_negative_curve_endpoint_match_and_validation(self):
        document = SceneDocument(self.game)
        segment = document.add_segment("road", "roads/test.ini", -20, 30, 55, -10, curve=-65)
        _, points = next((element, points) for element, points in document.segments() if element is segment)
        self.assertAlmostEqual(points[0][0], -20, places=5)
        self.assertAlmostEqual(points[0][1], 30, places=5)
        self.assertAlmostEqual(points[1][0], 55, places=5)
        self.assertAlmostEqual(points[1][1], -10, places=5)
        with self.assertRaisesRegex(ValueError, "Segment kind"):
            document.add_segment("junction", "x", 0, 0, 1, 1)

    def test_curved_footpath_pair_keeps_its_family_through_undo_upgrade_and_save(self):
        document = SceneDocument(self.game)
        pair = [((-50, 0), (50, 0)), ((-50, 10), (50, 10))]
        paths = document.add_run("footpath", "asphalt.ini", pair, 35, 0, widths={"asphalt.ini": 3})
        self.assertEqual([path.tag for path in paths], ["footpath", "footpath"])
        self.assertTrue(document.undo())
        self.assertEqual(list(document.segments()), [])
        self.assertTrue(document.redo())
        (path, endpoints), _ = document.segments()
        np.testing.assert_allclose(endpoints, pair[0], atol=1e-5)
        replacement = Asset("Gravel footpath", "gravel.ini", width=3)
        with self.assertRaisesRegex(ValueError, "matching the upgrade type"):
            document.upgrade(path, "road", replacement, {})
        self.assertTrue(document.upgrade(path, "footpath", replacement, {}))
        self.assertEqual(path.get("definition"), "gravel.ini")
        self.assertTrue(document.undo())
        self.assertEqual(document.root.find("infrastructure/footpath").get("definition"), "asphalt.ini")
        self.assertTrue(document.redo())
        scene = self.root / "footpaths.xml"
        document.save(scene)
        check = SceneDocument(self.game)
        check.load(scene)
        (path, endpoints), _ = check.segments()
        self.assertEqual((path.tag, path.get("definition"), path.get("curve")), ("footpath", "gravel.ini", "35"))
        np.testing.assert_allclose(endpoints, pair[0], atol=1e-5)

    def test_footpath_after_follows_only_a_footpath(self):
        document = SceneDocument(self.game)
        first = document.add_segment("footpath", "path.ini", -50, 0, 0, 0)
        with self.assertRaisesRegex(ValueError, "Only railway"):
            document.add_segment("footpath", "path.ini", 0, 0, 50, 0, height=2)
        net = document.root.find("infrastructure")
        next_path = ET.SubElement(net, "footpath", {
            "id": "next_path", "definition": "path.ini", "after": first.get("id"), "length": "40",
        })
        _, (_, endpoints) = document.segments()
        np.testing.assert_allclose(endpoints, ((0, 0), (40, 0)), atol=1e-5)
        road = document.add_segment("road", "road.ini", -80, 20, 80, 20)
        next_path.set("after", road.get("id"))
        with self.assertRaisesRegex(ValueError, "same segment kind"):
            list(document.segments())

    def test_footpaths_do_not_generate_road_junctions_or_rail_crossings(self):
        lanes = {
            "road": [((-80, 0), (80, 0))],
            "railway": [((0, -80), (0, 80))],
            "footpath": [((-65, -80), (65, 80)), ((-80, -10), (80, -10))],
        }
        for order in (("footpath", "road", "railway"), ("railway", "footpath", "road"),
                      ("road", "railway", "footpath")):
            with self.subTest(order=order):
                document = SceneDocument(self.game)
                for kind in order:
                    document.add_run(kind, f"{kind}.ini", lanes[kind], 0, 0, widths={})
                crossings = document.root.findall("infrastructure/crossing")
                self.assertEqual(len(crossings), 1)
                self.assertEqual(crossings[0].get("road"), document.root.find("infrastructure/road").get("id"))
                self.assertEqual(crossings[0].get("railway"), document.root.find("infrastructure/railway").get("id"))
                self.assertIsNone(document.root.find("infrastructure/junction"))

    def test_import_heightmap_is_resampled_undoable_and_source_safe(self):
        document = SceneDocument(self.game)
        source = self.root / "import.png"
        pixels = np.array([[0, 65535], [32768, 16384]], dtype=np.uint16)
        Image.fromarray(pixels).save(source)
        original = source.read_bytes()
        document.import_heightmap(source, -20, 80)
        self.assertTrue(document.undo_available)
        self.assertEqual(document.heights.shape, (513, 513))
        self.assertAlmostEqual(float(document.heights[0, 0]), -20, places=4)
        self.assertAlmostEqual(float(document.heights[0, -1]), 80, places=4)
        self.assertEqual((document.min_height, document.max_height), (-20, 80))
        self.assertEqual(source.read_bytes(), original)
        self.assertTrue(document.undo())
        self.assertEqual(float(document.heights.max()), 0)
        self.assertTrue(document.redo())
        self.assertAlmostEqual(float(document.heights[0, -1]), 80, places=4)
        with self.assertRaisesRegex(ValueError, "-500..500"):
            document.import_heightmap(source, -501, 80)
        self.assertTrue(document.undo_available)
        self.assertEqual(source.read_bytes(), original)

    def test_save_export_and_scene_bounds_refuse_unsafe_data(self):
        document = SceneDocument(self.game, size=600)
        unrelated = self.root / "already-there.xml"
        unrelated.write_text("keep", encoding="utf-8")
        with self.assertRaisesRegex(ValueError, "unrelated scene"):
            document.save(unrelated)
        self.assertEqual(unrelated.read_text(encoding="utf-8"), "keep")
        with self.assertRaisesRegex(ValueError, "existing export"):
            document.export(unrelated)
        with self.assertRaisesRegex(ValueError, "between 64 and 4000"):
            SceneDocument(self.game, size=63)
        with self.assertRaisesRegex(ValueError, "Segment length"):
            document.add_segment("road", "road.ini", 0, 0, 1001, 0)
        with self.assertRaisesRegex(ValueError, "Brush radius"):
            document.brush(0, 0, 601, 1)

    def test_building_placement_resources_and_undo(self):
        document = SceneDocument(self.game)
        document.add_tree(1, 2, "oak")
        document.checkpoint()
        absolute = str((self.root / "absolute.ini").resolve())
        building = document.add_building(absolute, 12.5, -8, 90, 2.25)
        self.assertEqual(building.tag, "building")
        self.assertEqual(building.get("id"), "building_1")
        self.assertEqual(building.get("renderConfig"), absolute)
        self.assertEqual((building.get("x"), building.get("z"), building.get("yaw"), building.get("y")),
                         ("12.5", "-8", "90", "2.25"))
        document.add_building("WorldOverhaul/config/buildings/shop/renderconfig.ini", 0, 0)
        document.add_building("local/renderconfig.ini", -1, 1)
        self.assertEqual([item.get("renderConfig") for item in document.root.findall("./buildings/building")],
                         [absolute, "WorldOverhaul/config/buildings/shop/renderconfig.ini",
                          "local/renderconfig.ini"])
        self.assertTrue(document.undo())
        self.assertEqual(document.root.findall("./buildings/building"), [])
        self.assertEqual(len(document.root.findall("./vegetation/tree")), 1)
        self.assertTrue(document.redo())
        self.assertEqual(len(document.root.findall("./buildings/building")), 3)
        with self.assertRaisesRegex(ValueError, "Building position"):
            document.add_building("shop.ini", 2001, 0)
        saved = self.root / "buildings.xml"
        document.save(saved)
        reread = ET.parse(saved).getroot().find("./buildings/building")
        self.assertEqual(reread.get("renderConfig"), absolute)

    def test_signal_placement_validation_duplicates_and_removal_guard(self):
        document = SceneDocument(self.game)
        rail = document.add_segment("railway", "track.ini", -40, 0, 40, 0)
        signal = document.add_signal(rail.get("id"), 12, "green", True)
        self.assertEqual(signal.tag, "signal")
        self.assertEqual(signal.attrib, {
            "id": "signal_1", "railway": rail.get("id"), "station": "12",
            "aspect": "green", "reverse": "true",
        })
        document.add_signal(rail.get("id"), 12, "red", False)
        with self.assertRaisesRegex(ValueError, "already exists"):
            document.add_signal(rail.get("id"), 12, "red", False)
        with self.assertRaisesRegex(ValueError, "existing railway"):
            document.add_signal("missing", 0)
        road = document.add_segment("road", "road.ini", 0, -20, 0, 20)
        with self.assertRaisesRegex(ValueError, "existing railway"):
            document.add_signal(road.get("id"), 0)
        with self.assertRaisesRegex(ValueError, "inside railway"):
            document.add_signal(rail.get("id"), 40)
        with self.assertRaisesRegex(ValueError, "aspect"):
            document.add_signal(rail.get("id"), 0, "yellow")
        with self.assertRaisesRegex(ValueError, "refers to it"):
            document.remove(rail)
        saved = self.root / "signals.xml"
        document.save(saved)
        reread = ET.parse(saved).getroot().find("./infrastructure/signal")
        self.assertEqual(reread.attrib, signal.attrib)

    def test_no_crossing_on_chained_guideway(self):
        document = SceneDocument(self.game)
        rail = document.add_segment("railway", "beam.ini", 0, -90, 0, -20, height=10, end_height=14)
        ET.SubElement(document.root.find("infrastructure"), "railway",
                      {"id": "extension", "after": rail.get("id"), "length": "80"})
        document.add_run("road", "road.ini", [((-30, 0), (30, 0))], 0, 0, widths={})
        self.assertIsNone(document.root.find("infrastructure/crossing"))

    def test_guideway_endpoint_heights_round_trip_and_keep_level_xml(self):
        document = SceneDocument(self.game)
        rising, falling = document.add_run("railway", "beam.ini", [
            ((-50, 0), (50, 0)), ((50, 10), (-50, 10)),
        ], 90, 10, heights=((10, 15), (16, 11)))
        level = document.add_segment("railway", "beam.ini", -50, 80, 50, 80, height=12, end_height=12)
        ground = document.add_segment("railway", "rail.ini", -50, 100, 50, 100)
        self.assertEqual([item.get("endHeight") for item in (rising, falling, level, ground)],
                         ["15", "11", None, None])
        self.assertEqual(falling.get("height"), "16")
        self.assertIsNone(ground.get("height"))
        path = self.root / "guideways.xml"
        document.save(path)
        reopened = SceneDocument(self.game)
        reopened.load(path)
        self.assertEqual([item.attrib for item, _ in reopened.segments()],
                         [item.attrib for item in (rising, falling, level, ground)])

    def test_invalid_endpoint_height_leaves_the_run_and_history_intact(self):
        document = SceneDocument(self.game)
        for kind, height, end_height in (("road", 0, 10), ("railway", 0, 12), ("railway", 10, 0),
                                         ("railway", 10, 100.1), ("railway", 10, float("nan"))):
            with self.subTest(kind=kind, height=height, end_height=end_height):
                with self.assertRaisesRegex(ValueError, "End height"):
                    document.add_run(kind, "beam.ini", [((-50, 0), (50, 0))], 0, height,
                                     end_height=end_height)
        pair = [((-50, 0), (50, 0)), ((-50, 10), (50, 10))]
        for heights in (((10, 12),), ((10, 12), (15, 101)), ((10, 12), (8,))):
            with self.subTest(heights=heights):
                with self.assertRaises(ValueError):
                    document.add_run("railway", "beam.ini", pair, 0, 0, heights=iter(heights))
        self.assertFalse(document.undo_available)
        self.assertFalse(document.dirty)
        self.assertIsNone(document.root.find("infrastructure"))

    def test_only_the_surface_span_gets_a_crossing_with_per_span_heights(self):
        document = SceneDocument(self.game)
        document.add_segment("road", "road.ini", -70, 0, 70, 0)
        _, surface = document.add_run("railway", "rail.ini",
                                      [((-20, -50), (-20, 50)), ((20, -50), (20, 50))],
                                      0, 0, heights=((10, 14), (0, None)), widths={})
        crossing, = document.root.findall("infrastructure/crossing")
        self.assertEqual(crossing.get("railway"), surface.get("id"))

    def test_sloped_upgrade_checks_both_ends_and_horizontal_arc_grade(self):
        document = SceneDocument(self.game)
        rail = document.add_segment("railway", "beam.ini", -30, 0, 30, 0, curve=180,
                                    height=17, end_height=10)
        too_high = Asset("Narrow height range", "height.ini", 15, min_height=11, max_grade=8)
        too_steep = Asset("Low grade limit", "grade.ini", 15, min_height=10, max_grade=7)
        replacement = Asset("Compatible bridge", "slope.ini", 15, min_height=10, max_grade=8)
        with self.assertRaisesRegex(ValueError, "at both ends"):
            document.upgrade(rail, "railway", too_high, {})
        with self.assertRaisesRegex(ValueError, "grade"):
            document.upgrade(rail, "railway", too_steep, {})
        self.assertFalse(document.undo_available)
        expected = rail.attrib | {"definition": "slope.ini"}
        self.assertTrue(document.upgrade(rail, "railway", replacement, {}))
        self.assertEqual(rail.attrib, expected)

    def test_chained_upgrade_uses_each_preceding_end_height(self):
        document = SceneDocument(self.game)
        first = document.add_segment("railway", "beam.ini", 0, -90, 0, -20, height=10, end_height=14)
        infrastructure = document.root.find("infrastructure")
        ET.SubElement(infrastructure, "railway", {
            "id": "middle", "after": first.get("id"), "endHeight": "17", "length": "60",
        })
        last = ET.SubElement(infrastructure, "railway", {
            "id": "last", "after": "middle", "length": "60",
        })
        narrow_range = Asset("Narrow height range", "height.ini", 15, max_height=16)
        replacement = Asset("Compatible bridge", "next.ini", 17, min_height=17, max_height=17)
        with self.assertRaisesRegex(ValueError, "at both ends"):
            document.upgrade(last, "railway", narrow_range, {})
        last.set("height", "14")
        with self.assertRaisesRegex(ValueError, "preceding railway's end height"):
            document.upgrade(last, "railway", replacement, {})
        del last.attrib["height"]
        self.assertFalse(document.undo_available)
        self.assertTrue(document.upgrade(last, "railway", replacement, {}))
        self.assertNotIn("height", last.attrib)
        self.assertNotIn("endHeight", last.attrib)

    def test_run_auto_crossings_both_orders_pairs_curves_and_levels(self):
        road_first = SceneDocument(self.game)
        road = road_first.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                                  checkpoint=False)[0]
        rail = road_first.add_run("railway", "rail.ini", [((0, -60), (0, 60))], 0, 0,
                                  widths={})[0]
        crossings = road_first.root.findall("./infrastructure/crossing")
        self.assertEqual(len(crossings), 1)
        self.assertEqual((crossings[0].get("road"), crossings[0].get("railway")),
                         (road.get("id"), rail.get("id")))
        self.assertEqual(road_first.root.find("./infrastructure/railway"), rail)

        rail_first = SceneDocument(self.game)
        rail = rail_first.add_run("railway", "rail.ini", [((0, -60), (0, 60))], 0, 0,
                                  widths={})[0]
        road = rail_first.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                                  widths={})[0]
        crossing = rail_first.root.find("./infrastructure/crossing")
        self.assertEqual((crossing.get("road"), crossing.get("railway")),
                         (road.get("id"), rail.get("id")))

        curved = SceneDocument(self.game)
        road = curved.add_run("road", "road.ini", [((-80, 0), (80, 0))], 45, 0,
                              checkpoint=False)[0]
        rails = curved.add_run("railway", "rail.ini", [((-20, -80), (-20, 80)),
                                                          ((20, -80), (20, 80))], 0, 0,
                               widths={})
        curve_crossings = curved.root.findall("./infrastructure/crossing")
        self.assertEqual(len(curve_crossings), 2)
        self.assertEqual({item.get("road") for item in curve_crossings}, {road.get("id")})
        self.assertEqual({item.get("railway") for item in curve_crossings}, {rail.get("id") for rail in rails})
        self.assertTrue(curved.undo())
        self.assertEqual(curved.root.findall("./infrastructure/crossing"), [])
        self.assertEqual(curved.root.findall("./infrastructure/railway"), [])
        self.assertTrue(curved.redo())
        self.assertEqual(len(curved.root.findall("./infrastructure/crossing")), 2)

        separated = SceneDocument(self.game)
        separated.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                          checkpoint=False)
        separated.add_run("railway", "rail.ini", [((20, -60), (20, 60))], 0, 8,
                          widths={})
        self.assertEqual(separated.root.findall("./infrastructure/crossing"), [])

        distant = SceneDocument(self.game)
        distant.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                        checkpoint=False)
        distant.add_run("railway", "rail.ini", [((100, -60), (100, 60))], 0, 0,
                        widths={})
        self.assertEqual(distant.root.findall("./infrastructure/crossing"), [])

        explicit_only = SceneDocument(self.game)
        explicit_only.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                              checkpoint=False)
        explicit_only.add_run("railway", "rail.ini", [((0, -60), (0, 60))], 0, 0)
        self.assertEqual(explicit_only.root.findall("./infrastructure/crossing"), [])

        full = SceneDocument(self.game)
        full.add_run("road", "road.ini", [((-60, 0), (60, 0))], 0, 0,
                      checkpoint=False)
        items = ET.SubElement(full.root, "buildings")
        for index in range(510):
            ET.SubElement(items, "building", {"id": f"item_{index}"})
        with self.assertRaisesRegex(ValueError, "including crossings"):
            full.add_run("railway", "rail.ini", [((0, -60), (0, 60))], 0, 0,
                         widths={})
        self.assertFalse(full.undo_available, "A rejected run must not add an undo checkpoint")
        self.assertEqual(full.root.findall("./infrastructure/railway"), [])


if __name__ == "__main__":
    unittest.main()
