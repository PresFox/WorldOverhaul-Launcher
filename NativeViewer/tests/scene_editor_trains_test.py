import sys
from pathlib import Path
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_trains import TrainScript, inspect_script, resources, train_scripts


LOCO = "$TYPE VEHICLETYPE_RAIL_LOCOMOTIVE\n"
WAGON = "$TYPE VEHICLETYPE_RAIL_VAGON\n"


def vehicle(folder: Path, text: str) -> Path:
    folder.mkdir(parents=True)
    (folder / "main.nmf").touch()
    (folder / "material.mtl").touch()
    script = folder / "script.ini"
    script.write_text(text, encoding="utf-8-sig")
    return script


class SceneEditorTrainsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.game = Path(self.temp.name) / "game"
        self.media = self.game / "media_soviet"

    def tearDown(self):
        self.temp.cleanup()

    def test_discovers_rail_packages_only_and_disambiguates_equal_names(self):
        paths = ["trains/russian_vagon_gravel", "dlc3/vehicles/br80",
                 "cwc/vehicles/ej460_head", "workshop_wip/9000000046/er200_head"]
        vehicle(self.media / paths[0], WAGON + "$NAME 5606\n$RESOURCE_VISUALIZATION\n")
        for folder in paths[1:]:
            vehicle(self.media / folder, LOCO + '$NAME_STR = "Electric train" // variant\n')
        vehicle(self.media / "vehicles/bus", "$TYPE VEHICLETYPE_ROAD\n")
        vehicle(self.media / "save_backups/old_train", LOCO)
        vehicle(self.media / "workshop_wip/9000000046/backups/er200_head", LOCO)
        incomplete = vehicle(self.media / "trains/missing_material", LOCO)
        (incomplete.parent / "material.mtl").unlink()

        trains = train_scripts(self.game)
        self.assertEqual({t.path for t in trains}, {f"media_soviet/{p}/script.ini" for p in paths})
        self.assertEqual(len({t.label for t in trains}), 4)
        self.assertEqual([t.label for t in trains], sorted(t.label for t in trains))
        self.assertEqual([t for t in trains if t.wagon], [
            TrainScript(f"media_soviet/{paths[0]}/script.ini", "Russian Vagon Gravel", True, True, ())
        ])
        self.assertTrue(all(t.label.startswith("Electric train [") for t in trains if not t.wagon))

    def test_browsed_script_obeys_type_filters_comments_and_end(self):
        path = vehicle(self.media / "workshop_subscribed/123/new", WAGON.lower() +
                       "$NAME_STR Freight car // information\n"
                       '$RESOURCE_ALLOW_ONLY "steel"\n$resource_allow_only boards\n'
                       "$RESOURCE_ALLOW_ONLY steel\n"
                       "// $RESOURCE_VISUALIZATION\n; $RESOURCE_VISUALIZATION_BONE\n"
                       "# $RESOURCE_VISUALIZATION_JOINT\n$CARGOVEHICLE_VISUALIZATION\n"
                       "$END\n$RESOURCE_VISUALIZATION\n$RESOURCE_ALLOW_ONLY wood\n" + LOCO)
        key = path.relative_to(self.game).as_posix()
        expected = TrainScript(key, "Freight car", True, False, ("steel", "boards"))
        self.assertEqual(inspect_script(self.game, key), expected)
        self.assertEqual(inspect_script(self.game, str(path)), expected)
        self.assertEqual(train_scripts(self.game), [])

    def test_external_scripts_keep_absolute_paths_and_distinguish_slot_types(self):
        for i, directive in enumerate(("RESOURCE_VISUALIZATION_JOINT", "RESOURCE_VISUALIZATION_BONE",
                                       "CARGOVEHICLE_VISUALIZATION_JOINT", "RESOURCE_VISUALIZATION_OTHER")):
            path = vehicle(self.game.parent / f"local_{i}", LOCO + f"${directive}\n")
            train = inspect_script(self.game, str(path))
            self.assertEqual(train.path, path.as_posix())
            self.assertEqual(train.slots, i < 2)

    def test_invalid_scripts_and_missing_installations(self):
        self.assertEqual(train_scripts(self.game), [])
        self.assertEqual(resources(self.game), [])
        self.assertIsNone(inspect_script(self.game, "missing.ini"))
        for i, text in enumerate(("$TYPE VEHICLETYPE_ROAD", "$END\n" + WAGON, LOCO + "\0",
                                  LOCO + "x" * (512 * 1024))):
            path = vehicle(self.media / f"trains/item_{i}", text)
            self.assertIsNone(inspect_script(self.game, str(path)))

    def test_resources_follow_native_vehicle_fallback_and_waste_exception(self):
        folder = self.media / "resources"
        folder.mkdir(parents=True)
        for file in ("boards.nmf", "boards.mtl", "gravel_vehicle.nmf", "gravel.mtl",
                     "generalcargo_vehicle.nmf", "generalcargo_vehicle.mtl", "gravel.nmf",
                     "waste.nmf", "waste.mtl", "missing.mtl", "incomplete.nmf",
                     "wood.nmf", "wood_vehicle.mtl", "bad id.nmf", "bad id.mtl"):
            (folder / file).touch()
        self.assertEqual(resources(self.game), ["boards", "generalcargo", "gravel"])
        (folder / "waste_container.nmf").touch()
        self.assertEqual(resources(self.game), ["boards", "generalcargo", "gravel", "waste"])


if __name__ == "__main__":
    unittest.main()
