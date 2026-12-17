import json
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_assets import catalogue


def write(path: Path, text: str) -> Path:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")
    return path


ROAD = '''
#$DISABLED
$INTERNAL_NAME test_road
$NAME_STR "Test Road"
$ROAD_LAYOUT_START
$LANE
$WIDTH 3.5
$LANE_ADD
$LANE_SPECIAL_TRAM
$WIDTH 2.0
$LANE_ADD
$ROAD_LAYOUT_END
$PLACEMENT_CLEARANCE 0
'''

RAIL_PROFILE = '''
$RAIL_CLASS_PROFILE CONVENTIONAL_CONCRETE
$FORM_SUPPORT SURFACE BRIDGE TUNNEL
$COMPATIBLE_CONNECTION RAIL CUSTOM
$MINIMUM_RADIUS 40
$BRIDGE_MINIMUM_RADIUS 60
$TRACK_WIDTH 3.2
$RAIL_CLASS_PROFILE MONORAIL
$FORM_SUPPORT BRIDGE
$MINIMUM_RADIUS 50
$BRIDGE_MINIMUM_RADIUS 80
$MAXIMUM_GRADE 4
$BRIDGE_MAXIMUM_GRADE 6.25
$MIN_BRIDGE_HEIGHT 10
$TRACK_WIDTH 2.4
$RAIL_CLASS_PROFILE MAGLEV
$FORM_SUPPORT BRIDGE
$MINIMUM_RADIUS 70
$BRIDGE_MINIMUM_RADIUS 90
$MAXIMUM_GRADE 5.5
$MIN_BRIDGE_HEIGHT 10
$TRACK_WIDTH 3.4
'''


class SceneEditorAssetsTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.game = Path(self.temp.name)
        self.config = self.game / "WorldOverhaul" / "config" / "infrastructure"

    def tearDown(self):
        self.temp.cleanup()

    def test_returns_supported_assets_and_prioritizes_defaults(self):
        asphalt = self.config / "roads/native/road_asphalt/road_asphalt.ini"
        write(asphalt, ROAD.replace("test_road", "road_asphalt").replace("Test Road", "Asphalt road"))
        extra_road = ROAD.replace("test_road", "extra").replace("Test Road", "Extra road").replace(
            "$PLACEMENT_CLEARANCE 0", "$PLACEMENT_CLEARANCE 1.25")
        write(self.config / "roads/custom/road_extra/definition.ini", extra_road)
        write(self.config / "roads/native/road_disabled/definition.ini", ROAD.replace("#$DISABLED", "$DISABLED"))
        write(self.config / "roads/native/no_layout/definition.ini", '$INTERNAL_NAME bad\n$NAME_STR "Bad"\n$WIDTH 3\n')

        concrete = self.config / "rails/native/rail_concrete/rail_concrete.ini"
        write(concrete, '$INTERNAL_NAME rail_concrete\n$NAME_STR "Concrete railway"\n$FORM SURFACE\n$RAIL_CLASS CONVENTIONAL_CONCRETE\n$PLACEMENT_CLEARANCE 1.25\n')
        write(self.config / "rails/native/rail_tunnel/rail_tunnel.ini", '$INTERNAL_NAME tunnel\n$NAME_STR "Tunnel"\n$FORM TUNNEL\n$RAIL_CLASS CONVENTIONAL_CONCRETE\n')
        write(self.config / "rails/native/rail_bad/rail_bad.ini", '$INTERNAL_NAME bad\n$NAME_STR "Unsupported"\n$FORM SURFACE\n$RAIL_CLASS MISSING\n')
        guideway = self.config / "rail_bridges/custom/rail_bridge_monorail/definition.ini"
        write(guideway, '$INTERNAL_NAME monorail\n$NAME_STR "Monorail guideway"\n$FORM BRIDGE\n$RAIL_CLASS MONORAIL\n$PRIMARY_MODEL primary.nmf\n$PILLAR_MODEL pillar.nmf\n$PLACEMENT_CLEARANCE 0\n')
        maglev = self.config / "rail_bridges/custom/rail_bridge_maglev/definition.ini"
        write(maglev, '$INTERNAL_NAME maglev\n$NAME_STR "Maglev guideway"\n$FORM BRIDGE\n$RAIL_CLASS MAGLEV\n$PRIMARY_MODEL primary.nmf\n$PILLAR_MODEL pillar.nmf\n$PLACEMENT_CLEARANCE 1.25\n$MIN_HEIGHT 12\n$MAX_END_HEIGHT 22\n')
        write(self.config / "rail_bridges/custom/other/definition.ini", '$INTERNAL_NAME other\n$NAME_STR "Other bridge"\n$FORM BRIDGE\n$RAIL_CLASS CONVENTIONAL_CONCRETE\n$PRIMARY_MODEL p.nmf\n$PILLAR_MODEL q.nmf\n')
        write(self.config / "rails/profiles/rail_classes.ini", RAIL_PROFILE)

        trees = self.game / "WorldOverhaul/vfx/core/trees/trees.json"
        write(self.game / "media_soviet/trees/pine2.nmf", "model")
        write(self.game / "media_soviet/trees/pine.mtl", "material")
        write(self.game / "media_soviet/trees/oak.nmf", "model")
        write(self.game / "media_soviet/trees/oak.mtl", "material")
        write(trees, json.dumps({"trees": [
            {"id": 12, "type": "tree", "name": "Oak", "internal_name": "oak", "location": "native", "model": "trees/oak.nmf", "material": "trees/oak.mtl"},
            {"id": 6, "type": "tree", "name": "Pine 2", "internal_name": "pine2", "location": "native", "model": "trees/pine2.nmf", "material": "trees/pine.mtl"},
            {"id": 13, "type": "bush", "name": "Shrub", "internal_name": "shrub", "location": "native", "model": "trees/oak.nmf", "material": "trees/oak.mtl"},
            {"id": 14, "type": "tree", "name": "Missing", "internal_name": "missing", "location": "native", "model": "trees/missing.nmf", "material": "trees/missing.mtl"},
        ]}))

        result = catalogue(self.game)
        self.assertEqual(list(result), ["road", "railway", "footpath", "tree"])
        self.assertEqual(result["road"][0].value, asphalt.relative_to(self.game).as_posix())
        self.assertEqual(result["road"][0].width, 5.5)
        self.assertEqual(result["road"][0].parallel_spacing, 6.0)
        extra = next(asset for asset in result["road"] if asset.label.startswith("Extra road"))
        self.assertEqual(extra.parallel_spacing, 6.75)
        self.assertEqual(result["railway"][0].value, concrete.relative_to(self.game).as_posix())
        self.assertEqual(result["railway"][0].width, 3.2)
        self.assertEqual(result["railway"][0].min_radius, 40)
        self.assertEqual(result["railway"][0].connections, ("RAIL", "CUSTOM"))
        self.assertEqual(result["railway"][0].parallel_spacing, 4.45)
        mono = next(asset for asset in result["railway"] if "rail_bridge_monorail" in asset.value)
        self.assertEqual(mono.height, 10)
        self.assertEqual(mono.connections, ("MONORAIL",))
        self.assertEqual(mono.width, 4.0)
        self.assertEqual(mono.min_radius, 80)
        self.assertEqual(mono.parallel_spacing, 4.5)
        self.assertEqual((mono.min_height, mono.max_height), (10, 35))
        self.assertEqual(mono.max_grade, 6.25)
        maglev_asset = next(asset for asset in result["railway"] if asset.value == maglev.relative_to(self.game).as_posix())
        self.assertEqual(maglev_asset.height, 15)
        self.assertEqual(maglev_asset.width, 6.0)
        self.assertEqual(maglev_asset.min_radius, 90)
        self.assertEqual(maglev_asset.parallel_spacing, 7.25)
        self.assertEqual((maglev_asset.min_height, maglev_asset.max_height), (12, 22))
        self.assertEqual(maglev_asset.max_grade, 5.5)
        self.assertEqual(result["tree"][0].value, "pine2")
        self.assertEqual(result["tree"][0].label, "Pine 2")
        self.assertFalse(any("tunnel" in item.value for item in result["railway"]))
        self.assertFalse(any(item.label in {"Unsupported", "Other bridge"} for item in result["railway"]))
        self.assertFalse(any(item.label in {"Shrub", "Missing"} for item in result["tree"]))

    def test_explicit_zero_bridge_grade_does_not_fall_back(self):
        write(self.config / "rails/profiles/rail_classes.ini",
              RAIL_PROFILE.replace("$BRIDGE_MAXIMUM_GRADE 6.25", "$BRIDGE_MAXIMUM_GRADE 0"))
        write(self.config / "rail_bridges/custom/rail_bridge_monorail/definition.ini",
              '$INTERNAL_NAME monorail\n$NAME_STR "Monorail"\n$FORM BRIDGE\n$RAIL_CLASS MONORAIL\n'
              '$PRIMARY_MODEL primary.nmf\n$PILLAR_MODEL pillar.nmf\n')
        bridge, = catalogue(self.game)["railway"]
        self.assertEqual(bridge.max_grade, 0)

    def test_missing_installation_returns_empty_lists(self):
        self.assertEqual(catalogue(self.game), {"road": [], "railway": [], "footpath": [], "tree": []})

    def test_footpaths_use_standalone_lane_widths_and_remain_separate(self):
        footpath = '''$INTERNAL_NAME test_path
$NAME_STR "Test footpath"
$WIDTH 30
$LANE
$WIDTH 1.25
$LANE_ADD
$LANE
$WIDTH 2.5
$LANE_ADD
$PLACEMENT_CLEARANCE 0.75
'''
        asphalt = self.config / "footpaths/native/pedestrianway_asplhalt/pedestrianway_asplhalt.ini"
        write(asphalt, footpath)
        write(self.config / "footpaths/custom/disabled/definition.ini", "$DISABLED\n" + footpath)
        write(self.config / "footpaths/custom/no_lanes/definition.ini", footpath.split("$LANE")[0])
        write(self.config / "roads/test/definition.ini", footpath)
        result = catalogue(self.game)
        self.assertEqual(result["road"], [])
        path, = result["footpath"]
        self.assertEqual(path.value, asphalt.relative_to(self.game).as_posix())
        self.assertEqual((path.height, path.width, path.parallel_spacing), (0, 3.75, 4.5))


if __name__ == "__main__":
    unittest.main()
