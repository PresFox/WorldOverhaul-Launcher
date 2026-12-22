#pragma once

#include "fixture_scene.h"
#include "preview_orientation.h"
#include "scene_curve.h"
#include "scene_file.h"
#include <algorithm>
#include <cmath>
#include <optional>
#include <stdexcept>
#include <vector>

namespace native_viewer {

// hostStation measures metres from the start of this piece. The scene planner
// has already resolved its midpoint and heading, including any 'after' join.
[[nodiscard]] inline FixtureAnchor network_anchor(const SceneSegment& segment,
    const std::vector<SceneSegment>& segments, std::optional<float> station, const TerrainScene& scene) {
    const float distance = station.value_or(segment.length * .5f);
    if (!(segment.length > 0) || !std::isfinite(distance) || distance < 0 || distance > segment.length)
        throw std::invalid_argument(segment.id + " hostStation must lie between zero and the segment length");

    const auto frame = scene_curve_frame(segment.length, segment.curve, distance - segment.length * .5f);
    const float heading = segment.at.yaw * orientation::radians;
    const auto offset = orientation::rotate_yaw(SceneVector{frame.x, 0, frame.z}, heading);
    const float x = segment.at.x + offset.x, z = segment.at.z + offset.z;
    const float yaw = heading + frame.yaw;
    float y{}, grade{}, crossfall{};
    if (segment.height > 0) {
        // Every span uses the terrain datum at the first piece's midpoint,
        // including where the ground falls away under the guideway.
        const auto* first = &segment;
        if (scene.scene_heightmap()) {
            std::size_t remaining = segments.size();
            while (!first->after.empty()) {
                const auto previous = std::ranges::find(segments, first->after, &SceneSegment::id);
                if (previous == segments.end() || remaining == 0)
                    throw std::invalid_argument(segment.id + " has an invalid guideway chain");
                --remaining;
                first = &*previous;
            }
        }
        y = scene.scene_ground(first->at.x, first->at.z) +
            std::lerp(segment.height, segment.end_height, distance / segment.length);
        grade = (segment.end_height - segment.height) / segment.length;
    } else {
        y = scene.scene_ground(x, z);
        if (scene.scene_heightmap()) {
            // Same terrain samples as the normals of the draped road and rail surfaces.
            const float dx = scene.scene_ground(x + .5f, z) - scene.scene_ground(x - .5f, z);
            const float dz = scene.scene_ground(x, z + .5f) - scene.scene_ground(x, z - .5f);
            grade = dx * std::sin(yaw) + dz * std::cos(yaw);
            crossfall = dx * std::cos(yaw) - dz * std::sin(yaw);
        }
    }

    // Keep +Z along the centreline and +Y normal to the surface.
    FixturePose pose;
    pose.position = {x, y, z};
    pose.rotation = {yaw / orientation::radians, -std::atan(grade) / orientation::radians,
        std::atan2(crossfall, std::hypot(1.f, grade)) / orientation::radians};
    return {fixture_chain(pose, fixture_identity), false};
}

} // namespace native_viewer
