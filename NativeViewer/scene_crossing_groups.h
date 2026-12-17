#pragma once

#include "scene_file.h"
#include "road_preview.h"

#include <algorithm>
#include <cmath>
#include <map>
#include <limits>
#include <numbers>
#include <string>
#include <vector>

namespace native_viewer {

inline constexpr float crossing_stop_clearance=3.f;

struct CrossingGroup {
    std::string id, set;
    bool closed{};
    ScenePlacement at;
    float road_width{}, rail_width{};
    std::vector<std::size_t> pairs;
};

// Each XML crossing cuts one road/track pair. Nearby parallel pairs
// share hardware outside the complete paved area, including a 2 x 2 grid.
inline std::vector<CrossingGroup> crossing_groups(
    const SceneFile& scene, const std::map<std::string, RoadPreviewData>& pieces) {
    constexpr float radians = std::numbers::pi_v<float> / 180.f;
    struct Site {
        const SceneCrossing& crossing;
        float rail_yaw, road_width, rail_width;
    };
    std::map<std::string, const SceneSegment*> segments;
    for (const auto& segment : scene.segments) segments.emplace(segment.id, &segment);
    std::vector<Site> sites;
    for (const auto& c : scene.crossings) {
        const auto& rail = *segments.at(c.railway);
        sites.push_back({c, rail.at.yaw + rail.curve * c.rail_station / rail.length,
                         pieces.at(c.road).width, pieces.at(c.railway).width});
    }
    const auto adjacent = [&](const Site& a, const Site& b) {
        const auto& ca = a.crossing;
        const auto& cb = b.crossing;
        const bool same_road = ca.road == cb.road, same_rail = ca.railway == cb.railway;
        if ((!same_road && !same_rail) || ca.set != cb.set || ca.closed != cb.closed)
            return false;
        // Allow for changes of tangent across a double track on a bend.
        const float difference = same_road ? a.rail_yaw - b.rail_yaw : ca.at.yaw - cb.at.yaw;
        if (std::abs(std::remainder(difference, 180.f)) > 8.f) return false;
        const float yaw = (same_road ? a.rail_yaw : ca.at.yaw) * radians;
        const float separation = std::abs((cb.at.x-ca.at.x)*std::cos(yaw) - (cb.at.z-ca.at.z)*std::sin(yaw));
        const float span = same_road ? a.rail_width + b.rail_width : a.road_width + b.road_width;
        // Two separate sites would need room for both opposing stop lines
        // between the tracks. Narrow gauge can have a wide ballast gap even
        // at ordinary double-track spacing.
        const float gap = same_road ? 2*crossing_stop_clearance : 3.f;
        return separation <= span * .5f + gap && std::hypot(cb.at.x-ca.at.x, cb.at.z-ca.at.z) <= span + 5.f;
    };

    std::vector<CrossingGroup> result;
    std::vector<bool> used(sites.size());
    for (std::size_t first = 0; first < sites.size(); ++first) {
        if (used[first]) continue;
        used[first] = true;
        std::vector<std::size_t> group{first};
        for (std::size_t i = 0; i < group.size(); ++i)
            for (std::size_t j = first+1; j < sites.size(); ++j)
                if (!used[j] && adjacent(sites[group[i]], sites[j])) {
                    used[j] = true;
                    group.push_back(j);
                }

        // Project each skewed track onto the road's forward axis. The
        // barrier must clear the rail on both edges of the pavement.
        const auto& base = sites[first].crossing;
        const float yaw = base.at.yaw * radians, c = std::cos(yaw), s = std::sin(yaw);
        float left = std::numeric_limits<float>::max(), right = -left, low = left, high = -left;
        for (auto index : group) {
            const auto& site = sites[index];
            const float dx = site.crossing.at.x - base.at.x, dz = site.crossing.at.z - base.at.z;
            const float x = dx*c - dz*s, z = dx*s + dz*c;
            const float angle = (site.rail_yaw - site.crossing.at.yaw) * radians;
            const float span = (site.rail_width + site.road_width * std::abs(std::cos(angle))) /
                               std::abs(std::sin(angle));
            left = std::min(left, x - site.road_width*.5f);
            right = std::max(right, x + site.road_width*.5f);
            low = std::min(low, z - span*.5f);
            high = std::max(high, z + span*.5f);
        }
        const float x = (left + right)*.5f, z = (low + high)*.5f;
        const ScenePlacement centre{base.at.x + x*c + z*s, base.at.z + z*c - x*s, base.at.yaw};
        result.push_back({base.id, base.set, base.closed, centre, right-left, high-low, std::move(group)});
    }
    return result;
}

} // namespace native_viewer
