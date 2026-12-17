import math
from pathlib import Path
import sys
import unittest
import xml.etree.ElementTree as ET

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from scene_editor_document import SceneDocument
from scene_editor_map import Track, arc_points, crossing_point, plan_line, sweep


def close_point(test, actual, expected, tolerance=1e-8):
    test.assertAlmostEqual(actual[0], expected[0], delta=tolerance)
    test.assertAlmostEqual(actual[1], expected[1], delta=tolerance)


def circle_center(start, end, degrees):
    angle = math.radians(degrees)
    dx, dz = end[0] - start[0], end[1] - start[1]
    chord = math.hypot(dx, dz)
    offset = chord / (2 * math.tan(abs(angle) / 2))
    right_x, right_z = dz / chord, -dx / chord
    side = math.copysign(offset, angle)
    return ((start[0] + end[0]) / 2 + side * right_x,
            (start[1] + end[1]) / 2 + side * right_z)


def scene_tracks(elements):
    document = SceneDocument(Path("."), size=2000)
    infrastructure = ET.SubElement(document.root, "infrastructure")
    infrastructure.extend(elements)
    result = {}
    for element, ends in document.segments():
        points = arc_points(*ends, sweep(element))
        result[element.get("id")] = (element, ends, Track.from_path(element, points))
    return result


def straight_track(center, yaw, length=100):
    direction = math.sin(yaw), math.cos(yaw)
    return Track((center[0] - direction[0] * length / 2,
                  center[1] - direction[1] * length / 2), length, yaw, 0)


def arc_track(center, yaw, radius, degrees=90):
    turn = math.radians(degrees)
    length = abs(turn) * radius
    chord = 2 * math.sin(turn / 4) * length / turn
    direction = yaw - turn / 4
    start = (center[0] - chord * math.sin(direction),
             center[1] - chord * math.cos(direction))
    return Track(start, length, yaw, turn)


class SceneEditorMapGeometryTests(unittest.TestCase):
    def test_plan_line_zero_turn_is_parallel_straight_and_preserves_end(self):
        plan = plan_line((1, 2), (1, 12), 0, width=4, minimum_radius=20, spacing=6)
        self.assertEqual(len(plan.segments), 2)
        close_point(self, plan.segments[0][0], (-2, 2))
        close_point(self, plan.segments[0][1], (-2, 12))
        close_point(self, plan.segments[1][0], (4, 2))
        close_point(self, plan.segments[1][1], (4, 12))
        close_point(self, plan.end, (1, 12))
        self.assertEqual(plan.bend, 0)
        self.assertEqual(plan.length, 10)
        self.assertTrue(math.isinf(plan.inner_radius))

    def test_plan_line_preserves_positive_and_negative_turn_signs(self):
        for bend in (24, -24):
            with self.subTest(bend=bend):
                plan = plan_line((0, 0), (0, 100), bend, width=4, minimum_radius=20, spacing=8)
                self.assertAlmostEqual(plan.bend, bend, delta=1e-9)
                self.assertEqual(math.copysign(1, plan.bend), math.copysign(1, bend))
                self.assertAlmostEqual(plan.inner_radius, 100 / (2 * math.sin(math.radians(12))) - 4,
                                       delta=1e-9)

    def test_plan_line_clamps_both_turn_directions_to_minimum_inner_radius(self):
        minimum = 20
        limit = minimum + 8 / 2 + .001
        maximum_turn = math.degrees(2 * math.asin(10 / (2 * limit)))
        for bend in (90, -90):
            with self.subTest(bend=bend):
                plan = plan_line((0, 0), (0, 10), bend, width=4, minimum_radius=minimum, spacing=8)
                self.assertAlmostEqual(abs(plan.bend), maximum_turn, delta=1e-9)
                self.assertEqual(math.copysign(1, plan.bend), math.copysign(1, bend))
                self.assertGreaterEqual(plan.inner_radius, minimum + .0009)

    def test_parallel_plan_segments_are_concentric_on_both_sides(self):
        spacing = 8
        plan = plan_line((0, 0), (0, 100), 36, width=4, minimum_radius=10, spacing=spacing)
        centers = [circle_center(start, end, plan.bend) for start, end in plan.segments]
        close_point(self, centers[0], centers[1], 1e-7)
        radii = [math.dist(centers[i], plan.segments[i][0]) for i in range(2)]
        self.assertAlmostEqual(abs(radii[0] - radii[1]), spacing, delta=1e-7)
        self.assertAlmostEqual(min(radii), plan.inner_radius, delta=1e-7)

    def test_chained_plan_starts_continue_both_parallel_endpoints(self):
        first = plan_line((0, 0), (0, 80), 20, width=3, minimum_radius=10, spacing=8)
        heading = first.end_yaw + math.radians(8)
        cursor = (first.end[0] + 45 * math.sin(heading),
                  first.end[1] + 45 * math.cos(heading))
        second = plan_line(first.end, cursor, 16, width=3, minimum_radius=10,
                           spacing=8, start_yaw=first.end_yaw)
        self.assertEqual(len(first.segments), len(second.segments))
        for (_, previous_end), (next_start, _) in zip(first.segments, second.segments):
            close_point(self, previous_end, next_start, 1e-8)

    def test_track_projection_recovers_station_and_offset_on_straight(self):
        (element, _, track), = scene_tracks([
            ET.Element("railway", {"id": "straight", "x": "-10", "z": "4", "yaw": "32", "length": "120"})
        ]).values()
        station, across = 27.5, 1.75
        x, z, yaw = track.at(station)
        point = (x + across * math.cos(yaw), z - across * math.sin(yaw))
        distance, projected = track.project(point)
        self.assertAlmostEqual(projected, station, delta=1e-9)
        self.assertAlmostEqual(distance, abs(across), delta=1e-9)

    def test_track_projection_handles_radius_geometry(self):
        (element, _, track), = scene_tracks([
            ET.Element("railway", {"id": "radius", "x": "12", "z": "-7", "yaw": "25",
                                    "length": "140", "radius": "180"})
        ]).values()
        station, across = 31.25, -2.0
        x, z, yaw = track.at(station)
        point = (x + across * math.cos(yaw), z - across * math.sin(yaw))
        distance, projected = track.project(point)
        self.assertAlmostEqual(projected, station, delta=1e-8)
        self.assertAlmostEqual(distance, abs(across), delta=1e-8)

    def test_after_track_endpoints_continue_the_previous_arc(self):
        tracks = scene_tracks([
            ET.Element("railway", {"id": "first", "x": "0", "z": "0", "yaw": "10",
                                    "length": "80", "curve": "28"}),
            ET.Element("railway", {"id": "after", "after": "first", "length": "60", "curve": "-18"}),
        ])
        first_element, first_ends, first_track = tracks["first"]
        after_element, after_ends, after_track = tracks["after"]
        close_point(self, first_ends[1], after_ends[0], 1e-8)
        first_end = first_track.at(first_track.length / 2)
        after_start = after_track.at(-after_track.length / 2)
        close_point(self, first_end[:2], after_start[:2], 1e-8)
        self.assertAlmostEqual(first_end[2], after_start[2], delta=1e-8)

        station = 18.5
        x, z, yaw = after_track.at(station)
        point = (x - 1.25 * math.cos(yaw), z + 1.25 * math.sin(yaw))
        distance, projected = after_track.project(point)
        self.assertAlmostEqual(projected, station, delta=1e-8)
        self.assertAlmostEqual(distance, 1.25, delta=1e-8)

    def test_crossing_accepts_perpendicular_and_45_degree_straights(self):
        road = straight_track((0, 0), 0)
        for heading in (math.pi / 2, math.pi / 4, -math.pi / 4,
                        math.radians(45 - 1e-5)):
            with self.subTest(heading=heading):
                rail = straight_track((0, 0), heading)
                point = crossing_point(road, rail, road_width=6, rail_width=4)
                close_point(self, point, (0, 0), 1e-8)

    def test_crossing_rejects_shallow_collinear_invalid_and_out_of_bounds_tracks(self):
        road = straight_track((0, 0), 0)
        shallow = straight_track((0, 0), math.radians(44.99))
        collinear = straight_track((0, 15), 0)
        far = straight_track((200, 200), math.pi / 2)
        self.assertIsNone(crossing_point(road, shallow, 6, 4))
        self.assertIsNone(crossing_point(road, collinear, 6, 4))
        self.assertIsNone(crossing_point(road, far, 6, 4))
        self.assertIsNone(crossing_point(road, straight_track((0, 0), math.pi / 2), 0, 4))
        self.assertIsNone(crossing_point(Track((math.nan, 0), 100, 0, 0),
                                         straight_track((0, 0), math.pi / 2), 6, 4))
        self.assertIsNone(crossing_point(Track((0, 0), 100, 0, 2 * math.pi),
                                         straight_track((0, 0), math.pi / 2), 6, 4))

    def test_crossing_requires_endpoint_room_on_both_tracks(self):
        road = straight_track((0, 0), 0, length=5.5)
        rail = straight_track((0, 0), math.pi / 2, length=6.6)
        close_point(self, crossing_point(road, rail, road_width=6, rail_width=4), (0, 0), 1e-8)
        self.assertIsNone(crossing_point(straight_track((0, 0), 0, length=5.49), rail, 6, 4))
        self.assertIsNone(crossing_point(road, straight_track((0, 0), math.pi / 2, length=6.59), 6, 4))

    def test_crossing_handles_signed_road_arcs_against_a_straight_rail(self):
        rail = straight_track((0, 0), math.pi / 2, length=100)
        for degrees in (90, -90):
            with self.subTest(degrees=degrees):
                road = arc_track((0, 0), 0, radius=50, degrees=degrees)
                close_point(self, crossing_point(road, rail, 6, 4), (0, 0), 1e-7)

    def test_crossing_handles_two_arcs_and_rejects_tangent_contact(self):
        for degrees in (90, -90):
            with self.subTest(degrees=degrees):
                road = arc_track((0, 0), 0, radius=50, degrees=degrees)
                rail = arc_track((0, 0), math.pi / 2, radius=50, degrees=-degrees)
                close_point(self, crossing_point(road, rail, 6, 4), (0, 0), 1e-7)
        tangent = arc_track((100, 0), 0, radius=50, degrees=90)
        road = arc_track((0, 0), 0, radius=50, degrees=90)
        self.assertIsNone(crossing_point(road, tangent, 6, 4))

    def test_crossing_rejects_two_usable_intersections_as_ambiguous(self):
        road = arc_track((50, 0), 0, radius=50, degrees=-180)
        rail = arc_track((-10, 0), 0, radius=50, degrees=180)
        self.assertIsNone(crossing_point(road, rail, 6, 4))


if __name__ == "__main__":
    unittest.main()
