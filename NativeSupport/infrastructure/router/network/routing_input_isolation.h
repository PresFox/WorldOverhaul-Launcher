#pragma once
#include "router/network/managed_traffic_graph.h"
#include <cstddef>
#include <vector>

namespace wo_infrastructure::traffic {
struct RoutingInput;
// What isolation (or a build) left out of the published graph, and why. One
// record per dropped or unbound record; the runtime logs them (contract 6).
enum class RoutingIsolatedKind : std::uint8_t { Segment, Junction, Entrance };
enum class RoutingIsolatedReason : std::uint8_t {
    MissingIdentity,
    DuplicateIdentity,
    MissingContent,
    NotRoutingManager,
    GraphBuildFailed,
    NavigationInvalid,
    AlreadyUnavailable,
    AmbiguousPortOwner,
    JunctionInvalid,
    ControlsInvalid,
    ApproachSegmentDropped,
    EntranceInvalid,
    // Not dropped: the entrance stays in the input but its segment is absent,
    // so it is left out of the build as an unreachable terminal entrance.
    EntranceSegmentAbsent,
    // Appended 2026-10-10: named by whole-graph validation after every record
    // passed on its own (a cross-record fault) and excluded by the worker.
    WholeGraphValidation,
};
struct RoutingIsolatedRecord {
    RoutingIsolatedKind kind{};
    // Segment id, junction id, or (entrance) the connector's endpoint id.
    std::uint64_t id{};
    RoutingIsolatedReason reason{};
    // Graph builder detail for GraphBuildFailed.
    builder::segment_ownership::ManagedGraphBuildFailure graphFailure{builder::segment_ownership::ManagedGraphBuildFailure::None};
    builder::segment_ownership::WorldSegmentId segmentId{};
    std::uint32_t laneIndex{builder::segment_ownership::NoGraphIndex};
    std::uint32_t connectorIndex{};
    builder::segment_ownership::ManagedFloat3 position;
    bool hasPosition{};
    // Appended 2026-10-10. WholeGraphValidation: the validator's static check
    // name (nullptr when another graph builder failure named the record). An
    // excluded entrance is identified by (building, connectorIndex); the
    // pointer is an identity token only, never dereferenced.
    const char* validationCheck{};
    void* building{};
};
// Same excluded record: junction/segment by id, entrance by connector identity.
[[nodiscard]] inline bool SameRoutingRecord(const RoutingIsolatedRecord& a, const RoutingIsolatedRecord& b) noexcept {
    if (a.kind != b.kind) return false;
    return a.kind == RoutingIsolatedKind::Entrance ?
        a.building == b.building && a.connectorIndex == b.connectorIndex : a.id == b.id;
}
// Why BuildSectionedRouting returned false.
enum class RoutingBuildFailure : std::uint8_t {
    None,
    InvalidInput,        // missing input/junctions/generation, ambiguous identities
    RestrictionsClosed,
    GraphBuild,          // a data fault in the local graph; see the graph report
    NavigationBuild,
    Compose,             // section composition logic error (not a data fault)
    Allocation,
    Unexpected,
};
[[nodiscard]] inline const char* RoutingIsolatedReasonText(const RoutingIsolatedReason reason) noexcept {
    switch (reason) {
    case RoutingIsolatedReason::MissingIdentity: return "missing identity";
    case RoutingIsolatedReason::DuplicateIdentity: return "duplicate identity";
    case RoutingIsolatedReason::MissingContent: return "segment has no lane content";
    case RoutingIsolatedReason::NotRoutingManager: return "not a routing manager";
    case RoutingIsolatedReason::GraphBuildFailed: return "graph build failed";
    case RoutingIsolatedReason::NavigationInvalid: return "navigation build rejected it";
    case RoutingIsolatedReason::AlreadyUnavailable: return "junction already runtime-unavailable";
    case RoutingIsolatedReason::AmbiguousPortOwner: return "lane sample owned by two junctions";
    case RoutingIsolatedReason::JunctionInvalid: return "junction record invalid";
    case RoutingIsolatedReason::ControlsInvalid: return "junction controls invalid";
    case RoutingIsolatedReason::ApproachSegmentDropped: return "an approach segment is missing or was dropped";
    case RoutingIsolatedReason::EntranceInvalid: return "entrance metadata invalid";
    case RoutingIsolatedReason::EntranceSegmentAbsent: return "entrance segment absent (unreachable terminal entrance)";
    case RoutingIsolatedReason::WholeGraphValidation: return "named by whole-graph validation";
    }
    return "unknown";
}
[[nodiscard]] inline const char* RoutingBuildFailureText(const RoutingBuildFailure failure) noexcept {
    switch (failure) {
    case RoutingBuildFailure::None: return "none";
    case RoutingBuildFailure::InvalidInput: return "invalid input";
    case RoutingBuildFailure::RestrictionsClosed: return "restrictions closed";
    case RoutingBuildFailure::GraphBuild: return "graph build";
    case RoutingBuildFailure::NavigationBuild: return "navigation build";
    case RoutingBuildFailure::Compose: return "section composition";
    case RoutingBuildFailure::Allocation: return "allocation";
    case RoutingBuildFailure::Unexpected: return "unexpected exception";
    }
    return "unknown";
}
struct RoutingIsolation {
    std::size_t segments{}, junctions{}, entrances{};
    // Appended 2026-10-06: every dropped record with its reason, plus
    // entrances left unbound because their segment is absent.
    std::vector<RoutingIsolatedRecord> records;
};
enum class RoutingRecordStatus { Valid, Invalid, Retry };
using RoutingRecordValidator = RoutingRecordStatus (*)(const builder::segment_ownership::ManagedTrafficGraph&,
    std::span<const builder::segment_ownership::ManagedGraphSegmentView>,
    const builder::segment_ownership::ManagedJunctionNetwork&);
// Exceptional recovery path, run on the graph worker using captured values.
// No native reads. Reject ambiguous/local invalid records, preserving all
// independently validated topology and explicit endpoint restrictions.
bool IsolateRoutingInput(const RoutingInput&, RoutingInput&, RoutingIsolation&,
    RoutingRecordValidator = nullptr) noexcept;

// ---- Whole-graph exclusion (2026-10-10) ------------------------------------
// The record a failed graph build names, narrowest first: junction, then
// building entrance, then segment. An InvalidGraph failure uses the
// validator's issue; any other builder failure its junction/segment id. The
// record carries reason WholeGraphValidation. False when none is named.
[[nodiscard]] bool RoutingRecordFromGraphReport(
    const builder::segment_ownership::ManagedTrafficGraphBuildReport&, RoutingIsolatedRecord&) noexcept;
// Removes exactly these records from a captured input, value-only, as
// isolation would: an excluded junction becomes unavailable (its native-end
// pedestrian shortcuts suppressed, then dropped); an excluded segment loses its
// arms at every junction (DropManagedJunctionApproaches, as revision-local
// normalization does); an excluded entrance loses the passages through it.
// False only when the copy cannot be made.
[[nodiscard]] bool ExcludeRoutingRecords(const RoutingInput&, RoutingInput&,
    std::span<const RoutingIsolatedRecord>) noexcept;
// Fingerprint of each record's own captured data plus its direct neighbours
// (a junction's approach roads; a segment's junctions; an entrance's road).
// Zero when the record is absent. Neighbour terms are order-independent. A
// changed fingerprint re-admits an excluded record for a retry.
void RoutingRecordFingerprints(const RoutingInput&, std::span<const RoutingIsolatedRecord>,
    std::span<std::uint64_t>) noexcept;
}
