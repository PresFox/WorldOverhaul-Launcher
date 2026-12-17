"""Offline geometry checks for the scene editor's building footprints."""

import os
from pathlib import Path
import struct
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_building_geometry import building_geometry


def group(points, indices, with_extra=False):
    flags = 0x40109
    extras = int(with_extra)
    header = struct.pack("<7I", 0, len(points), len(indices), 1, extras, flags, 0x10)
    index_data = struct.pack(f"<{len(indices)}H", *indices)
    positions = b"".join(struct.pack("<3f", *point) for point in points)
    tails = bytes(len(points) * (20 + extras * 28) + len(indices) // 3 * 40)
    subgroup = struct.pack("<IIHhH", 0, len(indices), 0, 1, 0)
    return header + index_data + positions + tails + subgroup


def mesh(*groups, native=False, short_helper=False):
    signature = b"B3DMH\0\0\0" if native else b"fromObj\0"
    header = signature + struct.pack("<3I", 1, 2 + short_helper, 0)
    helper = struct.pack("<2I", 1, 0) + bytes(0xE4 + 64 - 8)
    geometry = bytearray(0xE4)
    # Record lengths, node origin and stored box should have no effect on
    # the footprint of static, already baked vertices.
    struct.pack_into("<I", geometry, 4, 0xE4)
    struct.pack_into("<3f", geometry, 0x7C, 100, 25, -99)
    geometry += struct.pack("<I", len(groups)) + b"".join(groups)
    tail = struct.pack("<I", 2) if short_helper else b""
    return header + bytes(64) + helper + geometry + tail


class SceneEditorBuildingGeometryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.game = Path(self.temp.name)
        self.media = self.game / "media_soviet"
        self.config = self.media / "cwc/buildings/example/renderconfig.ini"
        self.config.parent.mkdir(parents=True)
        self.model = self.config.with_name("main.nmf")
        self.config.write_text('MODEL "main.nmf" ; principal\nMODEL_LOD absent.nmf 100\nMATERIAL main.mtl\n')

    def test_drawable_hull_preserves_local_origin_and_ground_datum(self):
        self.model.write_bytes(mesh(group([(2, -3, -6), (11, 0, -6), (4, 9, 3), (3, 5, -2),
                                           (400, 800, -500)], [0, 1, 3, 1, 2, 3, 2, 0, 3]),
                                    native=True, short_helper=True))
        geometry = building_geometry(self.game, "cwc\\buildings\\example\\renderconfig.ini")
        self.assertEqual(geometry.footprint, ((2, -6), (11, -6), (4, 3)))
        self.assertEqual((geometry.width, geometry.depth, geometry.height), (9, 9, 9))
        self.assertIs(building_geometry(self.game, str(self.config)), geometry)

    def test_combines_draw_groups_and_models_in_the_same_coordinate_space(self):
        self.config.write_text(self.config.read_text() + "MODEL buildings/secondary.nmf\n")
        self.model.write_bytes(mesh(group([(-3, 0, -1), (-1, 0, -1), (-3, 6, 3)], [0, 1, 2], with_extra=True),
                                    group([(-2, 0, -1), (2, 0, -1), (-2, 0, 1)], [0, 1, 2])))
        secondary = self.media / "buildings/secondary.nmf"
        secondary.parent.mkdir()
        secondary.write_bytes(mesh(group([(1, 7, 4), (2, 0, -1), (2, 2, 3)], [0, 1, 2])))
        geometry = building_geometry(self.game, str(self.config.relative_to(self.game)))
        self.assertEqual(geometry.footprint, ((-3, -1), (2, -1), (2, 3), (1, 4), (-3, 3)))
        self.assertEqual(geometry.height, 7)

    def test_missing_invalid_and_changed_assets(self):
        self.assertIsNone(building_geometry(self.game, "absent/renderconfig.ini"))
        self.assertIsNone(building_geometry(self.game, str(self.config)))

        def model(roof, indices=(0, 1, 2)):
            return mesh(group([(0, 0, 0), (3, 0, 0), (0, roof, 4)], indices))

        self.model.write_bytes(model(8)[:-3])
        self.assertIsNone(building_geometry(self.game, str(self.config)))
        self.model.write_bytes(model(8, (0, 1, 3)))
        self.assertIsNone(building_geometry(self.game, str(self.config)))
        self.model.write_bytes(model(9))
        before = self.model.stat()
        os.utime(self.model, ns=(before.st_atime_ns, before.st_mtime_ns + 1_000_000_000))
        self.assertEqual(building_geometry(self.game, str(self.config)).height, 9)
        self.model.write_bytes(model(16))
        os.utime(self.model, ns=(before.st_atime_ns, before.st_mtime_ns + 2_000_000_000))
        self.assertEqual(building_geometry(self.game, str(self.config)).height, 16)
        self.config.write_text("MODEL other.nmf\n")
        self.assertIsNone(building_geometry(self.game, str(self.config)))


if __name__ == "__main__":
    unittest.main()
