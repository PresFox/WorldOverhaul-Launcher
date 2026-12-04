// Managed road builder: whole-model checks V1-V9, persisted-field equality
// and the decision fingerprint (PLAN.md §3.2; P3_CONTRACT.md §3).
// Owner: P3 worker A; P7-A (V4 Footpath arms, P7_CONTRACT.md §2 item 3). Pure
// C++20; no exception leaves these functions.

#include "builder/roads/network_model.h"

#include <bit>
#include <cstdint>
#include <vector>

namespace wo_infrastructure::builder::road_builder {
namespace {

class IssueSink final {
public:
    explicit IssueSink(std::vector<DecisionIssue>* issues) noexcept : issues_(issues) {}
    void Add(const JunctionKey junction, const RoadKey road, const char* reason) {
        ++count_;
        if (issues_) issues_->push_back(DecisionIssue{junction, road, reason});
    }
    [[nodiscard]] std::size_t Count() const noexcept { return count_; }

private:
    std::vector<DecisionIssue>* issues_;
    std::size_t count_{};
};

[[nodiscard]] const RoadContent* ContentOf(const ContentSnapshot* content, const RoadKey key) noexcept {
    if (!content) return nullptr;
    const auto it = content->roads.find(key);
    return it != content->roads.end() && it->second ? it->second.get() : nullptr;
}

// Unknown content or profile: the lane rules are skipped (true).
[[nodiscard]] bool HasLane(const RoadContent* content, const std::uint32_t lane) noexcept {
    if (!content || !content->profile) return true;
    for (const auto& profileLane : content->profile->lanes)
        if (profileLane.definitionLaneIndex == lane) return true;
    return false;
}

// Length when the content can give one (2+ samples), else a negative value.
[[nodiscard]] float KnownLength(const RoadContent* content) noexcept {
    if (!content || content->stations.size() < 2 || content->stations.size() != content->centreline.size()) return -1.0f;
    const float length = content->LengthMeters();
    return std::isfinite(length) ? length : -1.0f;
}

[[nodiscard]] bool IsFinite(const Vec3 v) noexcept {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}

[[nodiscard]] bool SamePair(const ThroughPair& pair, const std::uint32_t a, const std::uint32_t b) noexcept {
    return (pair.first == a && pair.second == b) || (pair.first == b && pair.second == a);
}

void CheckRoad(const NetworkDecisions& d, const RoadKey key, const Road& road, const ContentSnapshot* content,
    IssueSink& sink) {
    // V6
    if (key == NoRoad || key >= d.nextRoadKey) sink.Add(NoJunction, key, "road_key_range");
    if (road.key != key) sink.Add(NoJunction, key, "road_key_mismatch");
    if (road.family != RoadFamily::Road && road.family != RoadFamily::Footpath) sink.Add(NoJunction, key, "road_family");
    if (road.state != RoadState::Live && road.state != RoadState::PendingDemolition) sink.Add(NoJunction, key, "road_state");

    // V1
    for (std::size_t e = 0; e < 2; ++e) {
        const JunctionKey junctionKey = road.endJunction[e];
        if (junctionKey == NoJunction) {
            sink.Add(NoJunction, key, "road_end_without_junction");
            continue;
        }
        const auto it = d.junctions.find(junctionKey);
        if (it == d.junctions.end()) {
            sink.Add(junctionKey, key, "road_end_junction_missing");
            continue;
        }
        const ArmWhere where = e == 0 ? ArmWhere::A : ArmWhere::B;
        std::size_t count = 0;
        for (const auto& arm : it->second.arms)
            if (arm.road == key && arm.where == where) ++count;
        if (count != 1) sink.Add(junctionKey, key, "road_end_arm_count");
    }

    const RoadContent* roadContent = ContentOf(content, key);

    // V7
    for (std::size_t i = 0; i < road.laneOverrides.size(); ++i) {
        const LaneOverride& o = road.laneOverrides[i];
        if (i > 0 && !(road.laneOverrides[i - 1].laneIndex < o.laneIndex)) sink.Add(NoJunction, key, "override_order");
        if (o.laneIndex == NoLane) sink.Add(NoJunction, key, "override_lane_missing");
        if (!o.followRegistry && o.direction != LaneDirection::AToB && o.direction != LaneDirection::BToA)
            sink.Add(NoJunction, key, "override_direction");
        if (!std::isfinite(o.markingOriginMeters) || !std::isfinite(o.markingStationSign))
            sink.Add(NoJunction, key, "override_value");
        if (!HasLane(roadContent, o.laneIndex)) sink.Add(NoJunction, key, "override_lane_missing");
    }

    // V8
    if (road.structure) {
        const Structure& s = *road.structure;
        // Only a bridge or tunnel definition (its registry form) carries a structure; with no content the form is
        // unknown and this check is not made.
        if (roadContent && roadContent->profile && !roadContent->profile->structureKind)
            sink.Add(NoJunction, key, "structure_form");
        if (s.kind != StructureKind::Bridge && s.kind != StructureKind::Tunnel) sink.Add(NoJunction, key, "structure_kind");
        const float length = KnownLength(roadContent);
        for (std::size_t i = 0; i < s.pillarStations.size(); ++i) {
            const float p = s.pillarStations[i];
            if (!std::isfinite(p) || p < 0.0f || (length >= 0.0f && p > length + StationEpsilonMeters))
                sink.Add(NoJunction, key, "pillar_range");
            if (i > 0 && !(s.pillarStations[i - 1] < p)) sink.Add(NoJunction, key, "pillar_order");
        }
        if ((s.portal[0] || s.portal[1]) && s.kind != StructureKind::Tunnel) sink.Add(NoJunction, key, "portal_not_tunnel");
    }

    // V9
    if (road.previousIdentity && !road.upgradeInProgress && road.previousIdentity->first == road.mainType &&
        road.previousIdentity->second == road.subType)
        sink.Add(NoJunction, key, "previous_identity");
}

void CheckShape(const NetworkDecisions& d, const JunctionKey key, const Junction& j, IssueSink& sink) {
    const std::size_t n = j.arms.size();
    std::uint32_t hostBefore = NoArm, hostAfter = NoArm;
    std::size_t hostBeforeCount = 0, hostAfterCount = 0, branchCount = 0, mergeBranchCount = 0, footpathCount = 0;
    bool otherKinds = false;
    for (std::uint32_t i = 0; i < n; ++i) {
        const Arm& arm = j.arms[i];
        switch (arm.kind) {
        case ArmKind::HostBefore: ++hostBeforeCount; hostBefore = i; break;
        case ArmKind::HostAfter: ++hostAfterCount; hostAfter = i; break;
        case ArmKind::Branch: ++branchCount; if (arm.laneMerge) ++mergeBranchCount; break;
        case ArmKind::Footpath: ++footpathCount; break;
        case ArmKind::End: otherKinds = true; break;
        default: otherKinds = true; break;
        }
    }
    const auto familyOf = [&d](const Arm& arm) {
        const auto it = d.roads.find(arm.road);
        return it == d.roads.end() ? std::optional<RoadFamily>{} : std::optional<RoadFamily>{it->second.family};
    };
    const bool hostPair = hostBeforeCount == 1 && hostAfterCount == 1;
    const bool throughIsHostPair = hostPair && j.through && SamePair(*j.through, hostBefore, hostAfter);
    // P7 (V4 extended, P7_CONTRACT.md §2 item 3): Footpath arms ride on DeadEnd, Side,
    // Intersection and FootpathCrossing junctions; the class counts exclude them. One
    // rule for every Footpath arm: footpath family (unknown roads are V2's), never
    // nativeShared, never Interior.
    bool footpathArmsOk = true;
    for (const auto& arm : j.arms) {
        if (arm.kind != ArmKind::Footpath) continue;
        const auto family = familyOf(arm);
        if ((family && *family != RoadFamily::Footpath) || arm.nativeShared || arm.where == ArmWhere::Interior)
            footpathArmsOk = false;
    }
    const std::size_t roadArms = n - footpathCount;

    switch (j.junctionClass) {
    case JunctionClass::DeadEnd:
        if (roadArms != 1 || !footpathArmsOk) sink.Add(key, NoRoad, "dead_end_shape");
        break;
    case JunctionClass::Through:
        if (n != 2 || footpathCount != 0 || !j.through || j.through->first != 0 || j.through->second != 1 ||
            !j.pairings.empty())
            sink.Add(key, NoRoad, "through_shape");
        break;
    case JunctionClass::ThroughPartition:
        if (n < 2 || footpathCount != 0 || j.pairings.empty()) sink.Add(key, NoRoad, "through_partition_shape");
        break;
    case JunctionClass::Side: {
        // The host pair is either both split halves' road ends (nativeShared) or one
        // Interior pair (V3: nativeShared = false); the Branch is a road end, shared
        // or not (P4 migration, an unsplit native host: P4_CONTRACT.md §7).
        bool ok = n == 3 + footpathCount && hostPair && branchCount == 1 && footpathArmsOk && !otherKinds &&
            throughIsHostPair && j.through->hostLane != NoLane;
        if (ok) {
            const bool interiorHost =
                j.arms[hostBefore].where == ArmWhere::Interior && j.arms[hostAfter].where == ArmWhere::Interior;
            for (const auto& arm : j.arms) {
                if (arm.kind == ArmKind::Footpath) continue;
                if (arm.kind == ArmKind::Branch) {
                    if (arm.where == ArmWhere::Interior) ok = false;
                } else if (interiorHost ? arm.where != ArmWhere::Interior
                                        : arm.where == ArmWhere::Interior || !arm.nativeShared) {
                    ok = false;
                }
            }
        }
        if (!ok) sink.Add(key, NoRoad, "side_shape");
        break;
    }
    case JunctionClass::Intersection:
        if (roadArms < 3 || !footpathArmsOk) sink.Add(key, NoRoad, "intersection_shape");
        break;
    case JunctionClass::LaneMerge:
        if (!hostPair || mergeBranchCount < 1 || mergeBranchCount != branchCount || footpathCount != 0 || otherKinds ||
            !throughIsHostPair)
            sink.Add(key, NoRoad, "lane_merge_shape");
        break;
    case JunctionClass::FootpathCrossing: {
        bool ok = hostPair && footpathCount >= 1 && branchCount == 0 && !otherKinds && throughIsHostPair;
        if (ok) {
            for (const auto& arm : j.arms) {
                const auto family = familyOf(arm);
                if (!family) continue;  // reported by V2
                if (arm.kind == ArmKind::Footpath) {
                    if (*family != RoadFamily::Footpath || arm.nativeShared || arm.where == ArmWhere::Interior) ok = false;
                } else if (*family != RoadFamily::Road) {
                    ok = false;
                }
            }
        }
        if (!ok) sink.Add(key, NoRoad, "footpath_crossing_shape");
        break;
    }
    default:
        sink.Add(key, NoRoad, "junction_class");
        break;
    }
}

void CheckJunction(const NetworkDecisions& d, const JunctionKey key, const Junction& j, const ContentSnapshot* content,
    IssueSink& sink) {
    // V6
    if (key == NoJunction || key >= d.nextJunctionKey) sink.Add(key, NoRoad, "junction_key_range");
    if (j.key != key) sink.Add(key, NoRoad, "junction_key_mismatch");
    if (!IsFinite(j.position)) sink.Add(key, NoRoad, "junction_position");
    if (j.arms.empty()) {
        sink.Add(key, NoRoad, "junction_without_arms");
        return;
    }

    const std::size_t n = j.arms.size();
    for (std::size_t i = 0; i < n; ++i) {
        const Arm& arm = j.arms[i];
        // SEAM_ROUND D2/D3: an offset origin is a finite lateral shift on a nativeShared End arm only.
        // T tail (user 2026-10-27): a finite plan vector P - E_J on a nativeShared A/B arm that is neither a lane merge nor a
        // footpath; exclusive with the lateral offset.
        const bool hasTail = arm.seamTailX != 0.0f || arm.seamTailZ != 0.0f;
        if (!std::isfinite(arm.seamOffsetMeters) || !std::isfinite(arm.seamTailX) || !std::isfinite(arm.seamTailZ) ||
            ((arm.seamOffsetMeters != 0.0f || hasTail) &&
                !(arm.nativeShared && (arm.where == ArmWhere::A || arm.where == ArmWhere::B))) ||
            (hasTail && (arm.laneMerge || arm.kind == ArmKind::Footpath || arm.seamOffsetMeters != 0.0f)))
            sink.Add(key, arm.road, "arm_seam_offset");
        const auto roadIt = d.roads.find(arm.road);
        if (roadIt == d.roads.end()) {
            sink.Add(key, arm.road, "arm_road_missing");
            continue;
        }
        if (arm.laneMerge && arm.kind != ArmKind::Branch) sink.Add(key, arm.road, "lane_merge_not_branch");
        if (arm.where == ArmWhere::A || arm.where == ArmWhere::B) {
            // V2
            const std::size_t end = arm.where == ArmWhere::A ? 0 : 1;
            if (roadIt->second.endJunction[end] != key) sink.Add(key, arm.road, "arm_not_reflected");
            continue;
        }
        if (arm.where != ArmWhere::Interior) {
            sink.Add(key, arm.road, "arm_where");
            continue;
        }
        // V3
        if (arm.kind != ArmKind::HostBefore && arm.kind != ArmKind::HostAfter) sink.Add(key, arm.road, "interior_arm_kind");
        if (arm.nativeShared) sink.Add(key, arm.road, "interior_arm_native_shared");
        const float length = KnownLength(ContentOf(content, arm.road));
        if (!std::isfinite(arm.stationMeters) || !(arm.stationMeters > StationEpsilonMeters) ||
            (length >= 0.0f && !(arm.stationMeters < length - StationEpsilonMeters)))
            sink.Add(key, arm.road, "interior_station_range");
        bool partner = false;
        for (std::size_t k = 0; k < n && !partner; ++k) {
            if (k == i) continue;
            const Arm& other = j.arms[k];
            partner = other.where == ArmWhere::Interior && other.road == arm.road &&
                ((arm.kind == ArmKind::HostBefore && other.kind == ArmKind::HostAfter) ||
                    (arm.kind == ArmKind::HostAfter && other.kind == ArmKind::HostBefore)) &&
                std::fabs(other.stationMeters - arm.stationMeters) <= StationEpsilonMeters;
        }
        if (!partner) sink.Add(key, arm.road, "interior_arm_unpaired");
    }

    // V4
    CheckShape(d, key, j, sink);

    // V5
    const auto armContent = [&](const std::uint32_t arm) -> const RoadContent* {
        return arm < n ? ContentOf(content, j.arms[arm].road) : nullptr;
    };
    if (j.through) {
        const ThroughPair& t = *j.through;
        if (t.first >= n || t.second >= n || t.first == t.second) {
            sink.Add(key, NoRoad, "through_index");
        } else if (t.hostLane != NoLane && !HasLane(armContent(t.first), t.hostLane)) {
            sink.Add(key, j.arms[t.first].road, "through_lane_missing");
        }
    }
    for (const auto& p : j.pairings) {
        if (p.firstArm >= n || p.secondArm >= n) {
            sink.Add(key, NoRoad, "pairing_index");
            continue;
        }
        if (p.firstArm == p.secondArm) sink.Add(key, NoRoad, "pairing_same_arm");
        if (!HasLane(armContent(p.firstArm), p.firstLane) || !HasLane(armContent(p.secondArm), p.secondLane))
            sink.Add(key, NoRoad, "pairing_lane_missing");
    }
    for (const auto& c : j.controls.incoming) {
        if (c.arm >= n) {
            sink.Add(key, NoRoad, "control_index");
            continue;
        }
        // NoLane: the whole arm's row (the priority editor's approach default, NoLaneIndex).
        if (c.lane != NoLane && !HasLane(armContent(c.arm), c.lane))
            sink.Add(key, j.arms[c.arm].road, "control_lane_missing");
    }
}

// ---------------------------------------------------------------- equality and fingerprint

[[nodiscard]] bool EqualRoad(const Road& a, const Road& b) noexcept {
    return a.key == b.key && a.family == b.family && a.mainType == b.mainType && a.subType == b.subType &&
        a.endJunction == b.endJunction && a.splitGeneration == b.splitGeneration && a.state == b.state &&
        a.laneOverrides == b.laneOverrides && a.roundabout == b.roundabout &&
        a.upgradeInProgress == b.upgradeInProgress && a.previousIdentity == b.previousIdentity &&
        a.structure == b.structure && a.templateProvenance == b.templateProvenance;
}

[[nodiscard]] bool EqualJunction(const Junction& a, const Junction& b) noexcept {
    return a.key == b.key && a.position == b.position && a.junctionClass == b.junctionClass && a.arms == b.arms &&
        a.through == b.through && a.pairings == b.pairings && a.controls == b.controls && a.flags == b.flags;
}

class Hasher final {
public:
    void U(const std::uint64_t v) noexcept { h_ = id_hash::Mix(h_, v); }
    void B(const bool v) noexcept { U(v ? 1u : 0u); }
    void F(const float v) noexcept { U(std::bit_cast<std::uint32_t>(v == 0.0f ? 0.0f : v)); }
    void D(const double v) noexcept { U(std::bit_cast<std::uint64_t>(v == 0.0 ? 0.0 : v)); }
    void I(const std::int64_t v) noexcept { U(static_cast<std::uint64_t>(v)); }
    [[nodiscard]] std::uint64_t Finish() const noexcept { return id_hash::Finish(h_); }

private:
    std::uint64_t h_{id_hash::Mix(id_hash::Offset, 'D')};
};

void HashRoad(Hasher& h, const Road& r) noexcept {
    h.U(r.key); h.U(static_cast<std::uint64_t>(r.family)); h.I(r.mainType); h.I(r.subType);
    h.U(r.endJunction[0]); h.U(r.endJunction[1]); h.U(r.splitGeneration); h.U(static_cast<std::uint64_t>(r.state));
    h.U(r.laneOverrides.size());
    for (const auto& o : r.laneOverrides) {
        h.U(o.laneIndex); h.B(o.followRegistry); h.U(static_cast<std::uint64_t>(o.direction)); h.B(o.oneWayMarkings);
        h.F(o.markingOriginMeters); h.F(o.markingStationSign); h.B(o.directionPolicy);
        h.B(o.access.has_value());
        if (o.access) {
            h.U(o.access->longitudinal.size());
            for (const auto id : o.access->longitudinal) h.U(id);
            h.U(o.access->crossing.size());
            for (const auto id : o.access->crossing) h.U(id);
        }
        h.B(o.userConditions.has_value());
        if (o.userConditions) {
            h.B(o.userConditions->passable); h.B(o.userConditions->changeAcrossLeft); h.B(o.userConditions->changeAcrossRight);
        }
    }
    h.B(r.roundabout); h.B(r.upgradeInProgress);
    h.B(r.previousIdentity.has_value());
    if (r.previousIdentity) { h.I(r.previousIdentity->first); h.I(r.previousIdentity->second); }
    h.B(r.structure.has_value());
    if (r.structure) {
        const Structure& s = *r.structure;
        h.U(static_cast<std::uint64_t>(s.kind)); h.U(s.planRule); h.U(s.pillarStations.size());
        for (const float p : s.pillarStations) h.F(p);
        h.B(s.portal[0]); h.B(s.portal[1]); h.U(s.recordsFp); h.U(s.flags);
    }
    h.B(r.templateProvenance.has_value());
    if (r.templateProvenance) { h.U(r.templateProvenance->templateId); h.U(r.templateProvenance->instanceId); }
}

void HashJunction(Hasher& h, const Junction& j) noexcept {
    h.U(j.key); h.F(j.position.x); h.F(j.position.y); h.F(j.position.z);
    h.U(static_cast<std::uint64_t>(j.junctionClass)); h.U(j.flags);
    h.U(j.arms.size());
    for (const auto& a : j.arms) {
        h.U(a.road); h.U(static_cast<std::uint64_t>(a.where)); h.F(a.stationMeters); h.U(static_cast<std::uint64_t>(a.kind));
        h.B(a.laneMerge); h.U(a.sourceLane); h.B(a.nativeShared); h.F(a.seamOffsetMeters);
        // Only when non-zero, so a save without tails hashes as before.
        if (a.seamTailX != 0.0f || a.seamTailZ != 0.0f) { h.F(a.seamTailX); h.F(a.seamTailZ); }
    }
    h.B(j.through.has_value());
    if (j.through) { h.U(j.through->first); h.U(j.through->second); h.U(j.through->hostLane); }
    h.U(j.pairings.size());
    for (const auto& p : j.pairings) { h.U(p.firstArm); h.U(p.firstLane); h.U(p.secondArm); h.U(p.secondLane); }
    const ControlDecisions& c = j.controls;
    h.U(c.revision); h.B(c.signalsEnabled); h.U(c.incoming.size());
    for (const auto& lc : c.incoming) {
        h.U(lc.arm); h.U(lc.lane); h.U(static_cast<std::uint64_t>(lc.priority)); h.U(lc.signalGroup);
    }
    h.U(c.phases.size());
    for (const auto& phase : c.phases) {
        h.D(phase.greenSeconds); h.D(phase.amberSeconds); h.D(phase.clearanceSeconds);
        h.U(phase.greenGroups.size());
        for (const auto group : phase.greenGroups) h.U(group);
    }
}

}  // namespace

bool ValidateDecisions(const NetworkDecisions& decisions, const ContentSnapshot* content,
    std::vector<DecisionIssue>* issues) noexcept {
    try {
        IssueSink sink(issues);
        for (const auto& [key, road] : decisions.roads) CheckRoad(decisions, key, road, content, sink);
        for (const auto& [key, junction] : decisions.junctions) CheckJunction(decisions, key, junction, content, sink);
        return sink.Count() == 0;
    } catch (...) {
        return false;
    }
}

bool EqualDecisions(const NetworkDecisions& a, const NetworkDecisions& b) noexcept {
    if (a.nextRoadKey != b.nextRoadKey || a.nextJunctionKey != b.nextJunctionKey) return false;
    if (a.roads.size() != b.roads.size() || a.junctions.size() != b.junctions.size()) return false;
    for (auto ia = a.roads.begin(), ib = b.roads.begin(); ia != a.roads.end(); ++ia, ++ib)
        if (ia->first != ib->first || !EqualRoad(ia->second, ib->second)) return false;
    for (auto ia = a.junctions.begin(), ib = b.junctions.begin(); ia != a.junctions.end(); ++ia, ++ib)
        if (ia->first != ib->first || !EqualJunction(ia->second, ib->second)) return false;
    return true;
}

std::uint64_t DecisionsFingerprint(const NetworkDecisions& decisions) noexcept {
    Hasher h;
    h.U(decisions.nextRoadKey);
    h.U(decisions.nextJunctionKey);
    h.U(decisions.roads.size());
    for (const auto& [key, road] : decisions.roads) { h.U(key); HashRoad(h, road); }
    h.U(decisions.junctions.size());
    for (const auto& [key, junction] : decisions.junctions) { h.U(key); HashJunction(h, junction); }
    return h.Finish();
}

}  // namespace wo_infrastructure::builder::road_builder
