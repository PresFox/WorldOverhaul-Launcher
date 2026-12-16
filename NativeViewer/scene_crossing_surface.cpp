#include "scene_crossing_surface.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <limits>
#include <numeric>
#include <span>
#include <stdexcept>

namespace native_viewer {
namespace {

constexpr float limit = std::numeric_limits<float>::max();
constexpr float deck_below_head = .04f;
constexpr float flange_clearance = .035f;
constexpr float sleeper_clearance = .35f;

struct Band { float first, last; };

struct Polygon {
    std::array<RoadPreviewVertex, 5> vertices;
    std::size_t count{};
};

RoadPreviewVertex at_station(const RoadPreviewVertex& a, const RoadPreviewVertex& b, float z) {
    constexpr std::array attributes{&RoadPreviewVertex::x, &RoadPreviewVertex::y, &RoadPreviewVertex::u,
        &RoadPreviewVertex::v, &RoadPreviewVertex::tangent_x, &RoadPreviewVertex::tangent_y,
        &RoadPreviewVertex::tangent_z, &RoadPreviewVertex::normal_x, &RoadPreviewVertex::normal_y,
        &RoadPreviewVertex::normal_z, &RoadPreviewVertex::alpha};
    const float t = (z - a.z) / (b.z - a.z);
    RoadPreviewVertex vertex;
    for (const auto attribute : attributes) vertex.*attribute = std::lerp(a.*attribute, b.*attribute, t);
    vertex.z = z;
    return vertex;
}

Polygon cut(const Polygon& polygon, float boundary, bool keep_after) {
    Polygon output;
    if (polygon.count == 0) return output;
    const auto inside = [=](float z) { return keep_after ? z >= boundary : z <= boundary; };
    auto previous = polygon.vertices[polygon.count - 1];
    for (std::size_t i = 0; i < polygon.count; ++i) {
        const auto& current = polygon.vertices[i];
        if (inside(previous.z) != inside(current.z) && previous.z != boundary && current.z != boundary)
            output.vertices[output.count++] = at_station(previous, current, boundary);
        if (inside(current.z)) output.vertices[output.count++] = current;
        previous = current;
    }
    return output;
}

template<class Adjust>
void reshape(RoadPreviewLayer& layer, std::span<const Band> bands, Adjust adjust) {
    auto original_vertices = std::move(layer.vertices);
    auto original_indices = std::move(layer.indices);
    layer.vertices.clear();
    layer.indices.clear();
    layer.vertices.reserve(original_vertices.size());
    layer.indices.reserve(original_indices.size());
    for (std::size_t i = 0; i + 2 < original_indices.size(); i += 3) {
        const auto& a = original_vertices.at(original_indices[i]);
        const auto& b = original_vertices.at(original_indices[i + 1]);
        const auto& c = original_vertices.at(original_indices[i + 2]);
        const auto first = std::min({a.z, b.z, c.z});
        const auto last = std::max({a.z, b.z, c.z});
        for (const auto& band : bands) {
            // A vertical face belongs to one band even at a shared boundary.
            if (first == last ? first < band.first || first >= band.last : last <= band.first || first >= band.last)
                continue;
            Polygon polygon{{a, b, c}, 3};
            if (first < band.first) polygon = cut(polygon, band.first, true);
            if (last > band.last) polygon = cut(polygon, band.last, false);
            if (polygon.count < 3) continue;
            const auto base = static_cast<std::uint32_t>(layer.vertices.size());
            for (std::size_t vertex = 0; vertex < polygon.count; ++vertex) {
                adjust(polygon.vertices[vertex], band);
                layer.vertices.push_back(polygon.vertices[vertex]);
            }
            for (std::uint32_t vertex = 1; vertex + 1 < polygon.count; ++vertex)
                layer.indices.insert(layer.indices.end(), {base, base + vertex, base + vertex + 1});
        }
    }
}

bool rail_bed(const RoadPreviewLayer& layer) {
    return layer.shader_profile == SurfaceShaderProfile::RailBallast ||
        layer.shader_profile == SurfaceShaderProfile::RailRibbon;
}

float road_height_near(const RoadPreviewData& road, float station) {
    float distance = limit, y = 0.f;
    for (const auto& route : road.motion_routes) {
        for (const auto& point : route.points) {
            const float gap = std::abs(point[2] - station);
            if (gap < distance) { distance = gap; y = point[1]; }
        }
    }
    return y;
}

struct Approach {
    float start, near_deck, far_deck, end, rise, deck;

    float weight(float z) const {
        if (z < near_deck) return std::clamp((z - start) / (near_deck - start), 0.f, 1.f);
        if (z > far_deck) return std::clamp((end - z) / (end - far_deck), 0.f, 1.f);
        return 1.f;
    }

    float lift(float z) const { return rise * weight(z); }

    float target_delta(float y) const { return std::min(rise, deck + .015f - y); }

    void fit(RoadPreviewVertex& vertex, const Band& band) const {
        const float delta = target_delta(vertex.y);
        vertex.y += delta * weight(vertex.z);
        const float middle = std::midpoint(band.first, band.last);
        float grade = 0.f;
        if (middle > start && middle < near_deck) grade = delta / (near_deck - start);
        if (middle > far_deck && middle < end) grade = -delta / (end - far_deck);
        if (grade == 0.f) return;
        vertex.normal_z -= vertex.normal_y * grade;
        vertex.tangent_y += vertex.tangent_z * grade;
        for (const auto basis : {std::array{&vertex.normal_x, &vertex.normal_y, &vertex.normal_z},
                                std::array{&vertex.tangent_x, &vertex.tangent_y, &vertex.tangent_z}}) {
            const float length = std::hypot(*basis[0], *basis[1], *basis[2]);
            if (length > 0) for (auto component : basis) *component /= length;
        }
    }
};

void fit_route(PreviewRoute& route, const Approach& approach) {
    if (route.points.empty()) return;
    const auto original = std::move(route.points);
    route.points.clear();
    route.points.reserve(original.size() + 4);
    const auto append = [&](std::array<float, 3> point) {
        point[1] += approach.target_delta(point[1]) * approach.weight(point[2]);
        route.points.push_back(point);
    };
    append(original.front());
    for (std::size_t i = 1; i < original.size(); ++i) {
        const auto& a = original[i - 1];
        const auto& b = original[i];
        std::array cuts{approach.start, approach.near_deck, approach.far_deck, approach.end};
        if (a[2] > b[2]) std::ranges::reverse(cuts);
        for (const float z : cuts) {
            if (z <= std::min(a[2], b[2]) || z >= std::max(a[2], b[2])) continue;
            const float t = (z - a[2]) / (b[2] - a[2]);
            append({std::lerp(a[0], b[0], t), std::lerp(a[1], b[1], t), z});
        }
        append(b);
    }
}

} // namespace

void fit_crossing_surface(RoadPreviewData& road, float road_station, RoadPreviewData& rail, float rail_station) {
    if (&road == &rail || road.junction_scene || road.bridge_scene || rail.bridge_scene || rail.rail_tunnel_scene ||
        rail.elevated_guideway || !std::isfinite(road_station) || !std::isfinite(rail_station) ||
        !std::isfinite(road.length) || !std::isfinite(rail.length) || !std::isfinite(road.width) ||
        !std::isfinite(rail.width) || road.length <= 0.f || rail.length <= 0.f || road.width <= 0.f || rail.width <= 0.f)
        throw std::invalid_argument("A level crossing requires straight ground road and rail sections.");

    // Both conventional running rails are symmetric about local X=0. Taking
    // absolute coordinates makes the fit independent of the 90-degree turn's sign.
    float rail_inner = limit, rail_outer = 0.f, railhead = -limit;
    float bed_half_width = rail.width * .5f;
    bool left_rail = false, right_rail = false;
    for (const auto& layer : rail.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::RailTrack && !layer.indices.empty()) {
            for (const auto& vertex : layer.vertices) {
                left_rail |= vertex.x < 0.f;
                right_rail |= vertex.x > 0.f;
                rail_inner = std::min(rail_inner, std::abs(vertex.x));
                rail_outer = std::max(rail_outer, std::abs(vertex.x));
                railhead = std::max(railhead, vertex.y);
            }
        } else if (rail_bed(layer)) {
            for (const auto& vertex : layer.vertices) bed_half_width = std::max(bed_half_width, std::abs(vertex.x));
        }
    }
    if (!left_rail || !right_rail || rail_inner <= flange_clearance || railhead < 0.f)
        throw std::invalid_argument("A level crossing requires two exposed running rails.");

    float road_half_width = road.width * .5f;
    for (const auto& layer : road.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::Road && layer.road_user_surface)
            for (const auto& vertex : layer.vertices) road_half_width = std::max(road_half_width, std::abs(vertex.x));
    }
    const float gap_inner = rail_inner - flange_clearance, gap_outer = rail_outer + flange_clearance;
    const float deck_half_length = std::max(bed_half_width, gap_outer) + .25f;
    const float deck = railhead - deck_below_head;
    const float rise = deck - road_height_near(road, road_station);
    const float ramp_length = std::max(4.f, std::abs(rise) * 12.f);
    const float near_deck = road_station - deck_half_length, far_deck = road_station + deck_half_length;
    const float start = std::max(-road.length * .5f, near_deck - ramp_length);
    const float end = std::min(road.length * .5f, far_deck + ramp_length);
    if (near_deck - start < .25f || end - far_deck < .25f ||
        std::abs(rail_station) + road_half_width >= rail.length * .5f)
        throw std::invalid_argument("The level crossing needs track across the road and space for both approaches.");

    const Approach approach{start, near_deck, far_deck, end, rise, deck};
    const std::array road_bands{Band{-limit, start}, Band{start, near_deck},
        Band{near_deck, road_station - gap_outer}, Band{road_station - gap_inner, road_station + gap_inner},
        Band{road_station + gap_outer, far_deck}, Band{far_deck, end}, Band{end, limit}};
    const std::array clear_crossing{Band{-limit, near_deck}, Band{far_deck, limit}};
    for (auto& layer : road.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::Road) {
            reshape(layer, road_bands, [&](auto& vertex, const auto& band) { approach.fit(vertex, band); });
        } else if (layer.shader_profile == SurfaceShaderProfile::Fence) {
            reshape(layer, clear_crossing, [&](auto& vertex, const auto&) { vertex.y += approach.lift(vertex.z); });
        }
    }
    const std::array rail_bands{Band{-limit, rail_station - road_half_width}, Band{rail_station + road_half_width, limit}};
    for (auto& layer : rail.layers) {
        if (rail_bed(layer)) reshape(layer, rail_bands, [](auto&, const auto&) {});
    }
    const auto empty_layer = [](const auto& layer) { return layer.indices.empty(); };
    std::erase_if(road.layers, empty_layer);
    std::erase_if(rail.layers, empty_layer);
    std::erase_if(rail.accessories, [&](const auto& object) {
        const bool blocks_road = object.shader_profile == ModelShaderProfile::Sleeper || object.id.starts_with("rail_mast_");
        return blocks_road && std::abs(object.z - rail_station) <= road_half_width + sleeper_clearance;
    });
    const auto on_road_deck = [&](const auto& object) { return object.z >= near_deck && object.z <= far_deck; };
    const auto fit_road_objects = [&](auto& objects) {
        std::erase_if(objects, on_road_deck);
        for (auto& object : objects) object.y += approach.lift(object.z);
    };
    fit_road_objects(road.accessories);
    fit_road_objects(road.trees);
    fit_road_objects(road.edit_targets);
    for (auto& season : road.seasonal_citizens) fit_road_objects(season);
    std::erase_if(road.lights, on_road_deck);
    for (auto& light : road.lights) {
        const float lift = approach.lift(light.z);
        light.y += lift;
        light.ground_height += lift;
        if (!light.ground_texture.empty()) light.ground_position[1] += approach.lift(light.ground_position[2]);
    }
    for (auto& route : road.motion_routes) fit_route(route, approach);
}

} // namespace native_viewer
