"""Run the editor's canvas tools through Tk without showing a window or opening C3D."""
import math
from pathlib import Path
import sys
import tempfile
import tkinter as tk
from types import SimpleNamespace
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor import Editor
from scene_editor_assets import Asset
from scene_editor_map import View, paths


class SceneEditorTest(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.root = tk.Tk()
        self.root.withdraw()
        self.app = Editor(self.root, Path(self.temp.name), None)
        self.app.assets = {"tree": [Asset("Pine", "pine2")], "road": [Asset("Road", "road.ini")],
                           "railway": [Asset("Track", "rail.ini")]}
        self.app.view = View(300, 900, 650)
        self.app.draw()

    def tearDown(self):
        self.app.doc.dirty = False
        self.app.close()
        self.temp.cleanup()

    def point(self, x, z, shift=False):
        u, v = self.app.view.screen(x, z)
        return SimpleNamespace(x=u, y=v, state=int(shift))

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
