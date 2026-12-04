#pragma once
#include "rendering/road_markings.h"

namespace wo_infrastructure::rendering::junction_priority_visuals
{
using namespace builder::segment_ownership;
struct Assets
{
    void *sharkTeethMaterial{}; // intersection_shark_teeth, registry rotation 0
    void *giveWayMesh{};       // junctions/priority_giveway
    void *priorityMesh{};      // junctions/priority_main
};
struct Sign
{
    WorldSegmentId segment{};
    ManagedJunctionId junction{};
    ManagedJunctionApproachId approach{};
    std::uint32_t laneIndex{NoLaneIndex}; // roadside sign applies to the approach
    traffic::PriorityRule priority{traffic::PriorityRule::Uncontrolled};
    void *mesh{}; // borrowed from the pinned registry generation
    ManagedFloat3 position;
    ManagedFloat3 forward; // horizontal +Z/front face points toward arriving drivers
    ManagedFloat3 scale{1.0f, 1.0f, 1.0f}; // Build sets ROAD_SIGN_PRIORITY_SCALE
    float additionalYawDegrees{};
};
struct Output
{
    std::vector<road_markings::Decal> markings;
    std::vector<Sign> signs;
};
// Pure preparation. Caller publishes these resources with the matching graph,
// pins the registry assets, and renders only in the finished surface context.
// Exact lane controls override the approach wildcard, as in JunctionController.
// Mixed approach priorities get lane paint but no ambiguous roadside sign.
bool Build(std::span<const ManagedSegmentSnapshot>, const ManagedJunctionNetwork &,
           std::span<const road_markings::Decal> existingMarkings,
           const Assets &, Output &, const ManagedJunctionNetwork* cutNetwork = nullptr) noexcept;
} // namespace wo_infrastructure::rendering::junction_priority_visuals
