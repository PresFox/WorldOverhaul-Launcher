#pragma once

// Decision 7 (merge_arrows): a repeated one-way arrow keeps
// road_markings::DirectionArrowMarkerClearanceMeters from every junction
// marker arrow, measured along the lane and across road connections
// (road_markings.cpp MarkerClearance). A scoped paint build refreshes only the
// selected roads, so when a road's marker arrows change, the roads that lie
// within that distance beyond it across connections must be repainted too.
// Pure and content-only: a conservative superset of MarkerClearance's reach.
// - Only junctions with IsManagedReceivingRoadContinuation are crossed (every
//   other junction, lane merges included, ends the walk); lane directions and
//   the movement curves inside the connections are ignored.
// - A road counts as long as its SHORTEST vehicle-lane centreline (else its
//   segment centreline), horizontally; a road without content counts 0 m.
// - The distance starts at the seed's own ends (the marker arrow lies inside).

#include "builder/junctions/managed_junction.h"
#include "builder/core/registry.h"

#include <cmath>
#include <functional>
#include <limits>
#include <map>
#include <queue>
#include <set>
#include <tuple>
#include <unordered_map>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::segment_ownership {

namespace marker_clearance_detail {
[[nodiscard]] inline float HorizontalMeters(const std::vector<ManagedFloat3>& line) noexcept {
    float length{};
    for (std::size_t i = 1; i < line.size(); ++i) {
        const float step = std::hypot(line[i].x - line[i - 1].x, line[i].z - line[i - 1].z);
        if (std::isfinite(step)) length += step;
    }
    return length;
}
[[nodiscard]] inline float ShortestLaneMeters(const ManagedSegmentContent& content) noexcept {
    constexpr auto vehicle = static_cast<std::uint64_t>(ManagedLaneCapability::RoadVehicles |
        ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley);
    float best = std::numeric_limits<float>::infinity();
    for (const auto& lane : content.lanes) {
        if (HasFeature(lane.features, ManagedLaneFeature::Divider) || !(lane.capabilityBits & vehicle) ||
            lane.centerline.size() < 2) continue;
        best = std::min(best, HorizontalMeters(lane.centerline));
    }
    if (!std::isfinite(best)) best = HorizontalMeters(content.centerline);
    return std::isfinite(best) && best > 0 ? best : 0.0f;
}
}  // namespace marker_clearance_detail

// Roads (seeds excluded) whose near end lies less than `meters` from an end
// of a seed road, walking only through road connections.
[[nodiscard]] inline std::set<WorldSegmentId> MarkerClearanceDependents(
    const std::vector<ManagedSegmentSnapshot>& live, const ManagedJunctionNetwork& network,
    const std::set<WorldSegmentId>& seeds, const float meters) {
    std::set<WorldSegmentId> result;
    if (seeds.empty() || !std::isfinite(meters) || !(meters > 0)) return result;
    std::unordered_map<WorldSegmentId, float> lengths;
    for (const auto& segment : live)
        if (segment.content) lengths[segment.id] = marker_clearance_detail::ShortestLaneMeters(*segment.content);
    const auto lengthOf = [&](const WorldSegmentId id) {
        const auto found = lengths.find(id);
        return found == lengths.end() ? 0.0f : found->second;
    };
    const auto otherSide = [](const ManagedEndpointSide side) {
        return side == ManagedEndpointSide::A ? ManagedEndpointSide::B : ManagedEndpointSide::A;
    };
    // Road end -> the connections holding it.
    std::map<std::pair<WorldSegmentId, ManagedEndpointSide>, std::vector<std::size_t>> ends;
    for (std::size_t i = 0; i < network.junctions.size(); ++i) {
        const auto& junction = network.junctions[i];
        if (!IsManagedReceivingRoadContinuation(junction)) continue;
        for (const auto& a : junction.approaches)
            if (IsManagedJunctionEndKind(a.kind) &&
                (a.segmentSide == ManagedEndpointSide::A || a.segmentSide == ManagedEndpointSide::B))
                ends[{a.segmentId, a.segmentSide}].push_back(i);
    }
    // Shortest walk: (distance at the exit end, road, exit side). A state is
    // expanded only when it improves, so loops terminate.
    using State = std::tuple<float, WorldSegmentId, ManagedEndpointSide>;
    std::priority_queue<State, std::vector<State>, std::greater<State>> open;
    std::map<std::pair<WorldSegmentId, ManagedEndpointSide>, float> best;
    const auto push = [&](const float distance, const WorldSegmentId road, const ManagedEndpointSide side) {
        const std::pair<WorldSegmentId, ManagedEndpointSide> key{road, side};
        auto [found, inserted] = best.try_emplace(key, distance);
        if (!inserted) {
            if (!(distance < found->second)) return;
            found->second = distance;
        }
        open.emplace(distance, road, side);
    };
    for (const auto seed : seeds) {
        push(0.0f, seed, ManagedEndpointSide::A);
        push(0.0f, seed, ManagedEndpointSide::B);
    }
    while (!open.empty()) {
        const auto [distance, road, side] = open.top();
        open.pop();
        if (const auto found = best.find({road, side}); found != best.end() && found->second < distance) continue;
        const auto at = ends.find({road, side});
        if (at == ends.end()) continue;
        for (const auto index : at->second)
            for (const auto& p : network.junctions[index].approaches) {
                if (!IsManagedJunctionEndKind(p.kind) ||
                    (p.segmentSide != ManagedEndpointSide::A && p.segmentSide != ManagedEndpointSide::B) ||
                    (p.segmentId == road && p.segmentSide == side)) continue;
                // p's near end sits at this connection, `distance` from a seed.
                if (!(distance < meters)) continue;
                if (!seeds.contains(p.segmentId)) result.insert(p.segmentId);
                const float farMeters = distance + lengthOf(p.segmentId);
                if (farMeters < meters) push(farMeters, p.segmentId, otherSide(p.segmentSide));
            }
    }
    return result;
}

}  // namespace wo_infrastructure::builder::segment_ownership
