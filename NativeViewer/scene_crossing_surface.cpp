#include "scene_crossing_surface.h"
#include "scene_curve.h"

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

constexpr float radians = std::numbers::pi_v<float> / 180.f;

// Signed perpendicular distance to a circular centreline. Rationalising
// the difference of radii keeps shallow curves as precise as straight ones.
float lateral(float x, float z, float curvature) {
    if (!curvature) return x;
    return (2*x - curvature*(x*x + z*z)) / (1 + std::hypot(1 - curvature*x, curvature*z));
}

// Project unmodified mesh coordinates onto the other line's local normal.
// Positive distances advance along this piece. Keep the two original mesh
// coordinates so the clipper can interpolate UVs without unbending a model.
struct CrossAxis {
    SceneCurveFrame origin;
    float cosine, sine, sign, curvature, station;
    float min_along, max_along;

    CrossAxis(float length, float turn, float at, float angle,
              float other_length, float other_turn, float other_station)
        : origin(scene_curve_frame(length, turn, at)), cosine(std::cos(origin.yaw + angle)),
          sine(std::sin(origin.yaw + angle)), sign(std::sin(angle) > 0 ? -1.f : 1.f),
          curvature(other_turn*radians/other_length), station(at),
          min_along(-other_length*.5f - other_station), max_along(other_length*.5f - other_station) {
        if (std::abs(cosine) < .000001f) cosine = 0;
    }

    float operator()(float x, float z) const {
        x -= origin.x;
        z -= origin.z;
        const float across = x*cosine - z*sine, along = x*sine + z*cosine;
        const float offset = sign*lateral(across, along, curvature);
        // Beyond the other segment a bend can meet the extension of its
        // circle again. Keep the clip on the actual finite crossing.
        const float arc = curvature ? std::atan2(along*curvature, 1-across*curvature)/curvature : along;
        const float beyond = std::max(min_along-arc, arc-max_along);
        if (beyond > 0) {
            const float forward = x*std::sin(origin.yaw) + z*std::cos(origin.yaw);
            return station + std::copysign(std::hypot(offset, beyond), forward);
        }
        return station + offset;
    }
};

struct ClipVertex : RoadPreviewVertex { float distance; };

struct Polygon {
    std::array<ClipVertex, 5> vertices;
    std::size_t count{};
};

ClipVertex interpolate(const ClipVertex& a, const ClipVertex& b, float t, float distance) {
    constexpr std::array attributes{&RoadPreviewVertex::x, &RoadPreviewVertex::y, &RoadPreviewVertex::z,
        &RoadPreviewVertex::u, &RoadPreviewVertex::v, &RoadPreviewVertex::tangent_x, &RoadPreviewVertex::tangent_y,
        &RoadPreviewVertex::tangent_z, &RoadPreviewVertex::normal_x, &RoadPreviewVertex::normal_y,
        &RoadPreviewVertex::normal_z, &RoadPreviewVertex::alpha};
    ClipVertex vertex;
    for (const auto attribute : attributes) vertex.*attribute = std::lerp(a.*attribute, b.*attribute, t);
    vertex.distance = distance;
    return vertex;
}

Polygon cut(const Polygon& polygon, float boundary, bool keep_after) {
    Polygon output;
    if (polygon.count == 0) return output;
    const auto inside = [=](float z) { return keep_after ? z >= boundary : z <= boundary; };
    auto previous = polygon.vertices[polygon.count - 1];
    for (std::size_t i = 0; i < polygon.count; ++i) {
        const auto& current = polygon.vertices[i];
        if (inside(previous.distance) != inside(current.distance) && previous.distance != boundary && current.distance != boundary)
            output.vertices[output.count++] = interpolate(previous, current,
                (boundary - previous.distance) / (current.distance - previous.distance), boundary);
        if (inside(current.distance)) output.vertices[output.count++] = current;
        previous = current;
    }
    return output;
}

template<class Adjust>
void reshape(RoadPreviewLayer& layer, std::span<const Band> bands, const CrossAxis& axis, Adjust adjust) {
    auto original_vertices = std::move(layer.vertices);
    auto original_indices = std::move(layer.indices);
    layer.vertices.clear();
    layer.indices.clear();
    layer.vertices.reserve(original_vertices.size());
    layer.indices.reserve(original_indices.size());
    const auto sample = [&](const RoadPreviewVertex& v) { return ClipVertex{v, axis(v.x, v.z)}; };
    const auto emit = [&](auto& recurse, ClipVertex a, ClipVertex b, ClipVertex c, int depth) -> void {
        const auto first = std::min({a.distance, b.distance, c.distance});
        const auto last = std::max({a.distance, b.distance, c.distance});
        // A wide lane can span a visible part of a tight rail curve. Refine
        // only triangles touching the cut until chord error is below 1 cm.
        if (axis.curvature && depth < 8 && first < bands.back().first + 1 && last > bands.front().last - 1) {
            for (int edge = 0; edge < 3; ++edge) {
                auto mid = interpolate(a, b, .5f, std::midpoint(a.distance, b.distance));
                const float exact = axis(mid.x, mid.z);
                if (std::abs(mid.distance - exact) > .01f) {
                    mid.distance = exact;
                    recurse(recurse, a, mid, c, depth+1);
                    recurse(recurse, mid, b, c, depth+1);
                    return;
                }
                std::swap(a, b);
                std::swap(b, c);
            }
        }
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
    };
    for (std::size_t i = 0; i + 2 < original_indices.size(); i += 3)
        emit(emit, sample(original_vertices.at(original_indices[i])),
             sample(original_vertices.at(original_indices[i+1])), sample(original_vertices.at(original_indices[i+2])), 0);
}

bool rail_bed(const RoadPreviewLayer& layer) {
    return layer.shader_profile == SurfaceShaderProfile::RailBallast ||
        layer.shader_profile == SurfaceShaderProfile::RailRibbon;
}

float base_height(const RoadPreviewData& road) {
    // All network meshes are fitted before terrain draping. The nearest
    // sample may already be on an adjacent track's approach.
    float y = limit;
    for (const auto& route : road.motion_routes)
        for (const auto& point : route.points) y = std::min(y, point[1]);
    return y == limit ? 0.f : y;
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

    void fit(ClipVertex& vertex, const Band& band, const CrossAxis& axis) const {
        const float delta = target_delta(vertex.y);
        vertex.y += delta * weight(vertex.distance);
        const float middle = std::midpoint(band.first, band.last);
        float grade = 0.f;
        if (middle > start && middle < near_deck) grade = delta / (near_deck - start);
        if (middle > far_deck && middle < end) grade = -delta / (end - far_deck);
        if (grade == 0.f) return;
        const float gx = grade * axis.cosine * axis.sign, gz = -grade * axis.sine * axis.sign;
        vertex.normal_x -= vertex.normal_y * gx;
        vertex.normal_z -= vertex.normal_y * gz;
        vertex.tangent_y += vertex.tangent_x * gx + vertex.tangent_z * gz;
        for (const auto basis : {std::array{&vertex.normal_x, &vertex.normal_y, &vertex.normal_z},
                                std::array{&vertex.tangent_x, &vertex.tangent_y, &vertex.tangent_z}}) {
            const float length = std::hypot(*basis[0], *basis[1], *basis[2]);
            if (length > 0) for (auto component : basis) *component /= length;
        }
    }
};

void fit_route(PreviewRoute& route, const Approach& approach, const CrossAxis& axis) {
    if (route.points.empty()) return;
    const auto original = std::move(route.points);
    route.points.clear();
    route.points.reserve(original.size() + 4);
    const auto append = [&](std::array<float, 3> point) {
        point[1] += approach.target_delta(point[1]) * approach.weight(axis(point[0], point[2]));
        route.points.push_back(point);
    };
    append(original.front());
    for (std::size_t i = 1; i < original.size(); ++i) {
        const auto& a = original[i - 1];
        const auto& b = original[i];
        std::array cuts{approach.start, approach.near_deck, approach.far_deck, approach.end};
        const float da = axis(a[0], a[2]), db = axis(b[0], b[2]);
        if (da > db) std::ranges::reverse(cuts);
        for (const float z : cuts) {
            if (z <= std::min(da, db) || z >= std::max(da, db)) continue;
            const float t = (z - da) / (db - da);
            append({std::lerp(a[0], b[0], t), std::lerp(a[1], b[1], t), std::lerp(a[2], b[2], t)});
        }
        append(b);
    }
}

} // namespace

void fit_crossing_surface(RoadPreviewData& road, float road_station, RoadPreviewData& rail, float rail_station,
                          float road_curve, float rail_curve, float angle_degrees) {
    if (&road == &rail || road.junction_scene || road.bridge_scene || rail.bridge_scene || rail.rail_tunnel_scene ||
        rail.elevated_guideway || !std::isfinite(road_station) || !std::isfinite(rail_station) ||
        !std::isfinite(road.length) || !std::isfinite(rail.length) || !std::isfinite(road.width) ||
        !std::isfinite(rail.width) || road.length <= 0.f || rail.length <= 0.f || road.width <= 0.f || rail.width <= 0.f)
        throw std::invalid_argument("A level crossing requires ground road and rail sections.");

    const float angle = angle_degrees * radians;
    const float projection = std::abs(std::sin(angle));
    if (!std::isfinite(projection) || projection < .7071f)
        throw std::invalid_argument("Level crossings need at least a 45 degree angle.");
    const CrossAxis on_road(road.length, road_curve, road_station, angle, rail.length, rail_curve, rail_station);
    const CrossAxis on_rail(rail.length, rail_curve, rail_station, -angle, road.length, road_curve, road_station);
    const float rail_k = rail_curve*radians/rail.length, road_k = road_curve*radians/road.length;

    float rail_inner = limit, rail_outer = 0.f, railhead = -limit;
    float bed_half_width = rail.width * .5f;
    bool left_rail = false, right_rail = false;
    for (const auto& layer : rail.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::RailTrack && !layer.indices.empty()) {
            for (const auto& vertex : layer.vertices) {
                const float offset = lateral(vertex.x, vertex.z, rail_k);
                left_rail |= offset < 0.f;
                right_rail |= offset > 0.f;
                rail_inner = std::min(rail_inner, std::abs(offset));
                rail_outer = std::max(rail_outer, std::abs(offset));
                railhead = std::max(railhead, vertex.y);
            }
        } else if (rail_bed(layer)) {
            for (const auto& vertex : layer.vertices) bed_half_width = std::max(bed_half_width, std::abs(lateral(vertex.x, vertex.z, rail_k)));
        }
    }
    if (!left_rail || !right_rail || rail_inner <= flange_clearance || railhead < 0.f)
        throw std::invalid_argument("A level crossing requires two exposed running rails.");

    float road_half_width = road.width * .5f;
    for (const auto& layer : road.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::Road && layer.road_user_surface)
            for (const auto& vertex : layer.vertices) road_half_width = std::max(road_half_width, std::abs(lateral(vertex.x, vertex.z, road_k)));
    }
    const float gap_inner = rail_inner - flange_clearance, gap_outer = rail_outer + flange_clearance;
    const float deck_half_length = std::max(bed_half_width, gap_outer) + .25f;
    const float deck = railhead - deck_below_head;
    const float rise = deck - base_height(road);
    const float ramp_length = std::max(4.f, std::abs(rise) * 12.f);
    const float near_deck = road_station - deck_half_length, far_deck = road_station + deck_half_length;
    const float start = std::max(road_station - (road.length * .5f + road_station)*projection, near_deck - ramp_length);
    const float end = std::min(road_station + (road.length * .5f - road_station)*projection, far_deck + ramp_length);
    if (near_deck - start < .25f || end - far_deck < .25f ||
        std::abs(rail_station) + road_half_width/projection >= rail.length * .5f)
        throw std::invalid_argument("The level crossing needs track across the road and space for both approaches.");

    const Approach approach{start, near_deck, far_deck, end, rise, deck};
    const std::array road_bands{Band{-limit, start}, Band{start, near_deck},
        Band{near_deck, road_station - gap_outer}, Band{road_station - gap_inner, road_station + gap_inner},
        Band{road_station + gap_outer, far_deck}, Band{far_deck, end}, Band{end, limit}};
    const std::array clear_crossing{Band{-limit, near_deck}, Band{far_deck, limit}};
    for (auto& layer : road.layers) {
        if (layer.shader_profile == SurfaceShaderProfile::Road) {
            reshape(layer, road_bands, on_road, [&](auto& vertex, const auto& band) { approach.fit(vertex, band, on_road); });
        } else if (layer.shader_profile == SurfaceShaderProfile::Fence) {
            reshape(layer, clear_crossing, on_road, [&](auto& vertex, const auto&) { vertex.y += approach.lift(vertex.distance); });
        }
    }
    const std::array rail_bands{Band{-limit, rail_station - road_half_width}, Band{rail_station + road_half_width, limit}};
    for (auto& layer : rail.layers) {
        if (rail_bed(layer)) reshape(layer, rail_bands, on_rail, [](auto&, const auto&) {});
    }
    const auto empty_layer = [](const auto& layer) { return layer.indices.empty(); };
    std::erase_if(road.layers, empty_layer);
    std::erase_if(rail.layers, empty_layer);
    std::erase_if(rail.accessories, [&](const auto& object) {
        const bool blocks_road = object.shader_profile == ModelShaderProfile::Sleeper || object.id.starts_with("rail_mast_");
        return blocks_road && std::abs(on_rail(object.x, object.z) - rail_station) <= road_half_width + sleeper_clearance;
    });
    const auto on_road_deck = [&](const auto& object) {
        const float distance = on_road(object.x, object.z);
        return distance >= near_deck && distance <= far_deck;
    };
    const auto fit_road_objects = [&](auto& objects) {
        std::erase_if(objects, on_road_deck);
        for (auto& object : objects) object.y += approach.lift(on_road(object.x, object.z));
    };
    fit_road_objects(road.accessories);
    fit_road_objects(road.trees);
    fit_road_objects(road.edit_targets);
    for (auto& season : road.seasonal_citizens) fit_road_objects(season);
    // Keep an overhanging lamp head attached to its pole. Only the pool
    // follows the pavement directly below the emitter.
    const auto source_distance = [&](const RoadPreviewLight& light) {
        return light.pole ? on_road((*light.pole)[0],(*light.pole)[1]) : on_road(light.x,light.z);
    };
    std::erase_if(road.lights, [&](const auto& light) {
        const auto distance=source_distance(light);
        return distance>=near_deck && distance<=far_deck;
    });
    for (auto& light : road.lights) {
        light.y += approach.lift(source_distance(light));
        light.ground_height += approach.lift(on_road(light.x, light.z));
        if (!light.ground_texture.empty()) light.ground_position[1] += approach.lift(on_road(light.ground_position[0], light.ground_position[2]));
    }
    for (auto& route : road.motion_routes) fit_route(route, approach, on_road);
}

} // namespace native_viewer
