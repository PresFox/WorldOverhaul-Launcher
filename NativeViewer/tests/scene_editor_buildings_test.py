import sys
from pathlib import Path
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_assets import Asset
from scene_editor_buildings import installed_buildings


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


def building(path: Path, model="main.nmf", material="main.mtl") -> Path:
    write(path.parent / model, "model")
    write(path.parent / material, "material")
    return write(path, f"$TYPE_WORKSHOP\nMODEL {model}\nMODEL_LOD2 distant.nmf 100\nMATERIAL {material}\nEND\n")


class SceneEditorBuildingsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.game = Path(self.temp.name)
        self.media = self.game / "media_soviet"

    def tearDown(self):
        self.temp.cleanup()

    def test_lists_valid_stock_and_workshop_assets_with_distinct_sources(self):
        stock = building(self.media / "cwc/buildings/coal_mine/renderconfig.ini")
        dlc = building(self.media / "dlc2/buildings/coal_mine/renderconfig.ini")
        subscribed = building(self.media / "workshop_subscribed/123456789/farm/renderconfig.ini")
        wip = building(self.media / "workshop_wip/9000000045/farm/renderconfig.ini")
        broken = write(self.media / "dlc3/buildings/missing/renderconfig.ini",
                       "$TYPE_WORKSHOP\nMODEL missing.nmf\nMATERIAL missing.mtl\n")
        malformed = write(self.media / "dlc4/buildings/no_model/renderconfig.ini",
                          "$TYPE_WORKSHOP\nMATERIAL main.mtl\n")
        # An unrelated copy outside the bounded source roots is deliberately ignored.
        unrelated = building(self.media / "autosave_backups/farm/renderconfig.ini")
        before = {path: path.read_bytes() for path in (stock, dlc, subscribed, wip, broken, malformed, unrelated)}

        assets = installed_buildings(self.game)
        values = {asset.value for asset in assets}
        self.assertEqual(values, {
            "media_soviet/cwc/buildings/coal_mine/renderconfig.ini",
            "media_soviet/dlc2/buildings/coal_mine/renderconfig.ini",
            "media_soviet/workshop_subscribed/123456789/farm/renderconfig.ini",
            "media_soviet/workshop_wip/9000000045/farm/renderconfig.ini",
        })
        self.assertTrue(all(isinstance(asset, Asset) for asset in assets))
        self.assertEqual(len({asset.label for asset in assets}), len(assets))
        self.assertTrue(any("Stock" in asset.label and "CWC" in asset.label for asset in assets))
        self.assertTrue(any("Stock" in asset.label and "DLC 2" in asset.label for asset in assets))
        self.assertTrue(any("123456789" in asset.label and "subscribed" in asset.label for asset in assets))
        self.assertTrue(any("9000000045" in asset.label and "WIP" in asset.label for asset in assets))
        self.assertEqual(before, {path: path.read_bytes() for path in before})

    def test_missing_installation_returns_empty_list(self):
        self.assertEqual(installed_buildings(self.game), [])
        self.assertEqual(installed_buildings(self.game / "missing"), [])


if __name__ == "__main__":
    unittest.main()
