#pragma once

#include "terrain_scene.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <numeric>
#include <numbers>
#include <set>
#include <span>
#include <stdexcept>
#include <string_view>
#include <vector>

namespace native_viewer {

struct PreviewRunningGearPart {
    int index;
    std::string_view name;
    ModelBounds bounds;
};

struct PreviewBogieYaw {
    int index;
    float radians;
};

struct PreviewRunningGearState {
    bool enabled{};
    float speed_kmh{};
    double time_seconds{};
    std::span<const PreviewBogieYaw> bogie_yaws;
    std::optional<double> travel_metres{};
};

struct PreviewRunningGearPose {
    int index;
    std::array<float, 16> local_matrix;
};

namespace preview_running_gear_detail {

inline bool chassis(std::string_view name) {
    // Stock bogie frames use names such as chass01Shape and chass02Shape.
    return name.starts_with("chass") && name.size() > 5 && name[5] >= '0' && name[5] <= '9';
}

inline bool valid_axis(float minimum, float maximum) {
    return std::isfinite(minimum) && std::isfinite(maximum) && minimum <= maximum;
}

inline bool valid_bounds(const ModelBounds& bounds) {
    return valid_axis(bounds.minimum.x, bounds.maximum.x) &&
        valid_axis(bounds.minimum.y, bounds.maximum.y) &&
        valid_axis(bounds.minimum.z, bounds.maximum.z);
}

inline SceneVector center(const ModelBounds& bounds) {
    return {std::midpoint(bounds.minimum.x, bounds.maximum.x),
        std::midpoint(bounds.minimum.y, bounds.maximum.y),
        std::midpoint(bounds.minimum.z, bounds.maximum.z)};
}

inline SceneVector add(SceneVector a, SceneVector b) { return {a.x+b.x, a.y+b.y, a.z+b.z}; }
inline SceneVector subtract(SceneVector a, SceneVector b) { return {a.x-b.x, a.y-b.y, a.z-b.z}; }

struct PivotRotation {
    SceneVector pivot{};
    float cosine{1}, sine{};

    SceneVector rotate_x(SceneVector point) const {
        return {point.x, point.y*cosine-point.z*sine, point.y*sine+point.z*cosine};
    }

    SceneVector rotate_y(SceneVector point) const {
        return {point.x*cosine+point.z*sine, point.y, -point.x*sine+point.z*cosine};
    }
};

inline PivotRotation axle_roll(const PreviewRunningGearPart& part, const PreviewRunningGearState& state) {
    if (!part.name.starts_with("tire")) return {};
    const double radius = (static_cast<double>(part.bounds.maximum.y) - part.bounds.minimum.y) * 0.5;
    if (radius <= 0 || (!state.travel_metres && state.speed_kmh == 0)) return {};
    // Rail movement advances the roll by speed * 0.27 * elapsed / radius.
    // Reduce time by the period first to keep its product with the rate finite.
    constexpr double turn = 2 * std::numbers::pi_v<double>;
    const double rate = static_cast<double>(state.speed_kmh) * 0.27 / radius;
    const double angle = state.travel_metres ? std::fmod(*state.travel_metres, turn * radius) / radius
                                             : std::fmod(state.time_seconds, turn / std::abs(rate)) * rate;
    return {center(part.bounds), static_cast<float>(std::cos(angle)), static_cast<float>(std::sin(angle))};
}

inline int bogie_index(const PreviewRunningGearPart& part, std::span<const PreviewRunningGearPart> parts) {
    if (chassis(part.name)) return part.index;
    if (!part.name.starts_with("tire")) return -1;

    const float axle_z = center(part.bounds).z;
    int match = -1;
    for (const auto& candidate : parts) {
        if (!chassis(candidate.name) || axle_z < candidate.bounds.minimum.z || axle_z > candidate.bounds.maximum.z)
            continue;
        if (match >= 0) return -1;
        match = candidate.index;
    }
    return match;
}

inline PivotRotation bogie_rotation(const PreviewRunningGearPart& part,
    std::span<const PreviewRunningGearPart> parts, std::span<const PreviewBogieYaw> yaws) {
    const auto index = bogie_index(part, parts);
    const auto yaw = std::ranges::find(yaws, index, &PreviewBogieYaw::index);
    if (yaw == yaws.end()) return {};
    const auto bogie = std::ranges::find(parts, index, &PreviewRunningGearPart::index);
    return {center(bogie->bounds), std::cos(yaw->radians), std::sin(yaw->radians)};
}

inline std::array<float, 16> matrix(PivotRotation roll, PivotRotation yaw) {
    // Match TerrainScene's row-vector basis and translation in elements 12..14:
    // wheel roll about its own pivot, then yaw about the frame's pivot.
    const auto translate_roll = subtract(roll.pivot, roll.rotate_x(roll.pivot));
    const auto translate_yaw = subtract(yaw.pivot, yaw.rotate_y(yaw.pivot));
    const auto translation = add(yaw.rotate_y(translate_roll), translate_yaw);
    const auto x = yaw.rotate_y(roll.rotate_x({1,0,0}));
    const auto y = yaw.rotate_y(roll.rotate_x({0,1,0}));
    const auto z = yaw.rotate_y(roll.rotate_x({0,0,1}));
    return {x.x,x.y,x.z,0,y.x,y.y,y.z,0,z.x,z.y,z.z,0,translation.x,translation.y,translation.z,1};
}

}

// Supply all drawable native nodes once, using loaded, mirror-adjusted bounds.
// A wheel inherits bogie yaw only when exactly one numbered chassis frame spans
// its longitudinal center. This rigid preview does not infer a track pose.
// For each returned node, compose local_matrix * parentWorld. The enabled draw
// path replaces the whole-mesh submission, including for unchanged body nodes.
// Disabled returns no poses and leaves the caller's whole-mesh path available.
inline std::vector<PreviewRunningGearPose> preview_running_gear_pose(
    std::span<const PreviewRunningGearPart> parts, const PreviewRunningGearState& state) {
    using namespace preview_running_gear_detail;
    if (!state.enabled) return {};
    if (!std::isfinite(state.speed_kmh) || !std::isfinite(state.time_seconds) || state.time_seconds < 0 ||
        (state.travel_metres && !std::isfinite(*state.travel_metres)))
        throw std::invalid_argument("Invalid running gear preview speed or time");

    std::set<int> indices;
    for (const auto& part : parts)
        if (part.index < 0 || !indices.insert(part.index).second || !valid_bounds(part.bounds))
            throw std::invalid_argument("Invalid running gear drawable node");

    indices.clear();
    for (const auto& yaw : state.bogie_yaws) {
        const auto part = std::ranges::find(parts, yaw.index, &PreviewRunningGearPart::index);
        if (!std::isfinite(yaw.radians) || !indices.insert(yaw.index).second ||
            part == parts.end() || !chassis(part->name))
            throw std::invalid_argument("Bogie yaw must select a unique numbered chassis node");
    }

    std::vector<PreviewRunningGearPose> result;
    result.reserve(parts.size());
    for (const auto& part : parts) {
        const auto roll = axle_roll(part, state);
        const auto yaw = bogie_rotation(part, parts, state.bogie_yaws);
        result.push_back({part.index, matrix(roll, yaw)});
    }
    return result;
}

}
