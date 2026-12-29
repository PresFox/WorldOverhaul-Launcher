"""Run the editor's canvas tools through Tk without showing a window or opening C3D."""
import math
from pathlib import Path
import sys
import tempfile
import tkinter as tk
from types import SimpleNamespace
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor import Editor
from scene_editor_assets import Asset
from scene_editor_building_geometry_test import group, mesh
from scene_editor_map import View, paths


class SceneEditorTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = tk.Tk()
        self.root.withdraw()
        self.app = Editor(self.root, Path(self.temp.name), None)
        self.app.assets = {"tree": [Asset("Pine", "pine2")],
                           "road": [Asset("Road", "road.ini", width=8, parallel_spacing=8.5)],
                           "footpath": [Asset("Brick", "brick.ini", width=3), Asset("Mud", "mud.ini", width=3)],
                           "railway": [Asset("Track", "rail.ini", width=3, min_radius=40, parallel_spacing=3.5)]}
        self.app.widths = {"road.ini": 8, "rail.ini": 3}
        self.app.view = View(300, 900, 650)
        self.app.draw()

    def tearDown(self):
        self.app.doc.dirty = False
        self.app.close()
        self.temp.cleanup()

    def point(self, x, z, shift=False):
        u, v = self.app.view.screen(x, z)
        return SimpleNamespace(x=u, y=v, state=int(shift))

    def test_train_dialog_splits_wagons_and_applies_one_draft(self):
        from scene_editor import button, label
        from scene_editor_train_dialog import TrainDialog, EMPTY
        from scene_editor_trains import TrainScript

        doc = self.app.doc
        doc.add_segment("railway", "rail.ini", 0, -100, 0, 100)
        models = [TrainScript("engine.ini", "Freight", False, False, ()),
                  TrainScript("open.ini", "Open", True, True, ()),
                  TrainScript("closed.ini", "Covered", True, False, ())]
        def choose(widget, value):
            widget.set(value)
            widget.event_generate("<<ComboboxSelected>>")
            self.root.update()

        with patch("scene_editor_train_dialog.train_scripts", return_value=models), \
                patch("scene_editor_train_dialog.resources", return_value=["coal", "gravel"]):
            draft = TrainDialog(self.root, doc, button, label)
            draft.window.withdraw()
            self.root.update()
            self.assertFalse(doc.trains())
            choose(draft.panel.winfo_children()[0].grid_slaves(row=1, column=1)[0], "gravel")
            draft.add.invoke()
            def cell(row, column):
                return draft.rows.grid_slaves(row=row, column=column)[0]
            cell(1, 0).variable.set("3")
            draft.count_controls[0][1].invoke()
            choose(cell(2, 2), "coal")
            cell(2, 3).variable.set("50")
            draft.add.invoke()
            choose(cell(3, 2), EMPTY)
            self.assertFalse(doc.trains())
            draft.apply()
            self.assertTrue(draft.changed)
            train, = doc.trains()
            self.assertEqual(train.get("cargo"), "gravel")
            self.assertEqual([(w.get("count", "1"), w.get("cargo"), w.get("fill")) for w in train],
                             [("2", None, None), ("1", "coal", "0.5"), ("1", None, "0")])
            again = TrainDialog(self.root, doc, button, label)
            again.window.withdraw()
            again.apply()
            self.assertFalse(again.changed)
            self.assertTrue(doc.undo())
            self.assertFalse(doc.trains())

    def test_footpath_curves_upgrade_and_erase(self):
        app = self.app
        app.doc.add_segment("railway", "rail.ini", 0, -80, 0, 80)
        app.select("footpath")
        app.press(self.point(-60, 0))
        end = self.point(60, 0)
        end.delta = 120 * 6
        app.wheel(end)
        app.press(end)
        app.cancel()
        self.assertEqual(len(app.footpaths), 1)
        self.assertEqual(len(app.tracks), 1)
        self.assertFalse(app.roads)
        self.assertFalse(app.crossing_markers)
        self.assertIn("Paths 1", app.summary["text"])
        segment = app.doc.root.find("infrastructure/footpath")
        self.assertEqual(segment.get("curve"), "30")
        middle = self.point(*app.footpaths[segment.get("id")].at(0)[:2])
        app.select("upgrade")
        self.assertEqual(app.upgrade_kind, "footpath")
        app.upgrade_picker.current(1)
        app.choose_upgrade()
        app.press(middle)
        self.assertEqual(segment.get("definition"), "mud.ini")
        app.select("erase")
        app.press(middle)
        self.assertFalse(app.footpaths)
        self.assertEqual(len(app.tracks), 1)
        app.history()
        self.assertEqual(len(app.footpaths), 1)

    def test_start_camera_place_adjust_save_clear_preserves_film(self):
        import xml.etree.ElementTree as ET
        app = self.app
        shots = ET.SubElement(app.doc.root, "cameras", active="film")
        film = ET.SubElement(shots, "camera", id="film")
        ET.SubElement(film, "key", time="0", x="0", y="13", z="-20", lookX="0", lookY="11", lookZ="0")
        ET.SubElement(film, "key", time="4", x="20")
        before = ET.tostring(shots)
        app.doc.heights.fill(2)
        app.select("camera")
        app.press(self.point(-40, 30))
        app.cancel()
        self.assertIsNone(app.doc.start_camera())
        app.press(self.point(-40, 30))
        app.press(self.point(-40, 30))
        self.assertFalse(app.doc.undo_available)
        app.hover(self.point(5, 6))
        app.press(self.point(5, 6))
        self.assertTrue(app.canvas.find_withtag("camera"))
        start = app.doc.start_camera()
        self.assertEqual(start.find("key").get("y"), "24")
        self.assertEqual(start.find("key").get("lookY"), "14")
        self.assertEqual(shots.get("active"), "film")
        app.camera_tool.fields[2].set("40")
        app.camera_tool.apply.invoke()
        self.assertEqual(len(shots.findall("camera")), 2)
        self.assertEqual(start.find("key").get("fov"), "40")
        path = Path(self.temp.name) / "camera.xml"
        app.doc.save(path)
        app.doc.load(path)
        app.select("camera")
        self.assertEqual(app.camera_tool.fields[2].get(), "40")
        stage, override = app.draft()
        try:
            self.assertIsNone(override)
            self.assertEqual(ET.parse(Path(stage.name)/"preview.xml").find("cameras").get("start"), start.get("id"))
        finally:
            stage.cleanup()
        app.camera_tool.remove.invoke()
        self.assertIsNone(app.doc.start_camera())
        self.assertEqual(ET.tostring(app.doc.root.find("cameras")), before)
        app.history()
        self.assertIsNotNone(app.doc.start_camera())
        app.history(True)
        self.assertIsNone(app.doc.start_camera())

    def test_level_locks_first_height_across_drag_release_and_resamples_next_stroke(self):
        app = self.app
        doc = app.doc
        doc.heights[:] = [i/8 for i in range(513)]
        original = doc.heights.copy()
        app.select("level")
        first = self.point(-60.25, 7)
        first.delta = 120
        app.wheel(first)
        self.assertEqual(app.radius.get(), 26)
        self.assertEqual(app.view.zoom, 1)
        target = (256 - 60.25 * 512/300)/8
        self.assertIn(f"Centre {target:+.2f}", app.position["text"])
        app.press(first)
        app.drag(self.point(-20, 7))
        app.drag(self.point(35, 7))
        self.assertIn(f"Locked {target:+.2f}", app.position["text"])
        app.release(self.point(100, 7))
        for x in range(-60, 101):
            self.assertAlmostEqual(doc.height_at(x, 7), target, places=5)
        self.assertIsNone(app.level_height)
        self.assertIsNone(app.stroke)
        app.history()
        self.assertTrue((doc.heights == original).all())
        self.assertFalse(doc.undo_available)
        app.history(True)
        app.press(self.point(0, -80))
        app.release(self.point(60, -80))
        self.assertEqual(doc.height_at(60, -80), 32)
        self.assertAlmostEqual(doc.height_at(60, 7), target, places=5)

    def test_level_from_flat_ground_can_cut_a_hill_without_a_second_click(self):
        app = self.app
        app.select("level")
        app.doc.brush(50, 0, 14, 8)
        original = app.doc.heights.copy()
        self.assertGreater(original.max(), 7)
        app.press(self.point(-50, 0))
        self.assertFalse(app.doc.undo_available)
        app.drag(self.point(50, 0))
        app.release(None)
        self.assertEqual(app.doc.heights.max(), 0)
        app.history()
        self.assertTrue((app.doc.heights == original).all())
        self.assertFalse(app.doc.undo_available)

    def test_zero_water_and_shore_controls_follow_history(self):
        app = self.app
        app.doc.min_height = -160
        app.doc.heights[0, :2] = [-1, -.0000295]
        app.select("water")
        app.press(self.point(0, 0))
        self.assertIsNone(app.stroke)
        self.assertFalse(app.doc.undo_available)
        app.water_level.set("bad")
        app.apply_water()
        self.assertFalse(app.doc.undo_available)
        app.water_level.set("0")
        app.apply_water()
        self.assertEqual(app.doc.world.get("waterLevel"), "0")
        self.assertEqual(app.terrain.getpixel((0, 0)), (85, 151, 174))
        self.assertNotEqual(app.terrain.getpixel((1, 0)), (85, 151, 174))
        app.clear_shore.set(True)
        app.apply_water()
        self.assertEqual(app.doc.heights[1, 1], .5)
        app.history()
        self.assertEqual(app.doc.heights[1, 1], 0)
        app.water_level.set("-0,3")
        app.apply_water()
        self.assertEqual(app.doc.world.get("waterLevel"), "-0.3")
        app.history()
        self.assertEqual(app.water_level.get(), "0")
        app.history(True)
        self.assertEqual(app.water_level.get(), "-0.3")
        app.apply_water(remove=True)
        self.assertIsNone(app.doc.world.get("waterLevel"))

    def test_place_edit_refresh_and_remove_springs(self):
        app = self.app
        app.select_water_mode(True)
        p = self.point(-30, 40)
        app.spring_fields["flow"].set("7,5")
        app.spring_fields["speed"].set("12")
        app.spring_fields["warmup"].set("30")
        app.hover(p)
        app.press(p)
        app.press(self.point(75, 12))
        app.press(p)
        self.assertEqual(len(app.doc.springs()), 2)
        self.assertEqual(app.spring_index, 0)
        app.spring_fields["flow"].set("23")
        app.spring_apply.invoke()
        self.assertEqual([s.get("flow") for s in app.doc.springs()], ["23", "7.5"])
        self.assertEqual(app.doc.root.find("flowingWater").attrib, dict(speed="12", warmup="30"))
        app.spring_remove.invoke()
        self.assertEqual(len(app.doc.springs()), 1)
        app.history()
        self.assertEqual(len(app.doc.springs()), 2)
        app.select("erase")
        app.press(self.point(75, 12))
        self.assertEqual([s.get("flow") for s in app.doc.springs()], ["23"])
        app.select("water")
        app.press(p)
        path = Path(self.temp.name) / "springs.xml"
        app.doc.save(path)
        path.write_text(path.read_text(encoding="utf-8").replace('flow="23"', 'flow="45"')
                        .replace('speed="12"', 'speed="4"'), encoding="utf-8")
        result = []
        app.reload_from_disk(result.append)
        self.assertTrue(result[0]["ok"])
        self.assertIsNone(app.spring_index)
        app.press(p)
        self.assertEqual(app.spring_fields["flow"].get(), "45")
        self.assertEqual(app.spring_fields["speed"].get(), "4")
        app.spring_remove.invoke()
        self.assertIsNone(app.doc.root.find("flowingWater"))

    def test_imported_water_adjust_timing_without_editing_sources(self):
        app = self.app
        path = Path(self.temp.name) / "imported.xml"
        path.with_suffix(".water").write_bytes(b"unchanged")
        path.write_text('<scene><world size="2500"/><flowingWater initial="imported.water"/></scene>',
                        encoding="utf-8")
        app.open(path)
        app.view = View(2500, 900, 650)
        app.select_water_mode(True)
        self.assertIn("fixed", app.hint["text"])
        app.spring_fields["speed"].set("6")
        app.spring_apply.invoke()
        self.assertEqual(app.doc.root.find("flowingWater").attrib, dict(initial="imported.water", speed="6"))
        self.assertFalse(app.doc.springs())
        app.press(self.point(5, 6))
        self.assertEqual(len(app.doc.springs()), 1)
        app.spring_remove.invoke()
        self.assertFalse(app.doc.springs())
        self.assertEqual(app.doc.root.find("flowingWater").attrib, dict(initial="imported.water", speed="6"))
        self.assertEqual(path.with_suffix(".water").read_bytes(), b"unchanged")

    def test_paired_rail_wheel_clamps_inner_track_and_continues(self):
        app = self.app
        app.select("railway")
        app.parallel.set(True)
        app.toggle_pair()
        self.assertEqual(app.separation.get(), "3.5")
        app.press(self.point(0, -30))
        end = self.point(0, 0)
        end.delta = 120 * 20
        app.wheel(end)
        self.assertEqual(app.view.zoom, 1)
        self.assertIn("limit", app.position["text"])
        self.assertEqual(len(app.canvas.find_withtag("cursor")), 6)
        initial = app.line_plan((0, 0))
        end.delta = -120
        app.wheel(end)
        self.assertLess(app.turn.get(), initial.bend)
        end.delta = 120
        app.wheel(end)
        app.press(end)
        rails = list(paths(app.doc))
        self.assertEqual(len(rails), 2)
        self.assertTrue(app.spacing_box.instate(["disabled"]))
        for element, _ in rails:
            radius = float(element.get("length")) / math.radians(float(element.get("curve")))
            self.assertGreaterEqual(radius, 40)
        for a, b in zip(rails[0][1], rails[1][1]):
            self.assertAlmostEqual(math.dist(a, b), 3.5, places=5)
        app.straight()
        app.press(self.point(0, 30))
        extension = list(paths(app.doc))[2:]
        self.assertEqual(len(extension), 2)
        for (_, previous), (_, added) in zip(rails, extension):
            self.assertLess(math.dist(previous[-1], added[0]), 1e-5)
        app.history()
        self.assertEqual(len(list(paths(app.doc))), 2)
        self.assertIsNone(app.start_yaw)
        self.assertTrue(app.spacing_box.instate(["!disabled"]))
        app.history()
        self.assertFalse(list(paths(app.doc)))
        app.history(True)
        self.assertEqual(len(list(paths(app.doc))), 2)

    def test_road_pair_validation_and_zoom(self):
        app = self.app
        app.select("road")
        app.parallel.set(True)
        app.toggle_pair()
        app.separation.set("9,5")
        app.press(self.point(148, 0))
        app.press(self.point(148, 50))
        self.assertIn("inside", app.message["text"])
        self.assertFalse(list(paths(app.doc)))
        self.assertFalse(app.doc.undo_available)
        app.cancel()
        app.press(self.point(0, 0))
        event = self.point(0, 40)
        event.delta = 120
        event.state = 4
        app.wheel(event)
        self.assertGreater(app.view.zoom, 1)
        self.assertEqual(app.turn.get(), 0)
        app.press(event)
        (a, first), (b, second) = list(paths(app.doc))
        self.assertEqual((a.tag, b.tag), ("road", "road"))
        self.assertAlmostEqual(math.dist(first[0], second[0]), 9.5)
        app.cancel()
        event.state = 0
        app.wheel(event)
        self.assertGreater(app.view.zoom, 1.2)

    def station(self, rail="RAIL", height=0):
        folder = Path(self.temp.name) / "media_soviet/cwc/buildings/station"
        folder.mkdir(parents=True)
        config = folder / "renderconfig.ini"
        config.write_text("MODEL main.nmf\nMATERIAL main.mtl\n")
        (folder / "main.mtl").touch()
        (folder / "main.nmf").write_bytes(mesh(group(
            [(-10, -2, -6), (10, 0, -6), (10, 8, 6), (-10, 5, 6)], [0, 1, 2, 0, 2, 3])))
        lines = [f"$INFRASTRUCTURE.CONNECTIONS\n$TYPE {rail}"]
        for side in (-1, 1):
            for z in (-2, 2):
                lines.append(f"$CONNECTION_ALLOWPASS {side*10} {height} {z} {side*8} {height} {z}")
        (folder / "building.ini").write_text("\n".join(lines + ["$INFRASTRUCTURE.CONNECTIONS_ADD"]))
        return config

    def test_building_picker_thumbnail_rotated_placement_and_roof_scale(self):
        from PIL import Image
        from tkinter import ttk

        app = self.app
        config = self.station()
        Image.new("RGB", (64, 64), "green").save(config.with_name("imgpreview.png"))
        app.select("building")
        app.choose_building()
        def contents(widget):
            for child in widget.winfo_children():
                yield child
                yield from contents(child)
        dialog = next(c for c in self.root.winfo_children() if isinstance(c, tk.Toplevel))
        entry = next(c for c in contents(dialog) if isinstance(c, ttk.Entry))
        image = next(c for c in contents(dialog) if isinstance(c, tk.Label) and c["image"])
        self.assertTrue(image["image"])
        entry.insert(0, "missing")
        self.assertFalse(image["image"])
        entry.delete(0, "end")
        self.assertTrue(image["image"])
        next(c for c in contents(dialog) if isinstance(c, tk.Button) and c["text"] == "Select building").invoke()
        self.assertIn("8.0 m high", app.building_label["text"])
        app.rotation.set(90)
        centre = self.point(9, -15)
        app.hover(centre)
        def polygon(items):
            return app.canvas.coords(next(i for i in items if app.canvas.type(i) == "polygon"))
        ghost = polygon(app.canvas.find_withtag("cursor"))
        app.press(centre)
        self.assertEqual(polygon(app.items), ghost)
        for zoom in (1, 2):
            app.view.zoom = zoom
            app.draw()
            coords = polygon(app.items)
            self.assertAlmostEqual(max(coords[::2]) - min(coords[::2]), app.view.scale * 12)
            self.assertAlmostEqual(max(coords[1::2]) - min(coords[1::2]), app.view.scale * 20)
            label = next(i for i in app.canvas.find_withtag("roof") if app.canvas.type(i) == "text")
            self.assertEqual(app.canvas.itemcget(label, "text"), "8 m")
            self.assertLess(math.dist(app.canvas.coords(label), app.view.screen(9, -15)), 1e-6)

    def test_station_departure_and_pair_through_rotated_platforms(self):
        app = self.app
        app.doc.add_building(str(self.station()), 9, -15, 90)
        app.select("railway")
        self.assertEqual(len(app.sockets), 4)
        app.snap.set(False)
        app.toggle_snap()
        self.assertFalse(app.sockets)
        app.snap.set(True)
        app.toggle_snap()
        app.press(self.point(7.1, -5))
        self.assertLess(math.dist(app.anchor, (7, -5)), 1e-6)
        self.assertIsNone(app.socket_at(app.cursor_point(self.point(7, -5))))
        app.press(self.point(10, 40))
        _, line = next(paths(app.doc))
        self.assertAlmostEqual(line[-1][0], 7)
        self.assertGreater(line[-1][1], 40)
        app.history()
        app.parallel.set(True)
        app.toggle_pair()
        self.assertEqual(len(app.sockets), 2)
        app.press(self.point(9, -5))
        self.assertEqual(float(app.separation.get()), 4)
        app.press(self.point(9, -25))
        self.assertIsNone(app.anchor)
        self.assertEqual(len(list(paths(app.doc))), 2)
        app.history()
        self.assertFalse(list(paths(app.doc)))
        app.history(True)
        scene = Path(self.temp.name) / "through.xml"
        app.doc.save(scene)
        app.doc.load(scene)
        for x, (_, points) in zip((7, 11), sorted(paths(app.doc), key=lambda row: row[1][0][0])):
            self.assertLess(math.dist(points[0], (x, -5)), 1e-5)
            self.assertLess(math.dist(points[-1], (x, -25)), 1e-5)

    def test_approach_fits_platform_radius_and_free_pair_spacing(self):
        app = self.app
        app.doc.add_building(str(self.station()), 0, 0)
        app.select("railway")
        app.press(self.point(-20, 12))
        app.press(self.point(-10, 2))
        self.assertIn("too tight", app.message["text"])
        self.assertFalse(list(paths(app.doc)))
        app.cancel()
        app.parallel.set(True)
        app.toggle_pair()
        app.press(self.point(-70, 60))
        app.press(self.point(-10, 0))
        self.assertIsNone(app.anchor)
        rails = list(paths(app.doc))
        self.assertEqual(len(rails), 2)
        for z, (element, points) in zip((-2, 2), sorted(rails, key=lambda row: row[1][-1][1])):
            self.assertAlmostEqual(abs(float(element.get("curve"))), 90)
            self.assertLess(math.dist(points[-1], (-10, z)), 1e-4)

    def test_raised_station_compatibility_and_clear_span(self):
        app = self.app
        app.doc.add_building(str(self.station("MONORAIL", 12)), 0, 0, y=1)
        app.select("railway")
        self.assertFalse(app.sockets)
        app.assets["railway"].append(Asset("Beam", "beam.ini", 10, 4, 50, 5, 10, 35, ("MONORAIL",), 12))
        app.choose_asset(1)
        self.assertEqual(len(app.sockets), 4)
        app.press(self.point(-10, 2))
        app.press(self.point(10, 2))
        beam, _ = next(paths(app.doc))
        self.assertEqual(float(beam.get("height")), 13)
        self.assertEqual(beam.get("pillars"), "none")
        # A free run at 10 m climbs to the 13 m platform over its last span.
        app.beam_start.set("10")
        app.beam_end.set("10")
        app.press(self.point(-100, 2))
        app.press(self.point(-60, 2))
        app.hover(self.point(-10, 2))
        self.assertIn("+6.00%", app.position["text"])
        app.press(self.point(-10, 2))
        self.assertIsNone(app.anchor)
        approach, _ = list(paths(app.doc))[-1]
        self.assertEqual((approach.get("height"), approach.get("endHeight")), ("10", "13"))

    def test_sloped_beam_matches_tower_and_checks_short_approach(self):
        app = self.app
        config = str(self.station("MONORAIL", 10))
        app.doc.add_building(config, -70, 0)
        app.doc.add_building(config, 70, 0, y=11.75)
        app.assets["railway"].append(Asset("Beam", "beam.ini", 10, 4, 50, 5, 10, 35, ("MONORAIL",), 12))
        app.select("railway")
        self.assertFalse(app.beam_panel.winfo_manager())
        app.choose_asset(1)
        self.assertEqual(app.beam_panel.winfo_manager(), "pack")
        app.press(self.point(-60, 2))
        self.assertTrue(app.start_box.instate(["disabled"]))
        app.beam_end.set("21,75")
        app.press(self.point(35, 2))
        self.assertIn("97.92 m", app.message["text"])
        self.assertFalse(list(paths(app.doc)))
        app.beam_end.set("10")
        app.hover(self.point(60, 2))
        self.assertIn("21.75 m", app.position["text"])
        self.assertEqual(app.end_box.get(), "21.75")
        app.leave_canvas(None)
        self.assertEqual(app.end_box.get(), "10")
        app.press(self.point(60, 2))
        self.assertIsNone(app.anchor)
        beam, _ = next(paths(app.doc))
        self.assertEqual((beam.get("height"), beam.get("endHeight")), ("10", "21.75"))
        app.history()
        self.assertFalse(list(paths(app.doc)))
        app.history(True)
        app.choose_asset(0)
        self.assertFalse(app.beam_panel.winfo_manager())

    def test_manual_beam_grade_and_saved_endpoints(self):
        app = self.app
        app.assets["railway"].append(Asset("Beam", "beam.ini", 10, 4, 50, 5, 10, 35, ("MONORAIL",), 12))
        app.select("railway")
        app.choose_asset(1)
        app.press(self.point(0, -120))
        app.beam_end.set("nan")
        app.press(self.point(0, -20))
        self.assertFalse(list(paths(app.doc)))
        app.beam_end.set("22")
        app.press(self.point(0, -20))
        self.assertEqual(float(app.beam_start.get()), 22)
        app.press(self.point(0, 0))
        second, _ = list(paths(app.doc))[-1]
        self.assertEqual(second.get("height"), "22")
        self.assertNotIn("endHeight", second.attrib)
        app.cancel()
        xml = Path(self.temp.name) / "slope.xml"
        app.doc.save(xml)
        app.doc.load(xml)
        app.select("railway")
        app.press(self.point(.1, .1))
        self.assertEqual(app.rail_level, 22)
        app.beam_end.set("10")
        app.press(self.point(0, 100))
        last, _ = list(paths(app.doc))[-1]
        self.assertEqual((last.get("height"), last.get("endHeight")), ("22", "10"))

    def test_parallel_grade_uses_shorter_track_on_curve(self):
        app = self.app
        app.assets["railway"].append(Asset("Beam", "beam.ini", 10, 4, 50, 5, 10, 35, ("MONORAIL",), 12))
        app.select("railway")
        app.choose_asset(1)
        app.parallel.set(True)
        app.toggle_pair()
        app.turn.set(90)
        app.beam_end.set("21.2")
        app.press(self.point(-60, 0))
        app.press(self.point(0, 60))
        self.assertIn("exceeds 12%", app.message["text"])
        self.assertFalse(list(paths(app.doc)))
        app.beam_end.set("20")
        app.press(self.point(0, 60))
        self.assertEqual([e.get("endHeight") for e, _ in paths(app.doc)], ["20", "20"])

    def test_station_approach_needs_level_ground_and_skips_tunnels(self):
        app = self.app
        app.doc.add_building(str(self.station()), 0, 0)
        app.doc.brush(-10, 2, 5, 3)
        app.select("railway")
        app.press(self.point(-10, 2))
        app.press(self.point(-80, 2))
        self.assertIn("Level the ground", app.message["text"])
        self.assertFalse(list(paths(app.doc)))
        app.cancel()
        app.doc.level((-10, 2), (-10, 2), 5, 0)
        app.press(self.point(-10, 2))
        app.press(self.point(-80, 2))
        self.assertEqual(len(list(paths(app.doc))), 1)
        app.cancel()
        config = Path(app.doc.root.find("buildings/building").get("renderConfig"))
        config.with_name("building.ini").write_text("$CONNECTION_RAIL -10 -12 2 -8 -12 2\n")
        app.draw()
        self.assertFalse(app.sockets)

    def test_building_and_signals_on_curved_track_save_reopen_and_erase(self):
        app = self.app
        app.select("building")
        target = self.point(24, 30)
        app.press(target)
        self.assertFalse(app.doc.undo_available)
        folder = Path(self.temp.name) / "media_soviet/cwc/buildings/mock_hall"
        folder.mkdir(parents=True)
        (folder / "main.nmf").touch()
        (folder / "main.mtl").touch()
        config = folder / "renderconfig.ini"
        config.write_text("MODEL main.nmf\nMATERIAL main.mtl\n")
        with patch("scene_editor.filedialog.askopenfilename", return_value=str(config)):
            app.browse_building()
        target.delta = -120
        app.wheel(target)
        app.press(target)
        app.drag(self.point(35, 40))
        self.assertEqual(len(app.doc.root.findall("buildings/building")), 1)
        self.assertEqual(app.doc.root.find("buildings/building").get("yaw"), "345")
        app.select("railway")
        app.press(self.point(-60, -45))
        app.turn.set(-90)
        app.press(self.point(60, -45))
        app.select("signal")
        app.press(self.point(100, 100))
        self.assertIsNone(app.doc.root.find("infrastructure/signal"))
        key, track = next(iter(app.tracks.items()))
        x, z, yaw = track.at(9.45)
        near = self.point(x + math.cos(yaw), z - math.sin(yaw))
        app.hover(near)
        self.assertIn(key, app.position["text"])
        app.press(near)
        app.press(near)
        self.assertIn("already exists", app.message["text"])
        app.reverse.set(True)
        app.aspect.set("green")
        app.press(near)
        saved = Path(self.temp.name) / "placed.xml"
        app.doc.save(saved)
        app.open(saved)
        app.view = View(300, 900, 650)
        app.select("erase")
        signals = app.doc.root.findall("infrastructure/signal")
        self.assertEqual([(s.get("railway"), s.get("aspect"), s.get("reverse")) for s in signals],
                         [(key, "red", "false"), (key, "green", "true")])
        self.assertAlmostEqual(float(signals[0].get("station")), 9.45, places=5)
        app.press(self.point(*track.at(-20)[:2]))
        self.assertIn("refers to it", app.message["text"])
        app.press(target)
        self.assertIsNone(app.doc.root.find("buildings/building"))
        for sign in (-1, 1):
            u, v = app.view.screen(x, z)
            app.press(SimpleNamespace(x=u+sign*13*math.cos(yaw), y=v+sign*13*math.sin(yaw), state=0))
        self.assertIsNone(app.doc.root.find("infrastructure/signal"))
        app.press(self.point(*track.at(-20)[:2]))
        self.assertFalse(list(paths(app.doc)))
        self.assertEqual(float(app.doc.heights.min()), 0)
        self.assertEqual(float(app.doc.heights.max()), 0)

    def test_draw_rail_adds_level_crossing_and_erase_can_remove_it(self):
        app = self.app
        app.select("road")
        app.press(self.point(-60, 0))
        app.press(self.point(60, 0))
        app.select("railway")
        app.press(self.point(0, -50))
        app.turn.set(30)
        app.press(self.point(0, 50))
        self.assertIn("Crossings 1", app.summary["text"])
        app.history()
        self.assertIsNone(app.doc.root.find("infrastructure/crossing"))
        app.history(True)
        app.select("erase")
        track = next(iter(app.tracks.values()))
        app.press(self.point(*track.at(0)[:2]))
        self.assertIsNone(app.doc.root.find("infrastructure/crossing"))
        self.assertEqual(len(list(paths(app.doc))), 2)

    def test_double_track_crossing_has_one_marker_and_erases_in_one_step(self):
        app = self.app
        app.widths["rail.ini"] = 1.8
        app.doc.add_run("road", "road.ini", [((-90, 0), (90, 0))], 0, 0, widths=app.widths)
        app.doc.add_run("railway", "rail.ini", [((x, -100), (x, 100)) for x in (-2.9, 2.9)], 0, 0, widths=app.widths)
        app.select("erase")
        self.assertIn("Crossings 1", app.summary["text"])
        self.assertEqual(len(app.crossing_markers), 1)
        app.press(self.point(0, 0))
        self.assertFalse(app.doc.root.findall("infrastructure/crossing"))
        self.assertIn("Crossings 0", app.summary["text"])
        app.history()
        self.assertEqual(len(app.doc.root.findall("infrastructure/crossing")), 2)
        self.assertIn("Crossings 1", app.summary["text"])

    def test_upgrade_at_crossing_picks_only_selected_network_and_nearest_track(self):
        app = self.app
        app.assets["road"].append(Asset("Asphalt", "asphalt.ini", width=9))
        app.assets["railway"].append(Asset("Wood", "wood.ini", width=3))
        app.widths.update({"asphalt.ini": 9, "wood.ini": 3})
        app.doc.add_run("road", "road.ini", [((-90, 0), (90, 0))], 0, 0, widths=app.widths)
        app.doc.add_run("railway", "rail.ini", [((x, -100), (x, 100)) for x in (-2, 2)], 0, 0, widths=app.widths)
        app.select("upgrade")
        for kind in ("road", "railway"):
            app.select_upgrade(kind)
            app.upgrade_picker.current(1)
            app.choose_upgrade()
            app.hover(self.point(2, 0))
            self.assertTrue(app.canvas.find_withtag("cursor"))
            app.press(self.point(2, 0))
        net = app.doc.root.find("infrastructure")
        self.assertEqual(net.find("road").get("definition"), "asphalt.ini")
        self.assertEqual([r.get("definition") for r in net.findall("railway")], ["rail.ini", "wood.ini"])
        self.assertEqual(len(net.findall("crossing")), 2)
        app.press(self.point(2, 0))
        self.assertIn("already", app.message["text"])
        app.history()
        self.assertEqual([r.get("definition") for r in app.doc.root.findall("infrastructure/railway")],
                         ["rail.ini", "rail.ini"])
        self.assertEqual(app.doc.root.find("infrastructure/road").get("definition"), "asphalt.ini")

    def test_upgrade_junction_and_tight_bend(self):
        app = self.app
        app.assets["road"].append(Asset("Asphalt", "asphalt.ini", width=9))
        app.doc.add_run("road", "road.ini", [((0, -100), (0, 100))], 0, 0, widths=app.widths)
        app.doc.add_run("road", "road.ini", [((-100, 0), (0, 0))], 0, 0, widths=app.widths)
        app.doc.add_segment("railway", "narrow.ini", 50, 0, 80, 0, 90)
        app.select("upgrade")
        app.upgrade_picker.current(1)
        app.choose_upgrade()
        app.press(self.point(0, 0))
        j = app.doc.root.find("infrastructure/junction")
        self.assertEqual((j.get("definition"), j.get("green")), ("asphalt.ini", "main"))
        self.assertFalse(any(isinstance(w, tk.Toplevel) for w in self.root.winfo_children()))
        app.select_upgrade("railway")
        app.press(self.point(*next(iter(app.tracks.values())).at(0)[:2]))
        self.assertIn("radius", app.message["text"])
        self.assertEqual(app.doc.root.find("infrastructure/railway").get("definition"), "narrow.ini")
        app.press(self.point(140, 140))
        self.assertIn("railway", app.message["text"])

    def test_draw_road_junction_and_edit_light_dialog(self):
        app = self.app
        app.select("road")
        for start, end in [((0, -100), (0, 100)), ((-80, 0), (-3, 0))]:
            app.press(self.point(*start))
            app.press(self.point(*end))
            app.cancel()
        j, = app.doc.root.findall("infrastructure/junction")
        self.assertEqual(j.get("type"), "T")
        self.assertFalse(app.suggestions)
        self.assertEqual(len(app.junction_buttons), 1)

        def find(parent, title):
            for w in parent.winfo_children():
                if w.winfo_class() in ("Button", "Radiobutton", "Checkbutton") and w["text"] == title:
                    return w
                if (found := find(w, title)) is not None:
                    return found

        app.press(self.point(0, 0))
        find(self.root, "Side road green").invoke()
        find(self.root, "Cancel").invoke()
        self.assertEqual(j.get("green"), "main")
        app.press(self.point(0, 0))
        find(self.root, "Side road green").invoke()
        find(self.root, "Apply").invoke()
        self.assertEqual(j.get("green"), "side")
        app.press(self.point(0, 0))
        find(self.root, "Traffic lights").invoke()
        self.assertEqual(str(find(self.root, "All red")["state"]), "disabled")
        find(self.root, "Apply").invoke()
        self.assertNotIn("green", j.attrib)
        self.assertEqual(j.get("trafficLights"), "false")
        app.history()
        self.assertEqual(app.doc.root.find("infrastructure/junction").get("green"), "side")
        app.select("erase")
        app.press(self.point(0, 0))
        self.assertIsNone(app.doc.root.find("infrastructure/junction"))

    def test_legacy_marker_cancel_then_create(self):
        app = self.app
        app.doc.add_segment("road", "road.ini", 0, -100, 0, 100)
        app.doc.add_segment("road", "road.ini", -100, 0, 100, 0)
        app.select("road")
        self.assertEqual(len(app.suggestions), 1)
        for title in ("Cancel", "Create junction"):
            self.assertIsNone(app.doc.root.find("infrastructure/junction"))
            app.press(self.point(0, 0))
            window = next(w for w in self.root.winfo_children() if isinstance(w, tk.Toplevel))
            panel = window.winfo_children()[0]
            row = panel.winfo_children()[-1]
            next(w for w in row.winfo_children() if w["text"] == title).invoke()
        self.assertEqual(app.doc.root.find("infrastructure/junction").get("type"), "X")
        self.assertFalse(app.suggestions)
        app.history()
        self.assertEqual(len(app.suggestions), 1)

    def test_mixed_brush_selection_wheel_and_grouped_undo(self):
        app = self.app
        app.assets["tree"].append(Asset("Poplar", "topol"))
        app.select_tree_mode("Brush")
        app.choose_tree_mix()
        window = next(w for w in self.root.winfo_children() if isinstance(w, tk.Toplevel))

        def descendants(widget):
            for child in widget.winfo_children():
                yield child
                yield from descendants(child)

        checkboxes = [w for w in descendants(window) if isinstance(w, tk.Checkbutton)]
        accept = next(w for w in descendants(window) if isinstance(w, tk.Button) and w["text"].startswith("Use"))
        checkboxes[0].invoke()
        self.assertEqual(accept["state"], "disabled")
        for box in checkboxes:
            box.invoke()
        accept.invoke()
        self.assertEqual(app.tree_species(), ("pine2", "topol"))
        event = self.point(0, 0)
        event.delta = 120
        app.wheel(event)
        self.assertEqual(app.tree_radius.get(), 37)
        self.assertEqual(app.view.zoom, 1)
        event.state = 4
        app.wheel(event)
        self.assertGreater(app.view.zoom, 1)
        app.press(self.point(-60, 0))
        app.drag(self.point(60, 0))
        app.release(None)
        before = [(e.get("type"), x, z) for e, x, z in app.doc.trees()]
        self.assertGreater(len(before), 200)
        self.assertEqual({name for name, x, z in before}, {"pine2", "topol"})
        app.history()
        self.assertFalse(app.doc.tree_count())
        app.history(True)
        self.assertEqual(before, [(e.get("type"), x, z) for e, x, z in app.doc.trees()])
        app.choose_asset(0)
        self.assertEqual(app.tree_species(), ("pine2",))

    def test_tree_line_two_clicks_extend_shift_snap_and_undo(self):
        app = self.app
        app.select_tree_mode("Line")
        app.press(self.point(0, 0))
        app.hover(self.point(24, 2, shift=True))
        self.assertIn("4 trees", app.position["text"])
        self.assertFalse(app.doc.undo_available)
        app.press(self.point(24, 2, shift=True))
        trees = list(app.doc.trees())
        self.assertEqual(len(trees), 4)
        self.assertTrue(all(abs(z) < .001 for _, x, z in trees))
        app.press(self.point(48, 0))
        self.assertEqual([x for _, x, _ in app.doc.trees()], [0, 8, 16, 24, 32, 40, 48])
        app.cancel()
        app.history()
        self.assertEqual(app.doc.tree_count(), 4)
        app.history()
        self.assertEqual(app.doc.tree_count(), 0)
        app.press(self.point(35, 40))
        app.cancel()
        self.assertEqual(app.doc.tree_count(), 0)

    def test_erase_brush_sweeps_between_events_and_only_removes_planted_trees(self):
        app = self.app
        app.doc.add_segment("road", "road.ini", 0, -80, 0, 80)
        app.doc.add_building("station.ini", 20, 0)
        app.doc.add_trees([(-40, 0, "pine"), (0, 9.9, "oak"), (40, 0, "pine"),
                           (0, 10.1, "oak"), (60, 0, "pine")], checkpoint=False)
        app.select_erase_mode("Tree brush")
        app.tree_radius.set(10)
        start, end = self.point(-40, 0), self.point(40, 0)
        app.press(start)
        app.drag(end)
        self.assertEqual(app.erase_count, 3)
        app.cancel()
        app.release(end)
        self.assertEqual(app.doc.tree_count(), 5)
        self.assertFalse(app.doc.undo_available)
        # A quick flick can have only a press and a release.
        app.press(start)
        app.release(end)
        self.assertEqual([(x, z) for _, x, z in app.doc.trees()], [(0, 10.1), (60, 0)])
        self.assertEqual(len(app.roads), 1)
        self.assertIsNotNone(app.doc.root.find("buildings/building"))
        app.history()
        self.assertEqual(app.doc.tree_count(), 5)
        self.assertFalse(app.doc.undo_available)
        app.history(True)
        self.assertEqual(app.doc.tree_count(), 2)
        app.select_erase_mode("Single item")
        app.press(self.point(60, 0))
        self.assertEqual(app.doc.tree_count(), 1)

    def test_eraser_on_large_forest_preserves_groves_and_grass(self):
        from xml.etree import ElementTree as ET
        app = self.app
        vegetation = ET.SubElement(app.doc.root, "vegetation")
        ET.SubElement(vegetation, "grove", id="g", type="pine", radius="25", count="4")
        ET.SubElement(vegetation, "grass", id="grass", radius="25")
        app.doc.add_trees(((i%100-50, i//100-50, "pine") for i in range(10000)), checkpoint=False)
        app.select_erase_mode("Tree brush")
        self.assertLess(len(app.canvas.find_all()), 1000)
        event = self.point(0, 0)
        event.delta = 120
        app.tree_radius.set(70)
        app.wheel(event)
        self.assertEqual(app.tree_radius.get(), 72)
        app.press(event)
        app.release(event)
        self.assertEqual(app.doc.tree_count(), 4)
        self.assertEqual([e.tag for e in vegetation], ["grove", "grass"])
        app.press(event)
        app.release(event)
        app.history()
        self.assertEqual(app.doc.tree_count(), 10004)
        self.assertFalse(app.doc.undo_available)

    def test_draw_save_and_preview_draft(self):
        app = self.app
        app.select("tree")
        app.press(self.point(5, 6))
        app.drag(self.point(30, 6))
        app.release(None)
        self.assertEqual(len(list(app.doc.trees())), 4)
        app.history()
        self.assertFalse(list(app.doc.trees()))
        app.history(True)
        app.select("erase")
        app.press(self.point(5, 6))
        self.assertEqual(len(list(app.doc.trees())), 3)
        for tool, sign in [("raise", 1), ("lower", -1)]:
            app.select(tool)
            app.press(self.point(sign*50, 0))
            app.release(None)
        self.assertGreater(app.doc.heights.max(), 0)
        self.assertLess(app.doc.heights.min(), 0)
        for kind, z in [("road", 40), ("railway", -40)]:
            app.select(kind)
            app.turn.set(40)
            app.press(self.point(-60, z))
            app.press(self.point(60, z))
            app.cancel()
        dest = Path(self.temp.name) / "scene.xml"
        app.doc.save(dest)
        app.open(dest)
        self.assertEqual([e.tag for e, _ in paths(app.doc)], ["road", "railway"])
        self.assertEqual(len(list(app.doc.trees())), 3)
        data = dest.read_bytes()
        stage, camera = app.draft()
        with stage as folder:
            self.assertTrue((Path(folder) / "preview.xml").is_file())
            self.assertLess(camera["pitch"], 0)
        self.assertEqual(data, dest.read_bytes())
        self.assertFalse(app.doc.dirty)

    def test_zoom_bend_and_sample(self):
        app = self.app
        view = app.view
        u, v = view.screen(20, 35)
        view.zoom_at(u, v, 3)
        self.assertLess(math.dist(view.world(u, v), (20, 35)), .001)
        app.doc.add_segment("road", "a.ini", -10, 0, 10, 0, curve=90)
        road, points = next(paths(app.doc))
        self.assertGreater(points[len(points)//2][1], 0)
        self.assertLess(math.dist(points[-1], (10, 0)), .001)
        app.doc.dirty = False
        app.example()
        self.assertIsNone(app.doc.path)
        self.assertGreater(len(list(app.doc.trees())), 10)
        self.assertGreater(app.doc.heights.max(), 5)
        for tree, x, z in app.doc.trees():
            height = app.doc.heights[round((.5-z/app.doc.size)*512), round((.5+x/app.doc.size)*512)]
            self.assertGreater(height, float(app.doc.world.get("waterLevel")), tree.get("id"))


if __name__ == "__main__":
    unittest.main()
