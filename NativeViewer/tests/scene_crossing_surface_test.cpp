#include "scene_crossing_surface.h"
#include "scene_curve.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <iostream>
#include <stdexcept>

namespace {

using namespace native_viewer;

constexpr float epsilon = .00001f;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

bool near(float actual, float expected) {
    return std::abs(actual - expected) < epsilon;
}

RoadPreviewLayer strip(std::string id, SurfaceShaderProfile profile, float x0, float x1, float y,
    float z0 = -20.f, float z1 = 20.f) {
    RoadPreviewLayer layer;
    layer.id = std::move(id);
    layer.material_path = "sample.mtl";
    layer.shader_profile = profile;
    layer.native_uv = true;
    const auto vertex = [=](float x, float z) {
        return RoadPreviewVertex{x, y, z, x, z * .1f, 0.f, 1.f};
    };
    layer.vertices = {vertex(x0, z0), vertex(x1, z0), vertex(x0, z1), vertex(x1, z1)};
    layer.indices = {0, 2, 1, 1, 2, 3};
    return layer;
}

RoadPreviewAccessory prop(std::string id, float z, ModelShaderProfile profile = ModelShaderProfile::Generic) {
    RoadPreviewAccessory object;
    object.id = std::move(id);
    object.z = z;
    object.shader_profile = profile;
    return object;
}

bool no_triangles_between(const RoadPreviewLayer& layer, float first, float last) {
    for (std::size_t i = 0; i + 2 < layer.indices.size(); i += 3) {
        const auto bounds = std::minmax({layer.vertices[layer.indices[i]].z, layer.vertices[layer.indices[i + 1]].z,
            layer.vertices[layer.indices[i + 2]].z});
        if (bounds.first < last - epsilon && bounds.second > first + epsilon) return false;
    }
    return true;
}

RoadPreviewData make_road() {
    RoadPreviewData road;
    road.length = 40.f;
    road.width = 6.f;
    road.layers = {strip("asphalt", SurfaceShaderProfile::Road, -3.1f, 3.1f, .018f),
                   strip("road_wire", SurfaceShaderProfile::Wire, -.1f, .1f, 5.f)};
    road.motion_routes = {{"out", {{-1.5f, .018f, -20.f}, {-1.5f, .018f, 20.f}}},
                          {"back", {{1.5f, .018f, 20.f}, {1.5f, .018f, -20.f}}}};
    road.accessories = {prop("post_in_crossing", 3.f), prop("approach_post", 7.f), prop("distant_post", -9.f)};
    return road;
}

RoadPreviewData make_rail() {
    RoadPreviewData rail;
    rail.length = 40.f;
    rail.width = 3.f;
    rail.rail_scene = true;
    rail.layers = {strip("left_profile", SurfaceShaderProfile::RailTrack, -.78f, -.70f, .20f),
                   strip("right_profile", SurfaceShaderProfile::RailTrack, .70f, .78f, .20f),
                   strip("ballast", SurfaceShaderProfile::RailBallast, -2.2f, 2.2f, .08f),
                   strip("sleeper_ribbon", SurfaceShaderProfile::RailRibbon, -1.5f, 1.5f, .08f),
                   strip("rail_wire", SurfaceShaderProfile::RailWire, -.1f, .1f, 6.f)};
    rail.motion_routes = {{"train", {{0, .20f, -20.f}, {0, .20f, 20.f}}}};
    rail.accessories = {prop("sleeper_in_crossing", -2.f, ModelShaderProfile::Sleeper),
                        prop("sleeper_overhanging_edge", 1.3f, ModelShaderProfile::Sleeper),
                        prop("sleeper_clear", 1.6f, ModelShaderProfile::Sleeper),
                        prop("rail_mast_0", -2.f), prop("rail_mast_1", -8.f)};
    return rail;
}

void test_crossing() {
    auto road = make_road();
    auto rail = make_rail();
    fit_crossing_surface(road, 3.f, rail, -2.f);

    const auto& asphalt = road.layers.front();
    check(asphalt.material_path == "sample.mtl" && asphalt.native_uv && asphalt.indices.size() > 6,
        "asphalt material or approach tessellation was lost");
    check(no_triangles_between(asphalt, 3.f - .815f, 3.f - .665f) &&
        no_triangles_between(asphalt, 3.f + .665f, 3.f + .815f), "asphalt blocks a running rail or flangeway");
    bool near_ramp = false, far_ramp = false, deck = false;
    for (const auto& vertex : asphalt.vertices) {
        check(near(vertex.v, vertex.z * .1f) && near(vertex.u, vertex.x), "clipping changed the road texture phase");
        if (std::abs(vertex.z - 3.f) < 2.451f) {
            check(near(vertex.y, .16f), "crossing deck does not sit just below the railhead");
            deck = true;
        }
        near_ramp |= vertex.z < 1.f && vertex.normal_z < -.02f;
        far_ramp |= vertex.z > 5.f && vertex.normal_z > .02f;
        if (std::abs(vertex.z) > 18.f) check(near(vertex.y, .018f), "road away from the crossing moved");
    }
    check(near_ramp && far_ramp && deck, "both paved approaches and crossing slab must be present");
    check(road.layers[1].indices.size() == 6 && near(road.layers[1].vertices.front().y, 5.f), "road wire moved");
    for (std::size_t i = 0; i < 2; ++i) {
        check(rail.layers[i].indices.size() == 6 && near(rail.layers[i].vertices.front().y, .20f), "rail sections were cut");
        check(no_triangles_between(rail.layers[2 + i], -5.1f, 1.1f), "ballast or sleeper ribbon crosses the road");
    }
    check(rail.layers[4].indices.size() == 6 && near(rail.layers[4].vertices.front().y, 6.f), "rail wire moved");
    check(road.accessories.size() == 2 && road.accessories.front().id == "approach_post" &&
        road.accessories.front().y > 0.f && near(road.accessories.back().y, 0.f), "roadside props were not fitted or cleared");
    check(rail.accessories.size() == 2 && rail.accessories.front().id == "sleeper_clear" &&
        rail.accessories.back().id == "rail_mast_1", "an obstructing rail prop remains or a clear prop disappeared");

    const auto& out = road.motion_routes[0].points;
    const auto& back = road.motion_routes[1].points;
    check(out.size() == 6 && back.size() == 6 && out.front()[2] < out.back()[2] && back.front()[2] > back.back()[2],
        "motion routes lost their order or grade boundaries");
    for (const auto* points : {&out, &back}) {
        check(near((*points)[1][1], .018f) && near((*points)[2][1], .16f) && near((*points)[3][1], .16f) &&
            near((*points)[4][1], .018f), "traffic route does not follow the paved approaches");
    }
    check(rail.motion_routes.front().points.size() == 2 && near(rail.motion_routes.front().points.front()[1], .20f),
        "train route moved off the original railhead");
}

void test_curved_crossing() {
    auto road = make_road();
    auto rail = make_rail();
    // At a bend the rails can both have positive local X near an end.
    // Their width must be measured from the curved centreline.
    for (auto& layer : rail.layers) {
        for (auto& v : layer.vertices) {
            const auto pose = scene_curve_frame(rail.length, 45, v.z);
            v.z = pose.z - v.x*std::sin(pose.yaw);
            v.x = pose.x + v.x*std::cos(pose.yaw);
        }
    }
    fit_crossing_surface(road, 0, rail, 0, 0, 45, 70);
    bool deck = false;
    for (const auto& v : road.layers.front().vertices) {
        check(std::isfinite(v.y) && near(v.v,v.z*.1f), "skew cut lost surface height or UV");
        if (std::abs(v.z) < .5f && near(v.y,.16f)) deck = true;
    }
    check(deck && road.layers.front().indices.size() > 6, "curved crossing has no raised deck");
    check(rail.layers[0].indices.size() == 6, "curved track profile cut");
}

void test_invalid_crossings() {
    auto road = make_road();
    auto rail = make_rail();
    const auto rejected = [&](float road_station, float rail_station) {
        try {
            fit_crossing_surface(road, road_station, rail, rail_station);
        } catch (const std::invalid_argument&) {
            return true;
        }
        return false;
    };
    check(rejected(19.f, 0.f), "road ending inside the crossing was accepted");
    check(rejected(0.f, -18.f), "track ending inside the road was accepted");
    rail.layers.erase(rail.layers.begin());
    check(rejected(0.f, 0.f), "track without two exposed running rails was accepted");
    check(road.layers.front().vertices.size() == 4, "invalid crossing changed the input road");
}

} // namespace

int main() {
    try {
        test_crossing();
        test_curved_crossing();
        test_invalid_crossings();
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
    return 0;
}
