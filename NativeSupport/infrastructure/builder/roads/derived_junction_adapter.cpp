#include "builder/roads/derived_junction_adapter.h"

#include <algorithm>
#include <bit>
#include <cmath>
#include <iterator>
#include <map>
#include <optional>
#include <set>
#include <tuple>
#include <utility>
#include <vector>

// P5b worker A (P5B_CONTRACT.md §2 item 6). See the header.

namespace wo_infrastructure::builder::road_builder::adapter {
namespace {

namespace so = segment_ownership;

[[nodiscard]] so::ManagedFloat3 ToManaged(const Vec3 v) noexcept { return {v.x, v.y, v.z}; }

[[nodiscard]] so::ManagedEndpointSide SideOf(const RoadEnd end) noexcept {
    return end == RoadEnd::A ? so::ManagedEndpointSide::A : so::ManagedEndpointSide::B;
}

[[nodiscard]] std::optional<so::ManagedJunctionApproachKind> KindOf(const Arm& arm) noexcept {
    const bool interior = arm.where == ArmWhere::Interior;
    switch (arm.kind) {
    case ArmKind::End:
    case ArmKind::Footpath:
        if (interior) return std::nullopt;
        return so::ManagedJunctionApproachKind::SegmentEnd;
    case ArmKind::Branch:
        if (interior) return std::nullopt;
        return so::ManagedJunctionApproachKind::Branch;
    case ArmKind::HostBefore:
        return interior ? so::ManagedJunctionApproachKind::InteriorBefore : so::ManagedJunctionApproachKind::ReceivingRoadEnd;
    case ArmKind::HostAfter:
        return interior ? so::ManagedJunctionApproachKind::InteriorAfter : so::ManagedJunctionApproachKind::ReceivingRoadEnd;
    }
    return std::nullopt;
}

// The managed sample of an interior station: the nearest centreline sample, strictly
// inside (the content centreline is the managed one: end A, the +0x8 samples, end B).
[[nodiscard]] std::optional<std::uint32_t> InteriorSample(const RoadContent& content, const float station) noexcept {
    const auto point = PointAtStation(content.centreline, content.stations, station);
    if (!point) return std::nullopt;
    const std::uint32_t m = point->fraction < 0.5f ? point->interval : point->interval + 1;
    if (m == 0 || static_cast<std::size_t>(m) + 1 >= content.centreline.size()) return std::nullopt;
    return m;
}

// FNV-1a / splitmix64 over 64-bit words (network_model.h id_hash), tag 'P'.
struct Signature final {
    std::uint64_t h{id_hash::Mix(id_hash::Offset, 'P')};
    void Add(const std::uint64_t value) noexcept { h = id_hash::Mix(h, value); }
    void Add(const float value) noexcept { Add(static_cast<std::uint64_t>(std::bit_cast<std::uint32_t>(value))); }
    void Add(const so::ManagedFloat3& v) noexcept { Add(v.x); Add(v.y); Add(v.z); }
    [[nodiscard]] std::uint64_t Finish() const noexcept { return id_hash::Finish(h); }
};

[[nodiscard]] std::uint64_t PlaceholderSignature(const so::ManagedJunction& junction,
    const derivation::DerivedJunction& derived) noexcept {
    Signature s;
    s.Add(derived.key);
    s.Add(static_cast<std::uint64_t>(derived.junctionClass));
    s.Add(static_cast<std::uint64_t>(derived.status));
    s.Add(derived.armSetSignature);
    s.Add(derived.decisionRevision);
    for (const auto& [road, revision] : derived.contentRevisions) { s.Add(road); s.Add(revision); }
    for (const auto& movement : derived.movements) {
        s.Add(movement.id);
        s.Add(static_cast<std::uint64_t>(movement.kind));
        // JUNCTION_ROUND.md C3: a changed allocation or access narrowing republishes the placeholder.
        s.Add(static_cast<std::uint64_t>(movement.turn));
        s.Add(static_cast<std::uint64_t>(movement.withdrawn));
        s.Add(static_cast<std::uint64_t>(movement.categories.size()));
        for (const auto category : movement.categories) s.Add(static_cast<std::uint64_t>(category));
        s.Add(static_cast<std::uint64_t>(movement.allowed.size()));
        for (const auto category : movement.allowed) s.Add(static_cast<std::uint64_t>(category));
    }
    s.Add(junction.compatibilityEndpointId);
    s.Add(junction.registryGeneration);
    s.Add(junction.controlCluster);   // P10 (G6)
    for (const auto& a : junction.approaches) {
        s.Add(a.id);
        s.Add(a.segmentId);
        s.Add(static_cast<std::uint64_t>(a.segmentSide));
        s.Add(static_cast<std::uint64_t>(a.kind));
        s.Add(static_cast<std::uint64_t>(a.sampleInterval));
        s.Add(static_cast<std::uint64_t>(a.attachedSourceLaneIndex));
        s.Add(static_cast<std::uint64_t>(a.laneMerge));
        s.Add(a.interiorAnchor);
    }
    for (const auto& b : junction.bindings) {
        s.Add(b.first.segmentId); s.Add(static_cast<std::uint64_t>(b.first.side));
        s.Add(static_cast<std::uint64_t>(b.first.definitionLaneIndex));
        s.Add(b.second.segmentId); s.Add(static_cast<std::uint64_t>(b.second.side));
        s.Add(static_cast<std::uint64_t>(b.second.definitionLaneIndex));
    }
    const auto& c = junction.controls;
    s.Add(c.revision);
    s.Add(static_cast<std::uint64_t>(c.signalsEnabled));
    for (const auto& m : c.incoming) {
        s.Add(m.approach); s.Add(static_cast<std::uint64_t>(m.laneIndex));
        s.Add(static_cast<std::uint64_t>(m.priority)); s.Add(static_cast<std::uint64_t>(m.signalGroup));
    }
    for (const auto& phase : c.phases) {
        s.Add(static_cast<std::uint64_t>(phase.greenGroups.size()));
        for (const auto group : phase.greenGroups) s.Add(static_cast<std::uint64_t>(group));
        s.Add(std::bit_cast<std::uint64_t>(phase.greenSeconds));
        s.Add(std::bit_cast<std::uint64_t>(phase.amberSeconds));
        s.Add(std::bit_cast<std::uint64_t>(phase.clearanceSeconds));
    }
    return s.Finish();
}

[[nodiscard]] so::ManagedLaneCapability Both(const so::ManagedLaneCapability a, const so::ManagedLaneCapability b) noexcept {
    return static_cast<so::ManagedLaneCapability>(static_cast<std::uint64_t>(a) & static_cast<std::uint64_t>(b));
}

// derivation::Capability bits (C0.1) as managed capability bits.
[[nodiscard]] so::ManagedLaneCapability Managed(const std::uint8_t bits) noexcept {
    std::uint64_t out = 0;
    if (bits & static_cast<std::uint8_t>(derivation::Capability::Road))
        out |= static_cast<std::uint64_t>(so::ManagedLaneCapability::RoadVehicles);
    if (bits & static_cast<std::uint8_t>(derivation::Capability::Pedestrian))
        out |= static_cast<std::uint64_t>(so::ManagedLaneCapability::Pedestrians);
    if (bits & static_cast<std::uint8_t>(derivation::Capability::Tram))
        out |= static_cast<std::uint64_t>(so::ManagedLaneCapability::Tram);
    if (bits & static_cast<std::uint8_t>(derivation::Capability::Trolley))
        out |= static_cast<std::uint64_t>(so::ManagedLaneCapability::Trolley);
    return static_cast<so::ManagedLaneCapability>(out);
}

// managed_junction.cpp ComputeTerminals: per capability, a port no movement of that
// capability starts or ends at.
void ComputeTerminals(so::ManagedJunction& junction) {
    junction.terminalPorts.clear();
    for (const auto& approach : junction.approaches)
        for (const auto& port : approach.ports)
            for (const auto capability : {so::ManagedLaneCapability::RoadVehicles, so::ManagedLaneCapability::Pedestrians,
                     so::ManagedLaneCapability::Tram, so::ManagedLaneCapability::Trolley}) {
                if (!so::HasCapability(port.capabilities, capability)) continue;
                const bool connected = std::any_of(junction.movements.begin(), junction.movements.end(),
                    [&](const so::ManagedJunctionMovement& m) {
                        return so::HasCapability(m.capabilities, capability) &&
                            ((m.from.approachId == approach.id && m.from.definitionLaneIndex == port.definitionLaneIndex) ||
                             (m.to.approachId == approach.id && m.to.definitionLaneIndex == port.definitionLaneIndex));
                    });
                if (!connected) junction.terminalPorts.push_back({{approach.id, port.definitionLaneIndex}, capability});
            }
}

[[nodiscard]] const so::ManagedJunctionPort* FindPort(const so::ManagedJunctionApproach& approach,
    const std::uint32_t lane) noexcept {
    for (const auto& port : approach.ports)
        if (port.definitionLaneIndex == lane) return &port;
    return nullptr;
}

}  // namespace

so::ManagedEndpointMovement LabelOf(const derivation::DerivedMovement& movement, const so::ManagedJunction& junction,
    const so::ManagedJunctionApproach& from, const so::ManagedJunctionApproach& to,
    const so::ManagedLaneCapability capabilities) noexcept {
    // JUNCTION_ROUND.md C4.1 (ports managed_junction.cpp:1815): the graph validator accepts only Continue or UTurn on a
    // continuation edge, and a road connection's edges are continuation edges.
    if (so::IsManagedRoadConnection(junction))
        return movement.kind == MovementKind::UTurn ? so::ManagedEndpointMovement::UTurn
                                                    : so::ManagedEndpointMovement::Continue;
    switch (movement.turn) {
    case derivation::TurnLabel::Straight: return so::ManagedJunctionStraightLabel(from, to, capabilities);
    case derivation::TurnLabel::Left: return so::ManagedEndpointMovement::Left;
    case derivation::TurnLabel::Right: return so::ManagedEndpointMovement::Right;
    case derivation::TurnLabel::None: break;
    }
    switch (movement.kind) {
    case MovementKind::Continue: return so::ManagedEndpointMovement::Continue;
    case MovementKind::Merge: return so::ManagedEndpointMovement::Merge;
    case MovementKind::LaneMergeJoin: return so::ManagedEndpointMovement::Merge;
    case MovementKind::LaneMergeSplit: return so::ManagedEndpointMovement::Diverge;   // not reached (C1.7)
    case MovementKind::Pedestrian: return so::ManagedEndpointMovement::Continue;
    case MovementKind::Crossing: return so::ManagedEndpointMovement::Crossing;
    case MovementKind::UTurn: return so::ManagedEndpointMovement::UTurn;
    case MovementKind::Turn: return so::ManagedEndpointMovement::Continue;           // not reached (C1.7)
    }
    return so::ManagedEndpointMovement::Continue;
}
traffic::JunctionControls ControlsFromArms(const ControlDecisions& controls, const derivation::DerivedJunction& derived) {
    std::map<std::uint32_t, ApproachId> byArm;
    for (const auto& approach : derived.approaches) byArm.emplace(approach.arm, approach.id);
    traffic::JunctionControls out;
    out.revision = controls.revision;
    out.signalsEnabled = controls.signalsEnabled;
    out.phases = controls.phases;
    out.incoming.reserve(controls.incoming.size());
    for (const auto& lane : controls.incoming) {
        const auto found = byArm.find(lane.arm);
        if (found == byArm.end()) continue;
        out.incoming.push_back(traffic::MovementControl{found->second, lane.lane, lane.priority, lane.signalGroup});
    }
    return out;
}

ControlDecisions ControlsToArms(const traffic::JunctionControls& controls, const derivation::DerivedJunction& derived) {
    std::map<ApproachId, std::uint32_t> byApproach;
    for (const auto& approach : derived.approaches) byApproach.emplace(approach.id, approach.arm);
    ControlDecisions out;
    out.revision = controls.revision;
    out.signalsEnabled = controls.signalsEnabled;
    out.phases = controls.phases;
    out.incoming.reserve(controls.incoming.size());
    for (const auto& movement : controls.incoming) {
        const auto found = byApproach.find(movement.approach);
        if (found == byApproach.end()) continue;
        out.incoming.push_back(LaneControl{found->second, movement.laneIndex, movement.priority, movement.signalGroup});
    }
    return out;
}

so::ManagedJunctionNetwork BuildPlaceholders(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const derivation::DerivedNetwork& derived, const Bindings& bindings, Report* report) {
    Report local;
    Report& r = report ? *report : local;
    so::ManagedJunctionNetwork network;
    network.registryGeneration = bindings.registryGeneration;
    for (const auto& [key, dj] : derived.junctions) {
        if (dj.status == derivation::DerivationStatus::DeadEndedByFailure) { ++r.failed; continue; }
        const auto decision = decisions.junctions.find(key);
        // P7: a DeadEnd with Footpath arms (a road end linked to footpaths, OD-3b) carries
        // their pedestrian movements; a plain DeadEnd stays omitted.
        const bool footpathArms = decision != decisions.junctions.end() &&
            std::any_of(decision->second.arms.begin(), decision->second.arms.end(),
                [](const Arm& arm) { return arm.kind == ArmKind::Footpath; });
        // P10 (OD-8): a DeadEnd with U-turns is a one-approach turnaround.
        const bool uturns = dj.junctionClass == JunctionClass::DeadEnd &&
            std::any_of(dj.movements.begin(), dj.movements.end(),
                [](const derivation::DerivedMovement& m) { return m.kind == MovementKind::UTurn; });
        if ((dj.junctionClass == JunctionClass::DeadEnd && !footpathArms && !uturns) ||
            dj.approaches.empty() || (dj.approaches.size() < 2 && !uturns)) {
            ++r.deadEnds;
            continue;
        }
        if (decision == decisions.junctions.end()) { ++r.unbound; continue; }
        const Junction& junction = decision->second;

        so::ManagedJunction placeholder;
        placeholder.id = key;
        placeholder.registryGeneration = bindings.registryGeneration;
        if (const auto endpoint = bindings.endpoints.find(key); endpoint != bindings.endpoints.end())
            placeholder.compatibilityEndpointId = endpoint->second;
        std::map<std::uint32_t, const so::ManagedJunctionApproach*> byArm;   // filled after the loop
        std::vector<std::uint32_t> arms;
        for (const auto& da : dj.approaches) {
            if (da.arm >= junction.arms.size()) { ++r.droppedArms; continue; }
            const Arm& arm = junction.arms[da.arm];
            const auto kind = KindOf(arm);
            const auto segment = bindings.segments.find(arm.road);
            const auto road = decisions.roads.find(arm.road);
            if (!kind || segment == bindings.segments.end() || !segment->second || road == decisions.roads.end()) {
                ++r.droppedArms;
                continue;
            }
            so::ManagedJunctionApproach approach;
            approach.id = da.id;
            approach.segmentId = segment->second;
            approach.segmentSide = SideOf(da.side);
            approach.kind = *kind;
            const auto identity = road->second.Identity();
            approach.definitionIdentity = {identity.manager, identity.mainType, identity.subType};
            approach.physicalOrigin = ToManaged(da.origin);
            approach.outwardTangent = ToManaged(da.outward);
            if (*kind == so::ManagedJunctionApproachKind::Branch) {
                approach.attachedSourceLaneIndex = arm.sourceLane;
                approach.laneMerge = arm.laneMerge;
            }
            if (*kind == so::ManagedJunctionApproachKind::InteriorBefore ||
                *kind == so::ManagedJunctionApproachKind::InteriorAfter) {
                const auto found = content.roads.find(arm.road);
                const auto m = found != content.roads.end() && found->second ?
                    InteriorSample(*found->second, arm.stationMeters) : std::nullopt;
                if (!m) { ++r.droppedArms; continue; }
                approach.segmentSide = *kind == so::ManagedJunctionApproachKind::InteriorBefore ?
                    so::ManagedEndpointSide::B : so::ManagedEndpointSide::A;
                approach.sampleInterval = *m;
                approach.intervalFraction = 0.0f;
                approach.interiorAnchor = ToManaged(found->second->centreline[*m]);
                approach.hasInteriorAnchor = true;
                approach.physicalOrigin = approach.interiorAnchor;
            }
            arms.push_back(da.arm);
            placeholder.approaches.push_back(std::move(approach));
        }
        // One approach only as a turnaround (a SegmentEnd arm), never a cut-down junction.
        const bool turnaround = dj.approaches.size() == 1 && so::IsManagedTurnaroundJunction(placeholder);
        if (placeholder.approaches.size() < 2 && !turnaround) { ++r.unbound; continue; }
        for (std::size_t i = 0; i < arms.size(); ++i) byArm.emplace(arms[i], &placeholder.approaches[i]);

        // Stored physical lane correspondences, end arms only (a binding names a road end).
        for (const auto& pairing : junction.pairings) {
            const auto first = byArm.find(pairing.firstArm);
            const auto second = byArm.find(pairing.secondArm);
            const bool ends = first != byArm.end() && second != byArm.end() &&
                so::IsManagedJunctionEndKind(first->second->kind) && so::IsManagedJunctionEndKind(second->second->kind);
            if (!ends) { ++r.pairings; continue; }
            so::ManagedJunctionLanePair pair;
            pair.first = {first->second->segmentId, first->second->segmentSide, pairing.firstLane};
            pair.second = {second->second->segmentId, second->second->segmentSide, pairing.secondLane};
            placeholder.bindings.push_back(pair);
        }

        placeholder.controls = ControlsFromArms(junction.controls, dj);
        std::erase_if(placeholder.controls.incoming, [&](const traffic::MovementControl& control) {
            return std::none_of(placeholder.approaches.begin(), placeholder.approaches.end(),
                [&](const so::ManagedJunctionApproach& a) { return a.id == control.approach; });
        });
        if (turnaround) {
            // Default uncontrolled; a turnaround's controls are never stored.
            placeholder.controls.incoming.clear();
            placeholder.controls.phases.clear();
            placeholder.controls.signalsEnabled = false;
        }
        placeholder.controlCluster = dj.cluster;
        placeholder.seam = dj.junctionClass == JunctionClass::Through ||
            dj.junctionClass == JunctionClass::ThroughPartition;   // IsSeamClass (SEAM_ROUND D5)
        placeholder.nextMovementId = 0;
        placeholder.revision = PlaceholderSignature(placeholder, dj);
        network.junctions.push_back(std::move(placeholder));
        ++r.placeholders;
    }
    return network;
}

bool ApplyDerivedMovements(so::ManagedJunction& junction, const derivation::DerivedJunction& derived,
    Report* report) noexcept try {
    Report counts;
    std::map<std::uint32_t, ApproachId> armApproach;
    for (const auto& approach : derived.approaches) armApproach.emplace(approach.arm, approach.id);
    std::map<so::ManagedJunctionApproachId, const so::ManagedJunctionApproach*> approaches;
    for (const auto& approach : junction.approaches) approaches.emplace(approach.id, &approach);

    using Key = std::tuple<so::ManagedJunctionApproachId, std::uint32_t, so::ManagedJunctionApproachId, std::uint32_t>;
    std::map<Key, std::size_t> built;
    for (std::size_t i = 0; i < junction.movements.size(); ++i) {
        const auto& m = junction.movements[i];
        built.emplace(Key{m.from.approachId, m.from.definitionLaneIndex, m.to.approachId, m.to.definitionLaneIndex}, i);
    }

    std::vector<so::ManagedJunctionMovement> movements;
    movements.reserve(derived.movements.size());
    std::set<Key> emitted;
    std::set<std::size_t> keptIndices;
    for (const auto& dm : derived.movements) {
        const auto fromId = armApproach.find(dm.fromArm);
        const auto toId = armApproach.find(dm.toArm);
        if (fromId == armApproach.end() || toId == armApproach.end()) { ++counts.unresolved; continue; }
        const auto from = approaches.find(fromId->second);
        const auto to = approaches.find(toId->second);
        if (from == approaches.end() || to == approaches.end()) { ++counts.unresolved; continue; }
        const auto* fromPort = FindPort(*from->second, dm.fromLane);
        const auto* toPort = FindPort(*to->second, dm.toLane);
        if (!fromPort || !toPort) { ++counts.unresolved; continue; }
        const Key key{fromId->second, dm.fromLane, toId->second, dm.toLane};
        if (!emitted.insert(key).second) continue;
        // JUNCTION_ROUND.md C3: the derivation's list is the only movement list. Capabilities, categories, label
        // and lane-drop flag come from the derived movement; the physical set supplies geometry only.
        so::ManagedJunctionMovement movement;
        movement.id = dm.id;
        movement.from = {fromId->second, dm.fromLane};
        movement.to = {toId->second, dm.toLane};
        movement.capabilities = static_cast<so::ManagedLaneCapability>(
            static_cast<std::uint64_t>(Both(fromPort->capabilities, toPort->capabilities)) &
            ~static_cast<std::uint64_t>(Managed(dm.withdrawn)));
        if (static_cast<std::uint64_t>(movement.capabilities) == 0) { ++counts.unresolved; continue; }
        movement.supportedCategories = dm.categories;
        movement.allowedCategories = dm.allowed;
        movement.movement = LabelOf(dm, junction, *from->second, *to->second, movement.capabilities);
        movement.laneDrop = dm.kind == MovementKind::Merge;
        if (const auto existing = built.find(key); existing != built.end()) {
            movement.centerline = junction.movements[existing->second].centerline;
            keptIndices.insert(existing->second);
            ++counts.kept;
            movements.push_back(std::move(movement));
            continue;
        }
        if (dm.kind == MovementKind::Crossing && dm.fromArm == dm.toArm) {
            // C2.3: the old straight 13-point line between the two ports (managed_junction.cpp:2144-2151).
            const auto start = so::ManagedJunctionBoundaryPosition(*fromPort);
            const auto finish = so::ManagedJunctionBoundaryPosition(*toPort);
            movement.centerline.reserve(13);
            for (std::uint32_t sample = 0; sample <= 12; ++sample) {
                const float t = static_cast<float>(sample) / 12.0f;
                movement.centerline.push_back({start.x * (1.0f - t) + finish.x * t,
                    start.y * (1.0f - t) + finish.y * t, start.z * (1.0f - t) + finish.z * t});
            }
        } else {
            // A U-turn (P10, OD-8) is always derived-only: no physical set builds one.
            movement.centerline = so::BuildManagedJunctionCurve(*fromPort, *toPort);
        }
        if (movement.centerline.size() < 2) { ++counts.unresolved; continue; }
        movements.push_back(std::move(movement));
        ++counts.added;
    }
    counts.dropped = junction.movements.size() - keptIndices.size();

    auto next = junction;
    std::sort(movements.begin(), movements.end(),
        [](const so::ManagedJunctionMovement& a, const so::ManagedJunctionMovement& b) { return a.id < b.id; });
    next.movements = std::move(movements);
    next.nextMovementId = 0;
    ComputeTerminals(next);
    if (!so::ValidateManagedJunction(next)) {
        if (report) {
            report->unresolved += counts.unresolved;
        }
        return false;
    }
    junction = std::move(next);
    if (report) {
        report->kept += counts.kept;
        report->dropped += counts.dropped;
        report->added += counts.added;
        report->unresolved += counts.unresolved;
    }
    return true;
} catch (...) {
    return false;
}

}  // namespace wo_infrastructure::builder::road_builder::adapter
