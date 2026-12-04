#pragma once
// The registry facts the pure junction, cut and attachment code reads per definition identity (RB-J, RB_CONTRACT.md
// user rule 2: nothing is decided from a piece's main type or subtype). The pure modules (managed_junction.cpp,
// managed_junction_approach_geometry.cpp, managed_road_cuts.cpp, lane_attachment_selector.cpp) include no registry header
// and are linked into many offline fixtures, so the facts arrive through one installable probe, like the builder
// constants table (builder_core/builder_constants.h). managed_network_runtime.cpp installs the live probe
// (registry_authority::FactsOf) when the runtime initializes and clears it on shutdown; a fixture installs its own
// (tests/managed_definition_facts_fixture.h). Header only: no CMake entry.
//
// nullopt: no definition (a native segment of manager 2, 3 or 0xB, an unknown identity, or no probe): the piece counts as
// a ground piece that is not a bridge and not mud (RB_CONTRACT.md §0, D18).
#include "builder/network/managed_segment_tail.h"

#include <atomic>
#include <optional>

namespace wo_infrastructure::builder::segment_ownership {

struct ManagedDefinitionFacts final {
    bool bridge{};   // registry_authority::Facts::form == Bridge
    bool mud{};      // registry_authority::Facts::mud
};

using ManagedDefinitionFactsProbe = std::optional<ManagedDefinitionFacts> (*)(
    const ManagedInfrastructureIdentity& identity) noexcept;

namespace detail {
inline std::atomic<ManagedDefinitionFactsProbe>& DefinitionFactsProbeSlot() noexcept {
    static std::atomic<ManagedDefinitionFactsProbe> slot{nullptr};
    return slot;
}
}  // namespace detail

// Installs (or, with nullptr, clears) the probe. Any thread.
inline void SetManagedDefinitionFactsProbe(const ManagedDefinitionFactsProbe probe) noexcept {
    detail::DefinitionFactsProbeSlot().store(probe, std::memory_order_release);
}

[[nodiscard]] inline std::optional<ManagedDefinitionFacts> ManagedDefinitionFactsOf(
    const ManagedInfrastructureIdentity& identity) noexcept {
    const auto probe = detail::DefinitionFactsProbeSlot().load(std::memory_order_acquire);
    return probe ? probe(identity) : std::nullopt;
}

// True for a definition of form Bridge (road bridge, foot bridge, rail bridge, conveyor, cableway).
[[nodiscard]] inline bool IsManagedBridgeDefinition(const ManagedInfrastructureIdentity& identity) noexcept {
    const auto facts = ManagedDefinitionFactsOf(identity);
    return facts && facts->bridge;
}

// True for a family's mud definition (road/footpath subcategory MUD).
[[nodiscard]] inline bool IsManagedMudDefinition(const ManagedInfrastructureIdentity& identity) noexcept {
    const auto facts = ManagedDefinitionFactsOf(identity);
    return facts && facts->mud;
}

}  // namespace wo_infrastructure::builder::segment_ownership