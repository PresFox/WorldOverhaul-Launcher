#pragma once

#include "builder/core/builder_constants.h"
#include "builder/junctions/managed_junction.h"

#include <cmath>
#include <optional>

namespace wo_infrastructure::builder::lane_merge_zone {

// The host area a stored lane merge/split occupies: from the join along the
// host over the measured contact (where the taper's pavement touches the
// host), laterally from the host centreline to beyond the ramp's outer edge
// on the ramp side. New sockets inside it are refused (selector), and the lane
// tool does not cut there (P12). Header-only: it reads the runtime contact
// measurement already stored on the Branch approach (BuildManagedJunction-
// Boundaries / lane_merge::MeasureTaperContact) and calls nothing out of line.
// An unmeasured branch has no zone.
struct ContactZone final {
    segment_ownership::ManagedFloat3 origin;      // branch.physicalOrigin (the join)
    segment_ownership::ManagedFloat3 hostCentre;  // host centreline point at the join
    segment_ownership::ManagedFloat3 along;       // unit along the host, toward the contact
    segment_ownership::ManagedFloat3 toward;      // unit across the host, toward the ramp
    float alongEnd{};
    float lateralMax{};
};

// ROAD_MERGE_CONTACT_ZONE_MARGIN: no socket / pillar / cut zone margin around a merge (m). nullopt when the constant is
// missing; the zone is then unmeasurable (no zone) and AlongContact finds nothing.
[[nodiscard]] inline std::optional<float> ZoneMargin() noexcept {
    return builder_core::constants::RequireFloat(builder_core::constants::Key::ROAD_MERGE_CONTACT_ZONE_MARGIN,
        "lane_merge_contact_zone");
}

[[nodiscard]] inline std::optional<ContactZone> MakeContactZone(
    const segment_ownership::ManagedJunctionApproach& laneMergeBranch,
    const float rampHalfWidth) noexcept {
    const auto margin = ZoneMargin();
    if (!margin) return std::nullopt;
    const auto& branch = laneMergeBranch;
    const auto finite = [](const segment_ownership::ManagedFloat3& p) {
        return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
    };
    if (!branch.laneMerge || branch.kind != segment_ownership::ManagedJunctionApproachKind::Branch ||
        !finite(branch.laneMergeHostCentre) || !finite(branch.laneMergeTowardBranch) ||
        !finite(branch.physicalOrigin) || !finite(branch.outwardTangent) ||
        !std::isfinite(branch.laneMergeHostPavementEdgeMeters) ||
        branch.laneMergeHostPavementEdgeMeters < 0.0f) return std::nullopt;
    const float reach = branch.laneMergeHostOverlapMeters > 0.01f ?
        branch.laneMergeHostOverlapMeters : branch.laneMergeOverlapMeters;
    if (!std::isfinite(reach) || reach <= 0.01f) return std::nullopt;
    const float length = std::hypot(branch.laneMergeTowardBranch.x, branch.laneMergeTowardBranch.z);
    if (!std::isfinite(length) || length < 0.001f) return std::nullopt;
    const segment_ownership::ManagedFloat3 toward{branch.laneMergeTowardBranch.x / length, 0.0f,
        branch.laneMergeTowardBranch.z / length};
    segment_ownership::ManagedFloat3 along{toward.z, 0.0f, -toward.x};
    const float heading = along.x * branch.outwardTangent.x + along.z * branch.outwardTangent.z;
    // A branch leaving straight across the host has no along-host contact side.
    if (!std::isfinite(heading) || std::abs(heading) < 1e-4f) return std::nullopt;
    if (heading < 0.0f) along = {-along.x, 0.0f, -along.z};
    const float halfWidth = std::isfinite(rampHalfWidth) && rampHalfWidth > 0.0f ? rampHalfWidth : 0.0f;
    ContactZone zone;
    zone.origin = branch.physicalOrigin;
    zone.hostCentre = branch.laneMergeHostCentre;
    zone.along = along;
    zone.toward = toward;
    zone.alongEnd = reach;
    zone.lateralMax = branch.laneMergeHostPavementEdgeMeters + halfWidth + *margin;
    return zone;
}

// Distance along the host from the join when p lies inside the zone (2D).
[[nodiscard]] inline std::optional<float> AlongContact(const ContactZone& zone,
    const segment_ownership::ManagedFloat3& p) noexcept {
    const auto margin = ZoneMargin();
    if (!margin) return std::nullopt;
    const float along = (p.x - zone.origin.x) * zone.along.x + (p.z - zone.origin.z) * zone.along.z;
    const float lateral = (p.x - zone.hostCentre.x) * zone.toward.x +
        (p.z - zone.hostCentre.z) * zone.toward.z;
    if (!std::isfinite(along) || !std::isfinite(lateral) ||
        along < -*margin || along > zone.alongEnd + *margin ||
        lateral < 0.0f || lateral > zone.lateralMax) return std::nullopt;
    return along;
}

[[nodiscard]] inline bool InContactZone(const ContactZone& zone,
    const segment_ownership::ManagedFloat3& p) noexcept {
    return AlongContact(zone, p).has_value();
}

} // namespace wo_infrastructure::builder::lane_merge_zone
