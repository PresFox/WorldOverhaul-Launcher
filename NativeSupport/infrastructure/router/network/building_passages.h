#pragma once

#include "router/network/managed_traffic_graph.h"

#include <cstdint>
#include <span>
#include <vector>

namespace wo_infrastructure::traffic::building_passages {

using builder::segment_ownership::ManagedBuildingEntrance;
using builder::segment_ownership::ManagedFloat3;

// Audited native connector kinds (ParseBuildingDefinition / 14057DBC0).
inline constexpr std::int32_t ConnectorKindRoad = 0;
inline constexpr std::int32_t ConnectorKindPedestrian = 2;
// Native definition types that may additionally pass pedestrians through
// every eligible exit (14057DBC0): the pedestrian bridge, and a monument with
// $MONUMENT_ENABLE_TRESPASSING set.
inline constexpr std::int32_t NativeTypePedestrianBridge = 0x50;
inline constexpr std::int32_t NativeTypeMonument = 0x21;

// How a passage earned its eligibility. Kept explicit so the graph and the
// search can preserve native semantics instead of flattening them.
enum class PassageEligibility : std::uint8_t {
    // Adjacent same-kind connectors that both carry the native ALLOWPASS byte
    // and are published as a pair by the placement finalizer.
    PairedAllowPass,
    // Pedestrian bridge, or a monument with trespassing enabled: the broader
    // native walking exit set for the definition type.
    PedestrianExits,
};

// Immutable passage record. It contains captured values only: no native
// pointer is followed, and no managed road-segment identity is required, so a
// passage can carry precise interior geometry even when the building's
// internal segment is not part of the managed road inventory.
struct BuildingPassage {
    // Deterministic within one derivation (building order, then end points).
    std::uint64_t id{};
    // Stable managed identity of the owning live building. Route references and
    // retained sections validate against this pair, so unrelated insertion or
    // reordering cannot alias a passage while a removed or reused building
    // address is rejected. Zero means the building had no managed tail when it
    // was captured, and the record is then unusable for retained references.
    // world_overhaul::core::WorldBuildingId; kept as a plain integer so this
    // header stays free of the Core live-building chain.
    std::uint64_t buildingId{};
    std::uint64_t worldGeneration{};
    // Capture-time building identity. Valid for the lifetime of the routing
    // snapshot that owns this record; never serialized.
    void* building{};
    std::uint32_t entryIndex{};
    std::uint32_t exitIndex{};
    std::int32_t connectorKind{};
    PassageEligibility eligibility{PassageEligibility::PairedAllowPass};
    // Mode availability. A paired ALLOWPASS road pair may carry vehicles only
    // when its native road interior was captured and validated, and walking
    // only when the connector's optional walking geometry decoded cleanly. A
    // failed vehicle capture therefore disables vehicle transit locally and
    // leaves the walking passage intact, and vice versa.
    // Vehicle transit is captured per direction: the native detail builder
    // offsets the two travel directions onto opposite sides of the stored
    // centreline (1406831A0 `+`/`-` branch pair), so a passage that has one
    // direction validated must not reuse it for the other.
    bool vehicles{};
    bool vehiclesReverse{};
    bool pedestrians{};
    bool hasAdvancedPoints{};
    // Entry position, forward entry advanced points, backward exit advanced
    // points, exit position — the native walking assembly order.
    std::vector<ManagedFloat3> geometry;
    double lengthMeters{};
    // Captured native road interior of a validated vehicle passage, oriented
    // entry -> exit. Empty when vehicle transit is not available. It is never a
    // chord, an external road tail or a pedestrian advanced-point substitute.
    std::vector<ManagedFloat3> vehicleGeometry;
    double vehicleLengthMeters{};
    // Exit -> entry interior of the same pair, captured independently.
    std::vector<ManagedFloat3> vehicleGeometryReverse;
    double vehicleReverseLengthMeters{};
    std::uint8_t passageWires{};   // kPassage* bits of the owning building (tram routing CONTRACT.md §2.5)
};

// Captured native vehicle interior of one adjacent road ALLOWPASS connector
// pair. The record is directed: `entryIndex -> exitIndex` is the exact
// traversal this polyline was decoded for, and both directions are captured
// separately. It is a game-thread value: no segment pointer survives into the
// worker.
struct VehiclePassageGeometry {
    void* building{};
    std::uint32_t entryIndex{};
    std::uint32_t exitIndex{};
    std::vector<ManagedFloat3> geometry;
    double lengthMeters{};
};

// Definition-level facts the derivation needs. Captured on the game thread;
// the worker never reads a native definition.
struct BuildingFacts {
    void* building{};
    // Managed live-building identity captured with the other facts.
    std::uint64_t buildingId{};
    std::uint64_t worldGeneration{};
    std::int32_t nativeType{};
    bool monumentTrespassEnabled{};
    bool completed{};
    bool demolishing{};
    std::uint8_t passageWires{};   // kPassage* bits of the definition (tram routing CONTRACT.md §2.5)
};

struct DerivationStats {
    std::size_t paired{}, pedestrianExits{}, rejected{};
};

[[nodiscard]] double PassageLength(std::span<const ManagedFloat3> geometry) noexcept;

// The verified native adjacent-pair rule (functions/infrastructure/
// 140518A80_FinalizeInfrastructurePlacement.c: an even connector index pairs
// with the next record and an odd index with the previous one, only when both
// records carry the `+0x38` byte and their `+0` kind matches, and the finalizer
// writes each index into the other endpoint's `+0xA0`). A pair that is not
// adjacent, not reciprocal, or of mixed kind is not a native passage and must
// not be published.
[[nodiscard]] inline bool ReciprocalAdjacentPair(const std::uint32_t indexA,
    const std::uint32_t indexB, const std::uint32_t pairedIndexA,
    const std::uint32_t pairedIndexB, const bool allowPassA, const bool allowPassB,
    const std::int32_t kindA, const std::int32_t kindB) noexcept {
    if (!allowPassA || !allowPassB) return false;
    if (kindA != kindB) return false;
    if (indexA == indexB) return false;
    if (pairedIndexA != indexB || pairedIndexB != indexA) return false;
    const std::uint32_t expected =
        (indexA % 2u) == 0u ? indexA + 1u : indexA - 1u;
    return indexB == expected;
}

// Pure derivation from already-validated capture data. Unfinished or
// demolishing buildings produce no passage. A paired ALLOWPASS passage carries
// vehicles only for road connectors; walking accepts road and footpath
// connectors. Duplicate end points are emitted once.
[[nodiscard]] std::vector<BuildingPassage> DeriveBuildingPassages(
    std::span<const ManagedBuildingEntrance> entrances,
    std::span<const BuildingFacts> facts,
    DerivationStats* stats = nullptr,
    std::span<const VehiclePassageGeometry> vehiclePassages = {});

}  // namespace wo_infrastructure::traffic::building_passages
