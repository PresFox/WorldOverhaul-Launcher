from dataclasses import FrozenInstanceError
from pathlib import Path
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_station_ports import station_ports


class SceneEditorStationPortsTests(unittest.TestCase):
    def setUp(self):
        scratch = tempfile.TemporaryDirectory()
        self.addCleanup(scratch.cleanup)
        self.game = Path(scratch.name)

    def write(self, relative_path, text):
        path = self.game / relative_path
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(text, encoding="utf-8-sig")
        return path

    def building(self, folder, definition):
        self.write(f"{folder}/building.ini", definition)
        return self.write(f"{folder}/renderconfig.ini", "MODEL main.nmf\nMATERIAL main.mtl\n")

    def test_reads_stock_rail_formats_and_preserves_authored_height(self):
        config = self.building("media_soviet/dlc3/buildings/station", """\
$CONNECTION_RAIL
2 0 8 // external
2 0 6
$CONNECTION_RAIL_ALLOWPASS 2 0 -7 2 0 -5
$CONNECTION_RAIL_ALLOWPASS_INPUT
6.5 -12.55 10
6.5 -12.55 11
$CONNECTION_RAIL_ALLOWPASS_OUTPUT
6.5 -12.55 108
6.5 -12.55 107
$CONNECTION_RAIL_BORDER 0 0 0 1 0 0
$CONNECTION_RAIL_HEIGHT
0 0.31 9.55 # elevation
0 0.25 8.12 ; direction point
--$CONNECTION_RAIL_ALLOWPASS
8 1 4
8 1 2
$CONNECTION_RAIL_DEADEND
$CONNECTION_RAIL_DEAD
8 1 9
""")
        ports = station_ports(self.game, config.relative_to(self.game).as_posix(), 0, 0, 0)
        self.assertEqual(len(ports), 6)
        self.assertEqual([port.number for port in ports], list(range(1, 7)))
        self.assertEqual([port.yaw for port in ports], [0, 180, 180, 0, -90, 0])
        self.assertEqual(ports[2].y, -12.55)
        self.assertEqual((ports[5].y, ports[5].inner_y), (.31, .25))
        self.assertEqual(ports[5].token, "$CONNECTION_RAIL_HEIGHT")
        self.assertEqual(ports[5].rail_class, "")
        with self.assertRaises(FrozenInstanceError):
            ports[5].y = 0

    def test_rotates_both_xyz_points_and_the_outward_heading(self):
        config = self.building("media_soviet/workshop_wip/9000000045/rkb", """\
$CONNECTION_RAIL
-6 0 42.4
-6 0 40.4
$CONNECTION_RAIL
-6 0 2.4
-6 0 4.4
""")
        absolute = station_ports(self.game, str(config), 100, -20, 90)
        media_relative = station_ports(self.game, "workshop_wip/9000000045/rkb/renderconfig.ini", 100, -20, 90)
        self.assertEqual(absolute, media_relative)
        self.assertAlmostEqual(absolute[0].x, 142.4)
        self.assertAlmostEqual(absolute[0].z, -14)
        self.assertAlmostEqual(absolute[0].inner_x, 140.4)
        self.assertAlmostEqual(absolute[0].inner_z, -14)
        self.assertEqual([port.yaw for port in absolute], [90, -90])

    def test_reads_typed_rail_blocks_with_ordinary_track_but_ignores_nonrail_types(self):
        self.write("WorldOverhaul/config/infrastructure/connections/custom/definition.ini",
                   "$INTERNAL_NAME CUSTOM\n$MANAGER_ID 1\n")
        self.write("WorldOverhaul/config/infrastructure/connections/other/definition.ini",
                   "$INTERNAL_NAME OTHER\n$MANAGER_ID 2\n")
        config = self.building("media_soviet/workshop_wip/9000000045/depot", """\
$RAIL_CLASS MAGLEV
$CONNECTION_RAIL -8.5 0 75 -8.5 0 73
$INFRASTRUCTURE.CONNECTIONS
$TYPE MAGLEV
$CONNECTION -8.5 10 -75 -8.5 10 -73
$CONNECTION_ALLOWPASS_INPUT -8.5 10 70 -8.5 10 68
$INFRASTRUCTURE.CONNECTIONS_ADD
$INFRASTRUCTURE.CONNECTIONS
$TYPE CUSTOM
$CONNECTION_ALLOWPASS_OUTPUT 8.5 3 -8 8.5 3 -7
$INFRASTRUCTURE.CONNECTIONS_ADD
$INFRASTRUCTURE.CONNECTIONS
$TYPE OTHER
$CONNECTION_ALLOWPASS 1 0 2 1 0 1
$INFRASTRUCTURE.CONNECTIONS_ADD
$CONNECTION_ALLOWPASS 2 0 2 2 0 1
$INFRASTRUCTURE.CONNECTIONS
$TYPE MONORAIL
$CONNECTION 1 10 -30 1 10 -29
""")
        ports = station_ports(self.game, str(config), 10, 0, 90)
        self.assertEqual([port.rail_class for port in ports], ["", "MAGLEV", "MAGLEV", "CUSTOM"])
        self.assertEqual([port.y for port in ports], [0, 10, 10, 3])
        self.assertEqual([port.yaw for port in ports], [90, -90, 90, -90])
        self.assertAlmostEqual(ports[1].x, -65)
        self.assertAlmostEqual(ports[1].z, 8.5)
        self.assertEqual(ports[3].token, "$CONNECTION_ALLOWPASS_OUTPUT")

    def test_ignores_invalid_records_and_reflects_definition_changes(self):
        folder = "media_soviet/cwc/buildings/station"
        config = self.building(folder, """\
$CONNECTION_RAIL 1 0 3
$CONNECTION_RAIL 2 0 3 2 0 3
$CONNECTION_RAIL nan 0 3 2 0 1
$CONNECTION_ROAD 1 0 3 1 0 1
$connection_rail 3 0 3 3 0 2
end
$CONNECTION_RAIL 4 0 3 4 0 2
""")
        self.assertEqual([port.x for port in station_ports(self.game, str(config), 0, 0, 0)], [3])
        self.write(f"{folder}/building.ini", "$CONNECTION_RAIL 13 0 7 11 0 7\n")
        updated = station_ports(self.game, str(config), 0, 0, 0)
        self.assertEqual([(port.x, port.yaw) for port in updated], [(13, 90)])
        self.assertEqual(station_ports(self.game, "missing/renderconfig.ini", 0, 0, 0), ())
        config.with_name("building.ini").unlink()
        self.assertEqual(station_ports(self.game, str(config), 0, 0, 0), ())


if __name__ == "__main__":
    unittest.main()
