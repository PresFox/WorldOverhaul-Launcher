import math
from pathlib import Path
import sys
from xml.etree import ElementTree as ET
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_junction_map import (BADGE, SIGNAL_GREEN, SIGNAL_RED, draw_junction,
                                       junction_arms)
from scene_editor_map import View


class CanvasRecorder:
    def __init__(self):
        self.calls = []
        self.next_id = 1

    def _record(self, kind, args, kwargs):
        identifier = self.next_id
        self.next_id += 1
        self.calls.append((kind, args, kwargs, identifier))
        return identifier

    def create_line(self, *args, **kwargs):
        return self._record("line", args, kwargs)

    def create_oval(self, *args, **kwargs):
        return self._record("oval", args, kwargs)

    def create_text(self, *args, **kwargs):
        return self._record("text", args, kwargs)


class JunctionMapTests(unittest.TestCase):
    def test_t_arms_are_main_axis_and_negative_local_x(self):
        element = ET.Element("junction", {"type": "T", "x": "10", "z": "20", "yaw": "0", "length": "84"})
        self.assertEqual(junction_arms(element), ((10, -22), (10, 62), (-32, 20)))

    def test_x_arms_include_both_sides_after_yaw_rotation(self):
        element = ET.Element("junction", {"type": "X", "x": "10", "z": "20", "yaw": "90", "length": "84"})
        for actual, expected in zip(junction_arms(element), ((-32, 20), (52, 20), (10, 62), (10, -22))):
            self.assertAlmostEqual(actual[0], expected[0])
            self.assertAlmostEqual(actual[1], expected[1])

    def test_oblique_arms_transform_from_xml_yaw(self):
        element = ET.Element("junction", {"type": "T", "x": "3", "z": "-7", "yaw": "45", "length": "20"})
        arms = junction_arms(element)
        half = 10 / math.sqrt(2)
        expected = ((3 - half, -7 - half), (3 + half, -7 + half),
                    (3 - half, -7 + half))
        for actual, target in zip(arms, expected):
            self.assertAlmostEqual(actual[0], target[0])
            self.assertAlmostEqual(actual[1], target[1])

    def test_junction_geometry_rejects_bad_type_and_invalid_length(self):
        with self.assertRaises(ValueError):
            junction_arms(ET.Element("junction", {"type": "Y"}))
        with self.assertRaises(ValueError):
            junction_arms(ET.Element("junction", {"type": "X", "length": "nan"}))
        self.assertEqual(junction_arms(ET.Element("junction", {"type": "T"})),
                         ((0, -50), (0, 50), (-50, 0)))

    def test_draw_uses_world_arm_endpoints_and_returns_all_canvas_ids(self):
        element = ET.Element("junction", {"type": "T", "x": "0", "z": "0", "yaw": "0",
                                           "length": "84", "trafficLights": "false"})
        canvas, view = CanvasRecorder(), View(200, 800, 600)
        items = draw_junction(canvas, view, element, 6)
        self.assertEqual(items, [call[3] for call in canvas.calls])
        self.assertGreaterEqual(len(items), 10)
        first = canvas.calls[0]
        self.assertEqual(first[0], "line")
        start = view.screen(*junction_arms(element)[0])
        end = view.screen(*junction_arms(element)[1])
        self.assertAlmostEqual(first[1][0], start[0])
        self.assertAlmostEqual(first[1][1], start[1])
        self.assertAlmostEqual(first[1][2], end[0])
        self.assertAlmostEqual(first[1][3], end[1])
        self.assertEqual(canvas.calls[-1][0], "text")
        self.assertEqual(canvas.calls[-1][2]["text"], "T")
        self.assertEqual(canvas.calls[-2][2]["fill"], BADGE)

    def test_active_main_approaches_are_green_side_is_red_and_badge_stays_on_top(self):
        element = ET.Element("junction", {"type": "T", "x": "0", "z": "0", "length": "84",
                                           "trafficLights": "true", "green": "main"})
        canvas = CanvasRecorder()
        items = draw_junction(canvas, View(200, 800, 600), element, 6)
        fills = [call[2].get("fill") for call in canvas.calls if call[0] == "oval"]
        self.assertEqual(fills.count(SIGNAL_GREEN), 2)
        self.assertEqual(fills.count(SIGNAL_RED), 1)
        self.assertEqual(canvas.calls[-1][0], "text")
        self.assertEqual(items[-1], canvas.calls[-1][3])

    def test_side_green_and_none_control_x_approach_signals(self):
        for green, green_count in (("side", 2), ("none", 0)):
            with self.subTest(green=green):
                element = ET.Element("junction", {"type": "X", "length": "84",
                                                   "trafficLights": "true", "green": green})
                canvas = CanvasRecorder()
                draw_junction(canvas, View(200, 800, 600), element, 6)
                fills = [call[2].get("fill") for call in canvas.calls if call[0] == "oval"]
                self.assertEqual(fills.count(SIGNAL_GREEN), green_count)
                self.assertEqual(fills.count(SIGNAL_RED), 4 - green_count)

    def test_traffic_lights_disabled_suppresses_signal_heads_and_stop_bars(self):
        element = ET.Element("junction", {"type": "X", "length": "84",
                                           "trafficLights": "false", "green": "main"})
        canvas = CanvasRecorder()
        draw_junction(canvas, View(200, 800, 600), element, 6)
        self.assertFalse(any(call[0] == "oval" and call[2].get("fill") in (SIGNAL_GREEN, SIGNAL_RED)
                             for call in canvas.calls))
        # Only the four arm centre dashes remain. No transverse stop bars appear.
        self.assertEqual(sum(call[0] == "line" and call[2].get("fill") != "#c8c6ae"
                             and call[2].get("fill") != "#49565a" for call in canvas.calls), 4)
        dashes = [call[2]["dash"] for call in canvas.calls if call[0] == "line" and "dash" in call[2]]
        self.assertEqual(dashes.count((8, 6)), 2)
        self.assertEqual(dashes.count((4, 4)), 2)


if __name__ == "__main__":
    unittest.main()
