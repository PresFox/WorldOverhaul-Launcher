#pragma once

#include "native/endpoint_native_abi.h"
#include "builder/network/managed_segment_tail.h"
#include "router/network/managed_segment_traffic.h"
#include "builder/junctions/managed_junction.h"
#include "router/network/shared_graph_vector.h"
#include "router/network/sectioned_storage.h"

#include <cstdint>
#include <limits>
#include <map>
#include <memory>
#include <span>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::segment_ownership {

using ManagedGraphNodeId = std::uint64_t;
using ManagedGraphEdgeId = std::uint64_t;
using ManagedGraphJunctionId = std::uint64_t;
using ManagedGraphConflictZoneId = std::uint64_t;

inline constexpr ManagedGraphNodeId NoGraphNode = 0;
inline constexpr ManagedGraphEdgeId NoGraphEdge = 0;
inline constexpr std::uint32_t NoGraphIndex =
    std::numeric_limits<std::uint32_t>::max();

enum class ManagedTrafficNetworkKind : std::uint8_t {
    Road,
    RoadBridge,
    Footpath,
};

enum class ManagedGraphNodeKind : std::uint8_t {
    LanePort,
    LaneInterior,
    Crossing = 3,
    BuildingEntrance,
    // Dedicated directional ports of one captured building passage. They are
    // deliberately distinct from a terminal BuildingEntrance: an actor on an
    // attached lane may enter a PassageEntry port, cross the captured interior
    // to the matching PassageExit port and leave onto the far lane, while an
    // ordinary destination entrance stays terminal for transit. A PassageEntry
    // never links back to the lane it received from, so no lane -> entry ->
    // lane bypass can be formed.
    PassageEntry,
    PassageExit,
};

// Every traversable direction is a separate directed edge. A bidirectional
// physical footpath lane therefore produces two LaneTravel edges that refer to
// the same WorldLaneId.
enum class ManagedGraphEdgeKind : std::uint8_t {
    LaneTravel,
    JunctionMovement,
    LaneChange,
    Crossing,
    BuildingAccess,
    EndpointContinuation,
    // Captured interior of one building passage, joining the paired entrance
    // nodes. It deliberately has no managed lane or segment identity: the
    // centreline is the captured native geometry.
    BuildingPassage,
    // The lane-facing attachment of a passage port: a real lane endpoint of the
    // captured connector's segment. It carries the connector's own permission
    // (input/output flag and lane direction) and the native segment identity it
    // attaches to, exactly like a BuildingAccess arc, but terminates at a
    // PassageEntry/PassageExit port rather than at a building entrance.
    PassageApproach,
};

enum class ManagedGraphMovement : std::uint8_t {
    None,
    Continue,
    Left,
    Right,
    UTurn,
    Merge,
    Diverge,
    Cross,
};

enum class ManagedTrafficControlKind : std::uint8_t {
    None,
    Yield,
    Stop,
    Signal,
    Semaphore,
};

// Placement-time snapshot; native pointers are borrowed, never serialized or
// dereferenced by graph readers. Connector flags retain their raw native values.
struct ManagedBuildingEntrance {
    void* building{};
    void* connectorRecord{};
    std::uint32_t connectorIndex{};
    std::int32_t connectorKind{};
    bool inputEnabled{};
    bool outputEnabled{};
    ManagedFloat3 position;
    ManagedFloat3 directionPoint;
    void* nativeSegment{};
    void* nativeEndpoint{};
    WorldSegmentId segmentId{};
    WorldEndpointId endpointId{};
    ManagedEndpointSide side{ManagedEndpointSide::External};
    // Connector +0x20: the interior segment native route search places in its
    // search record. It is a different field from nativeSegment (+0x28). It is
    // a game-thread capture identity only: the graph, the workers and the
    // passage derivation must never dereference it, and no captured geometry
    // may depend on it resolving to a managed segment.
    void* internalSegment{};
    // Connector +0x38: the native ALLOWPASS byte the placement finalizer tests
    // before publishing an adjacent entry/exit pair.
    bool allowPass{};
    // Endpoint +0xA0: the finalized paired connector index for this building,
    // or NoGraphIndex when native published none. Parallel to the endpoint's
    // building vector, not to connectorIndex.
    std::uint32_t pairedIndex{NoGraphIndex};
    // Connector +0x48/+0x50: optional advanced-point vector (12-byte XYZ
    // elements). Entry points are consumed forward and exit points backward,
    // as the native walking polyline assembly does.
    std::vector<ManagedFloat3> advancedPoints;
    // The optional advanced vector existed but was structurally invalid or not
    // finite. The connector is still a valid terminal entrance; only a passage
    // that would use this geometry is disabled.
    bool advancedPointsInvalid{};
    // Building +0x318 null and +0x5D0 set: an infrastructure work object
    // (construction or demolition site). Native binds its connector to the road
    // end of the building the conveyor, pipe or line is attached to; the object
    // itself can lie hundreds of metres away (long electricity lines). Vehicles
    // deliver at that road end, so its vehicle access sits there.
    bool workObject{};
};

struct ManagedGraphNode {
    ManagedGraphNodeId id{NoGraphNode};
    ManagedGraphNodeKind kind{ManagedGraphNodeKind::LaneInterior};
    ManagedFloat3 worldPosition;
    WorldSegmentId segmentId{};
    // Segment-end identity. Managed junction association is independent
    // and uses managedJunctionId.
    WorldEndpointId endpointId{};
    WorldLaneId laneId{};
    WorldLanePortId lanePortId{NoLanePort};
    std::uint64_t externalOwnerId{};
    ManagedJunctionId managedJunctionId{NoManagedJunction};
    std::uint32_t buildingEntranceIndex{NoGraphIndex};
};

// Physical capability and current policy are intentionally separate. For
// example, a road lane may physically support road vehicles while its current
// policy permits only buses and emergency vehicles.
struct ManagedGraphAccess {
    SharedGraphVector<TrafficCategoryId> supports;
    SharedGraphVector<TrafficCategoryId> allowed;
};

// BuildingPassage interiors have no lane; the owning building definition says
// which wires and tracks run through it (+0x9B0 $ROADVEHICLE_ELETRIC,
// +0x9B1 $ROADVEHICLE_TRAM or subtype 0x24 TRAM).
inline constexpr std::uint8_t kPassageTrolleyWire = 1u << 0;
inline constexpr std::uint8_t kPassageTramTrack = 1u << 1;

struct ManagedGraphEdge {
    ManagedGraphEdgeId id{NoGraphEdge};
    std::uint32_t fromNodeIndex{NoGraphIndex};
    std::uint32_t toNodeIndex{NoGraphIndex};
    ManagedGraphEdgeKind kind{ManagedGraphEdgeKind::LaneTravel};
    ManagedGraphMovement movement{ManagedGraphMovement::None};
    ManagedTrafficNetworkKind network{ManagedTrafficNetworkKind::Road};
    ManagedTrafficControlKind control{ManagedTrafficControlKind::None};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    WorldSegmentId segmentId{};
    WorldEndpointId endpointId{};
    WorldLaneId laneId{};
    ManagedJunctionMovementId junctionMovementId{};
    std::uint32_t laneTrafficStateIndex{NoLaneTrafficStateIndex};
    float lengthMeters{};
    float maximumSpeedKmh{};
    float baseTraversalCost{};
    ManagedGraphAccess access;
    SharedGraphVector<ManagedFloat3> centerline;
    ManagedJunctionId managedJunctionId{NoManagedJunction};
    // Destination-side native endpoint of an arc that spans two endpoints (a
    // captured passage interior). Zero when the arc has a single endpoint.
    // Admission consults restrictions for both ends, so a passage whose far
    // connector was restricted or removed stops being enterable immediately.
    WorldEndpointId destinationEndpointId{};
    // Stable identity of the captured passage a BuildingPassage edge belongs
    // to, plus its directed connector pair. The simulation identifies the
    // passage an actor is crossing from these values alone, so no native
    // pointer and no borrowed arc address is ever retained.
    std::uint64_t passageBuildingId{};
    std::uint64_t passageWorldGeneration{};
    std::uint32_t passageEntryIndex{};
    std::uint32_t passageExitIndex{};
    // BuildingPassage only: kPassage* bits of the owning building.
    std::uint8_t passageWires{};
    // JUNCTION_ROUND.md C0.5 (J7): the movement is an OD-21 lane drop (ManagedJunctionMovement::laneDrop). A
    // controller yields it (C4.4); at a seam, which has no controller, the simulation does (C4.3).
    bool laneDrop{};
};

// A conflict zone groups movements that cannot safely occupy the same physical
// junction area simultaneously. Reservation and signal timing are runtime
// controller state and are not stored in this immutable topology snapshot.
struct ManagedGraphConflictZone {
    ManagedGraphConflictZoneId id{};
    std::vector<std::uint32_t> conflictingEdgeIndices;
};

struct ManagedGraphJunction {
    ManagedGraphJunctionId id{};
    ManagedJunctionId managedJunctionId{NoManagedJunction};
    // Native incidence carrier, when one still exists. It is never used as the
    // physical center of a managed movement.
    WorldEndpointId compatibilityEndpointId{};
    std::vector<std::uint32_t> portNodeIndices;
    // Complete physical movement identity set from the immutable junction
    // snapshot. Directed graph edges are a policy-enabled subset of this set.
    std::vector<ManagedJunctionMovementId> movementIds;
    std::vector<std::uint32_t> movementEdgeIndices;
    std::vector<ManagedGraphConflictZone> conflictZones;
};

// Compressed outgoing adjacency keeps route searches allocation-free. Offsets
// contains nodes.size()+1 entries; outgoingEdges stores indices into edges.
struct ManagedTrafficGraph final {
    std::uint64_t revision{};
    // Exact managed-junction topology revision used to build this graph.
    std::uint64_t junctionRevision{};
    std::uint64_t registryGeneration{};
    traffic::SectionedVector<ManagedGraphNode> nodes;
    traffic::SectionedVector<ManagedGraphEdge> edges;
    traffic::SectionedVector<ManagedGraphJunction> junctions;
    traffic::SectionedVector<ManagedBuildingEntrance> buildingEntrances;
    bool sectioned{};
    traffic::SectionedVector<SharedGraphVector<std::uint32_t>> outgoingByNode, incomingByNode;
    std::vector<std::uint32_t> outgoingOffsets;
    std::vector<std::uint32_t> outgoingEdges;
    std::vector<std::uint32_t> incomingOffsets;
    std::vector<std::uint32_t> incomingEdges;
};

struct ManagedGraphSegmentView final {
    WorldSegmentId id{};
    ManagedTrafficNetworkKind network{ManagedTrafficNetworkKind::Road};
    ManagedSegmentContentPtr content;
    ManagedSegmentTrafficStatePtr traffic;
    WorldEndpointId endpointAId{};
    WorldEndpointId endpointBId{};
};

// Runtime quarantine removes only failed junction connections; the road ends of
// their arms lose their endpoint identity as well.
void ExcludeUnavailableJunctions(ManagedJunctionNetwork&,
    std::vector<ManagedGraphSegmentView>&) noexcept;

struct ManagedTrafficGraphBuildStats {
    std::size_t segmentChunksBuilt{}, segmentChunksReused{}, sourceSamplesBuilt{};
    std::size_t nodesAssembled{}, edgesAssembled{}, junctionConflictPairs{};
};

// Minimal passage input for the graph builder. The capture record lives in
// building_passages.h; the graph only needs these fields, which keeps this
// header independent of the passage and capture headers.
struct ManagedGraphPassageInput {
    // Managed live building identity. Zero is rejected: a passage never falls
    // back to pointer-only identity, so address reuse cannot alias it.
    std::uint64_t buildingId{}, worldGeneration{};
    void* building{};
    std::uint32_t entryIndex{}, exitIndex{};
    bool vehicles{}, vehiclesReverse{}, pedestrians{};
    // Captured native walking centreline (entry position, forward entry
    // advanced points, backward exit advanced points, exit position).
    SharedGraphVector<ManagedFloat3> centerline;
    // Captured native road interior centreline for a validated vehicle passage,
    // oriented entry -> exit. Empty when vehicle transit is not validated, in
    // which case no vehicle interior edge is published for this passage.
    SharedGraphVector<ManagedFloat3> vehicleCenterline;
    // The opposite direction's independently captured interior. The native
    // detail builder offsets the two directions onto opposite sides, so this
    // is never the reversed forward line.
    SharedGraphVector<ManagedFloat3> vehicleCenterlineReverse;
    // kPassage* bits of the owning building; copied to every BuildingPassage edge.
    std::uint8_t passageWires{};
};
// Owned by a single build thread. Contains only the latest successful input's
// road fragments; keys retain immutable owners, never borrowed pointer tokens.
// The published graph remains flat: assembly/adjacency still costs O(V + E).
struct ManagedTrafficGraphBuildCache {
    struct State;
    std::shared_ptr<const State> state;
    [[nodiscard]] std::size_t SegmentCount() const noexcept;
};

// Graph-integrity diagnostics. A build fails only for a structurally impossible
// record; lane-level problems are skipped or repaired and listed here instead.
enum class ManagedGraphBuildFailure : std::uint8_t {
    None,
    Exception,
    DuplicateSegment,
    SegmentWithoutContent,
    SegmentRegistryGeneration,
    NonFiniteGeometry,
    InvalidJunction,
    JunctionRegistryGeneration,
    InteriorApproachInvalid,
    ApproachSegmentMissing,
    ApproachSideInvalid,
    BoundaryStationInvalid,
    DuplicateJunctionPort,
    CutWithoutAfterPort,
    PortNodeMissing,
    MovementPortMissing,
    MovementApproachMissing,
    MovementNodeMissing,
    InvalidGraph,
};
enum class ManagedGraphLaneIssue : std::uint8_t {
    // Repaired: capabilityBits was 0 on a non-divider lane; derived from the
    // lane features/supports exactly as the junction ports do.
    DerivedCapabilities,
    // Skipped lanes (the rest of the segment is kept).
    NoCapabilities,
    MissingDefinitionIndex,
    TooFewSamples,
    InvalidWidth,
    InvalidSpeed,
    MissingLaneId,
    DuplicateLaneId,
};
enum class ManagedGraphEntranceIssue : std::uint8_t {
    SegmentAbsent,
    NoEligibleLane,
    LaneEndMissing,
    DirectionBlocked,
    // Informational: the lane end sample lay inside a junction cut, so the
    // entrance was attached to the nearest surviving node of the same lane.
    AttachedNearestNode,
    // A building's connector lies farther across its road end than an entrance
    // node may: no vehicle access is built, the entrance stays a pedestrian
    // destination. Work objects are exempt (ManagedBuildingEntrance::workObject).
    ConnectorFarFromLane,
};
struct ManagedGraphLaneIssueRecord {
    WorldSegmentId segmentId{};
    WorldLaneId laneId{};
    std::uint32_t definitionLaneIndex{NoGraphIndex};
    ManagedGraphLaneIssue issue{};
    ManagedFloat3 position;
    bool hasPosition{};
};
struct ManagedGraphEntranceIssueRecord {
    WorldSegmentId segmentId{};
    WorldEndpointId endpointId{};
    std::uint32_t connectorIndex{};
    ManagedGraphEntranceIssue issue{};
    ManagedFloat3 position;
};
enum class ManagedGraphJunctionStatus : std::uint8_t { Ok, Degraded, ReusedLastGood, DeadEndedByFailure };
enum class ManagedGraphRecordKind : std::uint8_t { Segment, Junction };
// Per-record outcome of one build (P2). A Segment issue dropped that road; a
// Junction issue degraded, reused or dead-ended that junction only.
struct ManagedGraphBuildIssue {
    ManagedGraphRecordKind kind{ManagedGraphRecordKind::Segment};
    ManagedGraphJunctionStatus status{ManagedGraphJunctionStatus::DeadEndedByFailure}; // Junction only
    ManagedGraphBuildFailure failure{ManagedGraphBuildFailure::None};
    WorldSegmentId segmentId{};
    std::uint32_t laneIndex{NoGraphIndex};
    ManagedJunctionId junctionId{};
    ManagedFloat3 position;
    bool hasPosition{};
};
// Last Ok/Degraded build of one junction. `graph` is private to managed_traffic_graph.cpp.
struct ManagedGraphLastGoodJunction {
    ManagedJunction record;
    std::uint64_t armSignature{};
    struct Graph;
    std::shared_ptr<const Graph> graph;
};
using ManagedGraphLastGoodPtr = std::shared_ptr<const ManagedGraphLastGoodJunction>;
struct ManagedGraphLastGoodStore { std::map<ManagedJunctionId, ManagedGraphLastGoodPtr> junctions; };
[[nodiscard]] const char* ManagedGraphJunctionStatusText(ManagedGraphJunctionStatus) noexcept; // ok|degraded|reused_last_good|dead_ended_by_failure
[[nodiscard]] std::uint64_t ManagedGraphArmSignature(const ManagedJunction&,
    std::span<const ManagedGraphSegmentView>) noexcept;
// The id BuildManagedTrafficGraph gives the lane node at (segment, lane, sample, after).
[[nodiscard]] ManagedGraphNodeId ManagedGraphLaneSampleNodeId(WorldSegmentId,
    std::uint32_t definitionLaneIndex, std::uint32_t sample, bool after) noexcept;
// Why ValidateManagedTrafficGraph rejected a graph (2026-10-10). `check` is a
// short stable static name (nullptr: nothing rejected); the other fields hold
// the identities available at that check. Node/edge kinds are meaningful only
// when nodeId/edgeId is set. other* names the second party: the first owner of
// a duplicate identity, or the record a failed reference resolved to. The
// building pointer is an identity token only. Diagnostics, never a decision.
struct ManagedGraphValidationIssue {
    const char* check{};
    std::uint32_t nodeIndex{NoGraphIndex}, edgeIndex{NoGraphIndex}, entranceIndex{NoGraphIndex};
    ManagedGraphNodeId nodeId{};
    ManagedGraphEdgeId edgeId{};
    ManagedGraphNodeKind nodeKind{};
    ManagedGraphEdgeKind edgeKind{};
    WorldSegmentId segmentId{};
    WorldLaneId laneId{};
    ManagedJunctionId managedJunctionId{};
    WorldEndpointId endpointId{};
    void* building{};
    std::uint32_t connectorIndex{NoGraphIndex};
    std::uint32_t otherIndex{NoGraphIndex};
    WorldSegmentId otherSegmentId{};
    ManagedJunctionId otherJunctionId{};
    void* otherBuilding{};
    std::uint32_t otherConnectorIndex{NoGraphIndex};
    ManagedFloat3 position;
    bool hasPosition{};
};
struct ManagedTrafficGraphBuildReport {
    ManagedGraphBuildFailure failure{ManagedGraphBuildFailure::None};
    WorldSegmentId segmentId{};
    std::uint32_t laneIndex{NoGraphIndex};
    ManagedJunctionId junctionId{};
    std::vector<ManagedGraphLaneIssueRecord> lanes;
    std::vector<ManagedGraphEntranceIssueRecord> entrances;
    // Junction ports whose lane is missing or skipped, and movements dropped
    // with them or because their lane has no matching travel edge.
    std::size_t skippedJunctionPorts{}, skippedMovements{};
    // Ports whose captured laneDirection differs from the current lane
    // direction. Movement edges always use the current lane direction.
    std::size_t portDirectionMismatches{};
    // Lanes whose two junction boundary ranges met or overlapped; the two
    // port nodes were joined by a short connector edge.
    std::size_t shortLinkConnectors{}, clampedBoundaryPairs{};
    // Unique, capped at 64.
    std::vector<ManagedJunctionId> directionMismatchJunctions, skippedMovementJunctions;
    // Appended 2026-10-10: InvalidGraph detail; segmentId/junctionId above are
    // copied from it.
    ManagedGraphValidationIssue validation;
    // Appended P2. issues: sorted by (kind, id), at most 256, the rest counted.
    std::vector<ManagedGraphBuildIssue> issues;
    std::size_t issuesSuppressed{};
    std::vector<std::pair<ManagedJunctionId, ManagedGraphJunctionStatus>> junctionStatus; // every input junction, by id
    std::vector<WorldSegmentId> droppedSegments;                                         // sorted
    std::vector<std::pair<ManagedJunctionId, ManagedGraphLastGoodPtr>> lastGood;          // Ok/Degraded, by id
    // Appended P10 (G4, OD-8), counters only: non-identity arcs under 0.5 m (identity:
    // <= 0.01 m), centreline steps going back > 1 cm along the arc's chord (UTurn edges
    // exempt), movement curves under 2 points, and UTurn JunctionMovement edges built.
    std::size_t shortArcs{}, backwardStations{}, degenerateMovements{}, uturnEdges{};
};
[[nodiscard]] const char* ManagedGraphBuildFailureText(ManagedGraphBuildFailure) noexcept;
[[nodiscard]] const char* ManagedGraphNodeKindText(ManagedGraphNodeKind) noexcept;
[[nodiscard]] const char* ManagedGraphEdgeKindText(ManagedGraphEdgeKind) noexcept;
[[nodiscard]] const char* ManagedGraphLaneIssueText(ManagedGraphLaneIssue) noexcept;
[[nodiscard]] const char* ManagedGraphEntranceIssueText(ManagedGraphEntranceIssue) noexcept;
// capabilityBits, or for a non-divider lane with none, the capabilities the
// junction ports derive from its features and supported categories.
[[nodiscard]] ManagedLaneCapability EffectiveManagedLaneCapabilities(const ManagedLane&) noexcept;

[[nodiscard]] bool BuildManagedTrafficGraph(
    std::span<const ManagedGraphSegmentView> segments,
    const ManagedJunctionNetwork& junctions,
    std::uint64_t revision,
    ManagedTrafficGraph& output,
    std::span<const ManagedBuildingEntrance> buildings = {},
    ManagedTrafficGraphBuildCache* cache = nullptr,
    ManagedTrafficGraphBuildStats* stats = nullptr,
    std::span<const ManagedGraphPassageInput> passages = {},
    ManagedTrafficGraphBuildReport* report = nullptr,
    const ManagedGraphLastGoodStore* lastGood = nullptr) noexcept;

[[nodiscard]] bool ValidateManagedTrafficGraph(
    const ManagedTrafficGraph& graph) noexcept;
// Same verdict; on rejection `issue` (optional) names the failed check and the
// records at hand. It is reset first and left empty on success.
[[nodiscard]] bool ValidateManagedTrafficGraph(
    const ManagedTrafficGraph& graph, ManagedGraphValidationIssue* issue) noexcept;

using ManagedTrafficGraphPtr = std::shared_ptr<const ManagedTrafficGraph>;

struct ManagedTrafficGraphSlot final {
    ManagedTrafficGraphSlot() noexcept;
    ~ManagedTrafficGraphSlot() noexcept;
    ManagedTrafficGraphSlot(const ManagedTrafficGraphSlot&) = delete;
    ManagedTrafficGraphSlot& operator=(const ManagedTrafficGraphSlot&) = delete;

    [[nodiscard]] bool Initialize() noexcept;
    [[nodiscard]] ManagedTrafficGraphPtr Snapshot() const noexcept;
    [[nodiscard]] bool Publish(ManagedTrafficGraphPtr graph) noexcept;
    void Clear() noexcept;

private:
    struct State;
    std::unique_ptr<State> state_;
};

}  // namespace wo_infrastructure::builder::segment_ownership
