#pragma once
#include "builder/network/managed_lane_policy.h"
#include "builder/network/managed_segment_tail.h"
#include "router/network/managed_segment_traffic.h"
#include "builder/roads/road_geometry_probe.h"

#include <span>

namespace wo_infrastructure::traffic::graph_only {
struct ContentResult {
  std::shared_ptr<builder::segment_ownership::ManagedSegmentContent> content;
  std::shared_ptr<const builder::segment_ownership::ManagedSegmentTrafficState> traffic;
};
// JUNCTION_ROUND.md C5 (TG2, J6). The road's stored decisions that its content honours. The caller builds this per
// call from the decision store (lane_override_edits::EditsOf, Road::roundabout); nothing is kept.
struct ContentDecisions final {
  std::span<const builder::lane_policy::Edit> laneEdits;  // ascending Edit::lane, unique
  bool roundabout{};                                       // Road::roundabout (OD-12)
  std::vector<std::uint32_t>* rejected{};                  // out, optional: lanes whose lane_policy::Apply refused
                                                           // (C5.4 also passes EditsOf's refused lanes in it)
};
[[nodiscard]] bool
SupportsVehicleTraffic(const wo_infrastructure::registry::LaneDefinition &) noexcept;
// True only when all authored vehicle lanes travel in one common direction.
[[nodiscard]] bool IsAuthoredOneWay(
    const wo_infrastructure::registry::LinearInfrastructureLayout &) noexcept;
// Lane merge / split eligibility of a placed definition (Gap 1 A3): a road or
// road bridge of manager 0, authored one-way, with exactly one lane that
// lane_policy::Vehicle accepts once built the way BuildLaneContent builds it
// (Features + DeriveManagedLaneCapabilities). Shared by the placement preview,
// the cost-tooltip label and the commit check.
[[nodiscard]] bool LaneMergeEligibleLayout(
    const wo_infrastructure::registry::InfrastructureDefinition &) noexcept;
// Registry $MAX_WALKING_SPEED percent -> ManagedLane::walkingSpeedFactor.
// NaN/<=0 falls back to full speed; the result is clamped to [0.05, 1.0].
[[nodiscard]] float WalkingSpeedFactorFromPercent(float percent) noexcept;
// Shared CPU-only lane construction. No native geometry, materials or C3D
// resources.
[[nodiscard]] bool
BuildLaneContent(builder::segment_ownership::WorldSegmentId, std::uint64_t revision,
                 std::uint64_t generation,
                 const builder::segment_ownership::ManagedInfrastructureIdentity &,
                 const wo_infrastructure::registry::LinearInfrastructureLayout &,
                 float maximumSpeedKmh, std::int32_t nativeDirectionMode,
                 const std::vector<builder::geometry_probe::RoadProbeSample> &,
                 const std::vector<std::uint32_t> &nativeSampleIndices,
                 ContentResult &,
                 std::uint32_t editedLane = builder::segment_ownership::NoLaneIndex,
                 builder::segment_ownership::ManagedLaneDirection editedDirection =
                     builder::segment_ownership::ManagedLaneDirection::None,
                 const builder::segment_ownership::ManagedSegmentContent *inherited =
                     nullptr,
                 float walkingSpeedFactor = 1.0f,
                 const ContentDecisions *decisions = nullptr) noexcept;
// CPU-only lane topology for manager-4 pedestrian segments. Accepts both
// ordinary footpaths and drawn pedestrian bridges (main type 10), which share
// the manager-4 lane/pedestrian model; the caller supplies the segment's
// native identity through the definition. Lanes only: ordinary footpaths get
// managed render layers added by the caller (derivation_authority.cpp); bridge
// and tunnel rendering, geometry, materials and construction remain native.
[[nodiscard]] bool
BuildFootpathContent(builder::segment_ownership::WorldSegmentId, std::uint64_t revision,
                     std::uint64_t generation,
                     const wo_infrastructure::registry::InfrastructureDefinition &,
                     const std::vector<builder::geometry_probe::RoadProbeSample> &,
                     const std::vector<std::uint32_t> &nativeSampleIndices,
                     ContentResult &,
                     const builder::segment_ownership::ManagedSegmentContent *inherited =
                         nullptr) noexcept;
} // namespace wo_infrastructure::traffic::graph_only
