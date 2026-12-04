#pragma once
#include "router/navigation/traffic_navigation.h"
#include <unordered_set>

namespace wo_infrastructure::traffic {
struct RoutingSectionBuildState;
struct NavigationSection {
    WorldSegmentId id{};
    std::uint64_t version{};
    // Admission/restriction clock is separate from reference identity.
    std::uint64_t routingRevision{};
    std::vector<std::uint32_t> graphNodeSlots, nodeSlots, arcSlots, edgeSlots, entranceSlots;
    std::vector<WorldLaneId> lanes;
    std::vector<ManagedJunctionId> junctions;
    std::vector<WorldSegmentId> dependencies;
    std::shared_ptr<const NavigationShortcutIndex> shortcuts;
};
struct NavigationSectionDirectory {
    std::uint64_t generation{}, revision{}, baseRevision{};
    std::unordered_map<WorldSegmentId,std::shared_ptr<const NavigationSection>> bySegment;
    std::unordered_map<ManagedJunctionId,std::uint32_t> graphJunctionSlots;
    std::shared_ptr<const RoutingSectionBuildState> buildState;
    std::vector<WorldSegmentId> changedSegments;
    bool topologyAdded{};
};
// Motion retains only its corridor, destinations and occupied section versions.
// Include immediate boundary dependencies, never recursively lease the network.
[[nodiscard]] std::shared_ptr<const Navigation> LeaseNavigation(
    std::shared_ptr<const Navigation>, std::span<const WorldSegmentId>);
}
