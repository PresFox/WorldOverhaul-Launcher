"""Offline .wochange tests. No game files or map maker checkout required."""
import hashlib
from pathlib import Path
import struct
import sys
import unittest
from unittest.mock import patch

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import map_water as water


def _text(value):
    return struct.pack("<H", len(value)) + value.encode()


def _pins(files):
    return struct.pack("<I", len(files)) + b"".join(
        _text(name) + struct.pack("<Q", len(data)) + hashlib.sha256(data).digest()
        for name, data in files.items())


def _change(original, changed, parts, name="dlc/terrains/river"):
    head = _text(name) + _text("-10") + _text("600") + struct.pack("<Ii", 1, 0)
    head += _pins(original) + _pins(changed) + struct.pack("<I", len(parts))
    head += b"".join(_text(key) + struct.pack("<I", len(data)) for key, data in parts.items())
    return b"WOCHANGE" + struct.pack("<II", 1, len(head)) + head + b"".join(parts.values())


class MapWaterTests(unittest.TestCase):
    def setUp(self):
        # A tiny square exercises the exact layouts without allocating a full
        # 2048² world in each test. Compressed parts are supplied as plain bytes.
        size = patch.multiple(water, SIDE=8, CELLS=64,
                              _INPUTS={"heightmap.dds": 384, "collision.dta": 128, "script.ini": 1024})
        size.start()
        self.addCleanup(size.stop)
        self.header = bytes(84) + struct.pack("<I", 114) + bytes(40)
        heights = np.full((8, 8), 15000, dtype="<u2")
        heights[0, 7] = 30000
        self.inputs = {"script.ini": b"$WORLDPOSITION 0 -10 0\n$HEIGHTSCALE 600\n",
                       "heightmap.dds": self.header + (heights / 60000).astype("<f4").tobytes(),
                       "collision.dta": heights.T.tobytes()}
        # The dug point at [1,2] is lowered by 100 steps (= 800 eighths).
        heights[1, 2] = 14900
        self.outputs = {"heightmap.dds": self.header + (heights / 60000).astype("<f4").tobytes(),
                        "collision.dta": heights.T.tobytes()}
        self.parts = {
            "dug": bytes([20, 2]), "height": struct.pack("<I", 1599),
            "outside": bytes([129, 1]) + bytes(6),
            "culverts": struct.pack("<IIf", 1, 10, -3.25),
            "sources": struct.pack("<IIfIIIIfII", 2, 1, 5., 2, 7, 8, 2, 1., 1, 8),
            # Two runs across a row boundary. The first depth wraps from
            # unsigned 65535 to 100 and flow crosses from +32767 to -32768.
            "rest": struct.pack("<8I", 1, 8, 2, 3, 7, 1, 2, 1)
                    + bytes([1, 202, 0, 0, 0, 0])
                    + bytes([254, 2, 0, 255, 0, 0])
                    + bytes([3, 6, 2, 0, 0, 0]),
        }

    def read(self, raw=None):
        if raw is None:
            raw = _change(self.inputs, self.outputs, self.parts)
        files = {**self.inputs, "river.wochange": raw}
        with patch.object(water, "_read_file", lambda path, limit: files[path.name]), \
                patch.object(water, "_unpack", lambda name, data: data):
            return water.read_map(Path("media"), Path("river.wochange"))

    def test_map_order_heights_and_flow(self):
        m = self.read()
        self.assertEqual(m.name, "dlc/terrains/river")
        self.assertEqual(m.ground[0, 7], 290)
        self.assertEqual(m.ground[1, 2], 139)
        self.assertEqual(m.ground[2, 1], 140)
        self.assertEqual(m.culvert[1, 2], -3.25)
        self.assertEqual(np.isnan(m.culvert).sum(), 63)
        self.assertEqual(m.source[0, 7], 2.5)
        self.assertEqual(m.source[1, 0], 3.5)
        self.assertEqual(m.source.sum(), 6.)
        self.assertEqual(m.outside.dtype, np.bool_)
        np.testing.assert_array_equal(np.flatnonzero(m.outside), [0, 7, 8])
        np.testing.assert_allclose(m.depth.ravel()[7:11], [655.35, 1, 0, 1])
        np.testing.assert_allclose(m.east.ravel()[7:11], [327.67, -327.68, 0, -327.68])
        np.testing.assert_allclose(m.south.ravel()[7:11], [-.02, .01, 0, .02])

    def test_dig_predictor_resets_at_unmodified_cells_and_map_edges(self):
        old = np.full((3, 4), 80, np.int64)
        mask = np.array([[1, 1, 0, 1], [1, 1, 1, 0], [0, 0, 0, 1]], bool)
        # Deltas +1 at every dug cell.
        water._dig(old, mask, bytes([2] * 7 + [0] * 21))
        np.testing.assert_array_equal(old, [[1, 2, 80, 81], [2, 4, 83, 80], [80, 80, 80, 78]])

    def test_duplicate_source_ids_and_empty_rivers(self):
        source = water._sources(struct.pack("<IIfIIIfII", 2, 5, 6., 1, 0, 5, 8., 1, 1))
        self.assertEqual(source[0, 0], 6.)
        self.assertEqual(source.sum(), 6.)
        for field in water._rest(struct.pack("<4I", 1, 8, 0, 0)):
            self.assertFalse(field.any())

    def test_checks_input_and_reconstructed_pins(self):
        raw = _change(self.inputs, self.outputs, self.parts)
        self.inputs["script.ini"] += b"\n"
        with self.assertRaisesRegex(ValueError, "original script.ini"):
            self.read(raw)
        self.parts["height"] = struct.pack("<I", 0)
        with self.assertRaisesRegex(ValueError, "changed heightmap.dds"):
            self.read()

    def test_rejects_bad_paths_and_headers(self):
        for name in ("../river", "dlc/../river", "C:/river", r"\\share\map", "/absolute", "NUL", "a//b"):
            with self.subTest(name=name), self.assertRaisesRegex(ValueError, "Unsafe"):
                self.read(_change(self.inputs, self.outputs, self.parts, name))
        raw = _change(self.inputs, self.outputs, self.parts)
        for bad in (raw[:14], raw[:-1], raw + b"!", b"broken!!" + raw[8:], raw[:8] + b"\x02" + raw[9:]):
            with self.assertRaises(ValueError):
                self.read(bad)
        del self.parts["rest"]
        with self.assertRaisesRegex(ValueError, "Missing.*rest"):
            self.read()

    def test_rejects_bad_runs_sources_and_sizes(self):
        for name, data in (
            ("rest", struct.pack("<6I", 1, 8, 1, 1, 64, 1) + bytes(6)),
            ("rest", struct.pack("<6I", 1, 8, 1, 1, 0, 0) + bytes(6)),
            ("dug", b"\x80"), ("dug", b"\x01\x02"), ("height", b""),
            ("outside", b""), ("culverts", struct.pack("<IIf", 1, 64, -1.)),
            ("sources", struct.pack("<IIfII", 1, 32, float("nan"), 1, 0)),
            ("sources", struct.pack("<IIfII", 1, 32, 1., 1, 64)),
        ):
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.read(_change(self.inputs, self.outputs, {**self.parts, name: data}))
        with self.assertRaises(ValueError):
            water._unpack("rest", struct.pack("<I", 0x7fffffff))
        with self.assertRaises(ValueError):
            water._unpack("dug", bytes(5))


if __name__ == "__main__":
    unittest.main()
