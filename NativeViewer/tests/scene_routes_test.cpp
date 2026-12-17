#include "scene_routes.h"
#include "scene_file.h"

#include <algorithm>
#include <cmath>
#include <iostream>
#include <stdexcept>

namespace {

using namespace native_viewer;
using Point = std::array<float, 3>;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

bool near(double actual, double expected) { return std::abs(actual - expected) < .001; }

const PreviewRoute& route_named(const RoadPreviewData& data, std::string_view id) {
    const auto found = std::ranges::find_if(data.motion_routes, [&](const auto& route) { return route.id == id; });
    if (found == data.motion_routes.end()) throw std::runtime_error("Missing junction route " + std::string(id));
    return *found;
}

RoadPreviewData junction(bool tee) {
    RoadPreviewData data;
    data.length = 40.f;
    data.width = 8.f;
    const auto west = tee ? "road_side_t_lane_" : "road_side_cross_left_lane_";
    data.motion_routes = {
        {"road_lane_0_ab", {{1.5f, .02f, -20.f}, {1.5f, .02f, 20.f}}},
        {"road_lane_1_ba", {{-1.5f, .02f, 20.f}, {-1.5f, .02f, -20.f}}},
        {std::string(west) + "0_ab", {{-20.f, .02f, -1.5f}, {-4.8f, .02f, -1.5f}}},
        {std::string(west) + "1_ba", {{-4.8f, .02f, 1.5f}, {-20.f, .02f, 1.5f}}},
    };
    if (!tee) {
        data.motion_routes.push_back({"road_side_cross_right_lane_0_ab", {{4.8f, .02f, -1.5f}, {20.f, .02f, -1.5f}}});
        data.motion_routes.push_back({"road_side_cross_right_lane_1_ba", {{20.f, .02f, 1.5f}, {4.8f, .02f, 1.5f}}});
    }
    return data;
}

void test_tee() {
    auto data = junction(true);
    SceneSegment segment;
    segment.id = "tee";
    segment.kind = SceneSegmentKind::Tee;
    segment.traffic_lights = true;
    segment.green = "side";
    prepare_scene_routes(data, segment);
    check(data.motion_routes.size() == 6, "two-way T should have six directed movements");
    check(data.motion_routes.front().id == "road_lane_0_ab" && data.motion_routes.front().turns.empty(),
        "existing main through route should be retained and listed first");
    const auto& left = route_named(data, "road_lane_0_ab__turn__road_side_t_lane_1_ba");
    check(left.points.front() == Point{1.5f, .02f, -20.f} && left.points.back() == Point{-20.f, .02f, 1.5f} &&
        left.points.size() > 12, "northbound route did not smoothly turn onto the T's west arm");
    check(left.stops.size() == 1 && left.stops.front().id == "tee" && near(left.stops.front().distance, 15),
        "red approach did not get the approximate stop line");
    check(left.turns.size() == 1 && left.turns.front().left && near(left.turns.front().start, 15.5) &&
        left.turns.front().end > left.turns.front().start, "left blinker interval was lost");
    const auto& side = route_named(data, "road_side_t_lane_0_ab__turn__road_lane_0_ab");
    check(side.stops.empty(), "side-green approach should be clear");
    const auto& right = route_named(data, "road_lane_1_ba__turn__road_side_t_lane_1_ba");
    check(right.turns.size() == 1 && !right.turns.front().left, "right turn selected the left blinker");

    data = junction(true);
    data.motion_routes.pop_back(); // West leg is one-way towards the junction.
    segment.green = "none";
    prepare_scene_routes(data, segment);
    check(data.motion_routes.size() == 4 && std::ranges::all_of(data.motion_routes, [](const auto& route) {
        return route.points.back()[0] != -20.f && route.stops.size() == 1;
    }), "a one-way arm permitted wrong-way travel or all-red left an approach clear");
}

void test_cross() {
    auto data = junction(false);
    SceneSegment segment;
    segment.id = "cross";
    segment.kind = SceneSegmentKind::Cross;
    segment.traffic_lights = true;
    prepare_scene_routes(data, segment);
    check(data.motion_routes.size() == 12, "two-way X should allow four through routes and eight turns");
    const auto& across = route_named(data, "road_side_cross_left_lane_0_ab__through__road_side_cross_right_lane_0_ab");
    check(across.points.front()[0] == -20.f && across.points.back()[0] == 20.f && across.turns.empty() &&
        across.stops.size() == 1 && near(across.stops.front().distance, 15), "west-to-east through route was lost");
    check(std::ranges::all_of(data.motion_routes, [](const auto& route) {
        const auto& begin = route.points.front();
        const auto& end = route.points.back();
        return (begin[0] != end[0] || std::abs(begin[0]) < 20.f) &&
            (begin[2] != end[2] || std::abs(begin[2]) < 20.f);
    }), "same-arm U-turn was emitted");
    check(route_named(data, "road_lane_0_ab").stops.empty(), "main green approach was stopped");

    data = junction(false);
    segment.traffic_lights = false;
    segment.green = "none";
    prepare_scene_routes(data, segment);
    check(std::ranges::all_of(data.motion_routes, [](const auto& route) { return route.stops.empty(); }),
        "an unsignalled junction emitted traffic-light stops");
}

void test_search() {
    const std::vector<PreviewRoute> routes{
        {"street:out", {{0, 0, -12}, {0, 0, -8}}},
        {"street2:out", {{0, 0, -16}, {0, 0, -12}}},
        {"long:via", {{0, 0, -8}, {0, 0, -7}, {4, 0, -4}, {0, 0, -1}, {0, 0, 0}}},
        {"short:via", {{0, 0, -7.9f}, {0, 0, 0}}, false, {{"red", 5}}, {{2, 4, true}}},
        {"exit:out", {{0, 0, 0}, {0, 0, 5}}},
        {"wrong:back", {{0, 0, -8}, {0, 0, -11}}},
        {"rail:out", {{0, 0, -8}, {0, 0, 0}}, true},
        {"cut:out", {{0, 0, -10}, {0, 0, 0}}},
        {"parallel:out", {{1.5f, 0, -8}, {1.5f, 0, 0}}},
        {"almost:back", {{0, 0, -8.1f}, {0, 0, 0}}},
    };

    check(find_scene_route(routes, "street", "").id == "street:out" &&
        find_scene_route(routes, "street:out", "").id == "street:out", "from-only selector changed the route ID");
    const auto route = find_scene_route(routes, "street", "exit");
    check(route.id == "street:out->exit:out" && route.points.size() == 5 && route.points.back()[2] == 5,
        "shortest directed path or exact shared-endpoint deduplication failed");
    check(route.stops.size() == 1 && route.stops.front().id == "red" && near(route.stops.front().distance, 9.1),
        "stop on a later segment did not account for the stitched distance and gap");
    check(route.turns.size() == 1 && near(route.turns.front().start, 6.1) && near(route.turns.front().end, 8.1) &&
        route.turns.front().left, "turn interval was not carried into the stitched route");
    for (const auto* target : {"wrong:back", "cut", "parallel", "rail", "almost", "stree"}) {
        bool rejected = false;
        try { (void)find_scene_route(routes, "street", target); }
        catch (const std::invalid_argument&) { rejected = true; }
        check(rejected, "an incompatible endpoint or partial segment selector was accepted");
    }
}

void test_separated_levels() {
    const std::vector<PreviewRoute> routes{
        {"lower:out", {{0, 0, -10}, {0, 0, 0}},true},
        {"lower2:out", {{0, 0, 0}, {0, 0, 10}},true},
        {"upper:out", {{0, 8, -10}, {0, 8, 0}},true},
        {"upper2:out", {{0, 8, 0}, {0, 8, 10}},true},
    };
    const auto lower = find_scene_route(routes, "lower", "lower2");
    check(lower.id == "lower:out->lower2:out", "same-level directed routes should still connect");
    for (const auto& [from,to] : {std::pair{"lower", "upper2"}, std::pair{"upper", "lower2"}}) {
        bool rejected = false;
        try { (void)find_scene_route(routes, from, to); }
        catch (const std::invalid_argument&) { rejected = true; }
        check(rejected, "route search connected endpoints on vertically separated levels");
    }
}

} // namespace

int main() {
    try {
        test_tee();
        test_cross();
        test_search();
        test_separated_levels();
    } catch (const std::exception& e) {
        std::cerr << e.what() << '\n';
        return 1;
    }
    return 0;
}
