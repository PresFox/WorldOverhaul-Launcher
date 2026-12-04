#pragma once
// P5b worker A (PLAN.md §3.3.5 step 5, §3.4.7; P5B_CONTRACT.md §2 item 6): the derived
// network as the only managed junction input. Pure C++20 over managed_junction.h and the
// derivation: no native, registry, Windows or logging (DerivedJunctionAdapterValidation
// links it with the ManagedJunctionValidation sources only). Deterministic: ordered
// containers, ids from network_model.h hashes.
//
// A placeholder is port-less: managed_network's PrepareLocalBundle builds its ports from
// the current road content (RebuildManagedJunctionFromContent), then its boundaries and
// physical movements, then ApplyDerivedMovements makes the derived set authoritative.
#include "builder/junctions/managed_junction.h"
#include "builder/roads/junction_derivation.h"
#include "builder/roads/network_model.h"
#include "router/traffic/traffic_policy_types.h"

#include <cstddef>
#include <cstdint>
#include <map>

namespace wo_infrastructure::builder::road_builder::adapter {

// Runtime ids of the bound pieces (registry::SegmentId / registry::EndpointId). A road
// without an entry is unbound: its arms are left out of the placeholder.
struct Bindings final {
    std::map<RoadKey, segment_ownership::WorldSegmentId> segments;
    std::map<JunctionKey, segment_ownership::WorldEndpointId> endpoints;
    std::uint64_t registryGeneration{};
};

struct Report final {
    // BuildPlaceholders
    std::size_t placeholders{};
    std::size_t deadEnds{};       // DeadEnd without Footpath arms, or fewer than 2 derived approaches: omitted
    std::size_t failed{};         // DeadEndedByFailure: omitted (its lanes stay free nodes)
    std::size_t droppedArms{};    // arm on an unbound road, or an interior arm without a sample
    std::size_t unbound{};        // fewer than 2 placeholder approaches left: omitted
    std::size_t pairings{};       // stored pairings not expressible as end-arm bindings
    // ApplyDerivedMovements
    std::size_t kept{};           // built geometry kept
    std::size_t dropped{};        // built movements the derivation does not list
    std::size_t added{};          // derived-only movements (BuildManagedJunctionCurve or the crossing line)
    std::size_t unresolved{};     // derived movements whose approach or port is absent
};

// One port-less ManagedJunction per derived junction with >= 2 approaches, ascending key.
// id = JunctionKey; approach id = DerivedApproach::id. Kinds by arm: End and Footpath ->
// SegmentEnd; Branch -> Branch (attachedSourceLaneIndex = sourceLane, laneMerge);
// HostBefore / HostAfter at A or B -> ReceivingRoadEnd, at Interior -> InteriorBefore /
// InteriorAfter (side B / A, sampleInterval = the nearest content sample, fraction 0,
// anchored). bindings from the stored pairings; controls = ControlsFromArms;
// nextMovementId = 0; revision = a signature of everything above plus the derived
// junction's revisions, ids and movement kinds (nonzero; equal inputs give equal values).
[[nodiscard]] segment_ownership::ManagedJunctionNetwork BuildPlaceholders(const NetworkDecisions& decisions,
    const ContentSnapshot& content, const derivation::DerivedNetwork& derived, const Bindings& bindings,
    Report* report = nullptr);

// After the physical build of a placeholder (approaches with ports): a pass-through of the
// derivation's movement list (JUNCTION_ROUND.md C3). Every derived movement becomes one
// managed movement: id = MovementId; capabilities = both ports' capabilities minus the
// derived `withdrawn` bits; supportedCategories = DerivedMovement::categories;
// allowedCategories = DerivedMovement::allowed; movement = LabelOf; laneDrop = a derived
// Merge. The physical set only supplies geometry: a built movement with the same (from
// approach, from lane, to approach, to lane) gives its centerline; a same-arm Crossing
// without one gets the old straight 13-point line; the rest BuildManagedJunctionCurve.
// Built movements the derivation does not list are dropped. nextMovementId = 0; terminal
// ports recomputed; movements sorted by id. False (junction unchanged) when the result
// fails ValidateManagedJunction.
[[nodiscard]] bool ApplyDerivedMovements(segment_ownership::ManagedJunction& junction,
    const derivation::DerivedJunction& derived, Report* report = nullptr) noexcept;

// The managed label of a derived movement (JUNCTION_ROUND.md C3, C4.1). At a road
// connection (IsManagedRoadConnection(junction)) every movement but a UTurn is Continue
// (the graph validator accepts only Continue or UTurn on a continuation edge). Otherwise
// `turn` Straight gives ManagedJunctionStraightLabel(from, to, capabilities), Left and
// Right give that label, and `turn` None maps the kind: Continue and Pedestrian ->
// Continue, Merge and LaneMergeJoin -> Merge, LaneMergeSplit -> Diverge, Crossing ->
// Crossing, UTurn -> UTurn, Turn -> Continue.
[[nodiscard]] segment_ownership::ManagedEndpointMovement LabelOf(const derivation::DerivedMovement& movement,
    const segment_ownership::ManagedJunction& junction, const segment_ownership::ManagedJunctionApproach& from,
    const segment_ownership::ManagedJunctionApproach& to,
    segment_ownership::ManagedLaneCapability capabilities) noexcept;

// MovementControl{approach, laneIndex} <-> LaneControl{arm, lane} through
// DerivedApproach::arm. Entries naming an unknown approach / arm are left out.
[[nodiscard]] traffic::JunctionControls ControlsFromArms(const ControlDecisions& controls,
    const derivation::DerivedJunction& derived);
[[nodiscard]] ControlDecisions ControlsToArms(const traffic::JunctionControls& controls,
    const derivation::DerivedJunction& derived);

}  // namespace wo_infrastructure::builder::road_builder::adapter
