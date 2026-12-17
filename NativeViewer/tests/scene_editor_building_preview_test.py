import sys
from pathlib import Path
import tempfile
import unittest

from PIL import Image

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_assets import Asset
from scene_editor_building_preview import building_preview_path, load_building_preview


class SceneEditorBuildingPreviewTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.game = Path(self.temp.name)
        self.folder = self.game / "media_soviet" / "workshop_wip" / "123" / "factory"
        self.folder.mkdir(parents=True)
        (self.folder / "renderconfig.ini").write_text("$TYPE_WORKSHOP\n", encoding="utf-8")
        self.asset = Asset("Factory", "media_soviet/workshop_wip/123/factory/renderconfig.ini")

    def tearDown(self):
        self.temp.cleanup()

    def test_reads_native_imagegui_png_and_fits_it_into_panel(self):
        path = self.folder / "imagegui.png"
        Image.new("RGBA", (640, 320), (80, 120, 100, 255)).save(path)
        self.assertEqual(building_preview_path(self.game, self.asset), path)
        preview = load_building_preview(self.game, self.asset, (320, 220))
        self.assertEqual(preview.size, (320, 220))
        self.assertEqual(preview.getpixel((160, 110)), (80, 120, 100))

    def test_accepts_imgpreview_dds_and_prefers_it_to_imagegui(self):
        imagegui = self.folder / "imagegui.png"
        Image.new("RGB", (8, 8), (1, 2, 3)).save(imagegui)
        dds = self.folder / "imgpreview.dds"
        Image.new("RGB", (8, 8), (4, 5, 6)).save(dds)
        self.assertEqual(building_preview_path(self.game, self.asset), dds)
        self.assertEqual(load_building_preview(self.game, self.asset).getpixel((160, 110)), (4, 5, 6))

    def test_missing_and_corrupt_previews_fall_back_cleanly(self):
        self.assertIsNone(load_building_preview(self.game, self.asset))
        path = self.folder / "imagegui.png"
        path.write_bytes(b"not an image")
        self.assertEqual(building_preview_path(self.game, self.asset), path)
        self.assertIsNone(load_building_preview(self.game, self.asset))


if __name__ == "__main__":
    unittest.main()
