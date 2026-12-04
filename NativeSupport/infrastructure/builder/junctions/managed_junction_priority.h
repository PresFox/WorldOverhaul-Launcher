#pragma once

#include "builder/junctions/managed_junction.h"

namespace wo_infrastructure::builder::segment_ownership {
struct ManagedSegmentSnapshot;
struct ManagedEndpointSnapshot;
}

namespace wo_infrastructure::builder::junction_priority {

struct PriorityChoice final {
    segment_ownership::ManagedJunctionApproachId approachId{};
    traffic::PriorityRule priority{traffic::PriorityRule::Uncontrolled};
    // Display-only: current incoming lanes disagree, or use a rule (Stop)
    // outside this editor. Preserve them until that approach is edited.
    bool mixed{};
};

struct PriorityEditDraft final {
    segment_ownership::ManagedJunctionId junctionId{};
    std::uint64_t networkRevision{};
    std::uint64_t junctionRevision{};
    std::uint64_t controlsRevision{};
    std::uint64_t registryGeneration{};
    std::vector<PriorityChoice> choices;
};

// JUNCTION_ROUND.md C6 D2: re-derived at every publication. An approach with a stored control row (Uncontrolled
// included) keeps it; every other editable approach of a junction that has roundabout and non-roundabout roads gets
// Priority (roundabout road) or Yield. Nothing is stored here; the user's first edit stores the full set.
[[nodiscard]] bool ApplyRoundaboutDefaults(
    segment_ownership::ManagedJunctionNetwork& next,
    std::span<const segment_ownership::ManagedJunctionPolicySegment> segments) noexcept;

[[nodiscard]] bool IsPriorityEditableJunction(
    const segment_ownership::ManagedJunction& junction) noexcept;

struct NativeHubAlias final {
    segment_ownership::WorldEndpointId endpointId{};
    segment_ownership::ManagedJunctionId junctionId{};
};
// Pure UI lookup preparation from one current native capture. Independent
// junctions retain their separate topology/persistence ownership: only complete
// matching native hub incidence creates an alias. Never dereferences or retains
// native pointers. Ambiguous endpoint ownership is omitted; failure keeps output.
[[nodiscard]] bool BuildNativeHubAliases(
    const segment_ownership::ManagedJunctionNetwork& network,
    std::span<const segment_ownership::ManagedSegmentSnapshot> sources,
    std::span<const segment_ownership::ManagedEndpointSnapshot> endpoints,
    std::vector<NativeHubAlias>& output) noexcept;

[[nodiscard]] bool BuildPriorityEditDraft(
    const segment_ownership::ManagedJunctionNetwork& network,
    segment_ownership::ManagedJunctionId junctionId, PriorityEditDraft& output) noexcept;

// Submit only deliberately edited rows. An approach edit replaces the default
// and every lane override's priority, preserving signal group assignments.
// Reset applies Uncontrolled to every existing control and eligible approach.
// Applying this editor activates priority mode (signalsEnabled=false), while
// preserving signal phase/group metadata for a later signal editor.
// All revision/identity checks and preparation complete before output changes.
[[nodiscard]] bool PreparePriorityEdit(
    const segment_ownership::ManagedJunctionNetwork& network,
    const PriorityEditDraft& draft, std::span<const PriorityChoice> edits,
    traffic::JunctionControls& output, bool resetAll = false) noexcept;

// One phase per permitted incoming approach, with every incoming lane assigned
// to that approach's group. Retains priority rules for switching back later.
[[nodiscard]] bool PrepareAutomaticSignals(
    const segment_ownership::ManagedJunctionNetwork& network,
    const PriorityEditDraft& draft, traffic::JunctionControls& output) noexcept;

} // namespace wo_infrastructure::builder::junction_priority
