#pragma once

#include "builder/network/managed_endpoint_tail.h"

#include <cstdint>
#include <map>
#include <memory>
#include <optional>
#include <span>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <utility>
#include <vector>

struct C3D_MATERIAL;

namespace wo_infrastructure::builder::segment_ownership {

using ManagedJunctionId = std::uint64_t;
using ManagedJunctionApproachId = std::uint64_t;
using ManagedJunctionMovementId = std::uint64_t;

inline constexpr ManagedJunctionId NoManagedJunction = 0;
inline constexpr ManagedJunctionApproachId NoManagedJunctionApproach = 0;

enum class ManagedJunctionApproachKind : std::uint8_t {
    SegmentEnd,
    InteriorBefore,
    InteriorAfter,
    Branch,
    // An actual segment end belonging to the road split to receive a branch.
    ReceivingRoadEnd,
};

// Derived from the intact road sample sequence. The fractional sample station
// is shared by its render cut and graph boundary; it is never persisted.
struct ManagedJunctionBoundary final {
    float sampleStation{};
    ManagedFloat3 position;
    ManagedFloat3 outwardTangent;
};

// A junction port is a physical lane endpoint. Its position is authoritative;
// there is deliberately no shared junction centre to which it is projected.
struct ManagedJunctionPort final {
    WorldLaneId laneId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedFloat3 worldPosition;
    ManagedFloat3 outwardGuide;
    float widthMeters{};
    ManagedEndpointPortKind kind{ManagedEndpointPortKind::Auxiliary};
    ManagedEndpointTravel travel{ManagedEndpointTravel::None};
    ManagedLaneDirection laneDirection{ManagedLaneDirection::None};
    ManagedLaneFeature laneFeatures{ManagedLaneFeature::None};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    std::vector<TrafficCategoryId> supports;
    std::vector<TrafficCategoryId> allowedLongitudinal;
    // Crossing policy is independent from longitudinal travel. It is retained
    // here so transverse graph edges can use the registry's actual policy.
    std::vector<TrafficCategoryId> crossing;
    std::vector<TrafficCategoryId> allowedCrossing;
    std::optional<ManagedJunctionBoundary> boundary;
    // Optional marking for this lane at this junction approach (arrows, stop
    // lines, etc.). Borrowed from the registry generation; nullptr means none.
    // Runtime material pointers are never serialized.
    C3D_MATERIAL* roadmarking{};
};

// A divider participates in the physical approach profile and rendering but
// never becomes a traversable graph port. Matching opposite dividers may
// continue across a junction; unmatched dividers terminate at the cutback.
struct ManagedJunctionDivider final {
    WorldLaneId laneId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedFloat3 worldPosition;
    ManagedFloat3 outwardGuide;
    float widthMeters{};
    ManagedLaneFeature laneFeatures{ManagedLaneFeature::Divider};
    std::vector<TrafficCategoryId> crossing;
    std::vector<TrafficCategoryId> allowedCrossing;
    std::optional<ManagedJunctionBoundary> boundary;
};

// One road piece of a lane-merge branch course beyond the branch's own road,
// reached across degree-two through nodes (CollectManagedLaneMergeChains).
// startMeters is the course arc length at the piece start. Runtime only.
struct ManagedLaneMergeChainPiece final {
    WorldSegmentId segmentId{};
    ManagedEndpointSide joiningSide{ManagedEndpointSide::External};
    float startMeters{};
    float lengthMeters{};
};

// Interior approaches refer to a stable managed sample interval and fraction.
// Before/after approaches may share the same physical station while retaining
// distinct identities and opposite outward tangents.
struct ManagedJunctionApproach final {
    ManagedJunctionApproachId id{NoManagedJunctionApproach};
    WorldSegmentId segmentId{};
    ManagedEndpointSide segmentSide{ManagedEndpointSide::External};
    ManagedJunctionApproachKind kind{ManagedJunctionApproachKind::SegmentEnd};
    ManagedInfrastructureIdentity definitionIdentity;
    std::uint32_t sampleInterval{NoNativeSampleIndex};
    // For a branch created from an interior lane sample, this identifies the
    // source lane socket consumed by the branch. It is deliberately separate
    // from the branch's own ports and remains NoLaneIndex for through and
    // ordinary segment-end approaches.
    std::uint32_t attachedSourceLaneIndex{NoLaneIndex};
    // Branch only: placement decided this side join is a lane merge/split
    // taper (lane_merge_policy.h). Persisted by the managed companion (v7+);
    // never re-derived from geometry. Travel direction is not part of it.
    bool laneMerge{};
    // Runtime only (BuildManagedJunctionBoundaries, lane_merge::
    // MeasureTaperContact): length along the branch, from the join, over
    // which the taper's pavement touches or overlaps the host. Not saved.
    float laneMergeOverlapMeters{};
    // Runtime only: the same contact end along the host from the join; the
    // along-host range where the two lanes run side by side (dashed line);
    // and whether the branch never leaves the host footprint.
    float laneMergeHostOverlapMeters{};
    float laneMergeDashBeginMeters{};
    float laneMergeDashEndMeters{};
    bool laneMergeReachesEnd{};
    // Runtime only: the physical host frame the contact was measured in (host
    // centreline point at the join, horizontal unit lateral toward the branch
    // side) and the host pavement / driving edges on that side, in metres from
    // that point. The branch's native bridge pieces are judged against it.
    // Assigned whenever the frame resolves, also when the contact is zero
    // (merge-arrow clear point, merge_arrows M2).
    ManagedFloat3 laneMergeHostCentre;
    ManagedFloat3 laneMergeTowardBranch;
    float laneMergeHostPavementEdgeMeters{};
    float laneMergeHostDrivingEdgeMeters{};
    // Runtime only (Branch): along the host from the join to where the
    // branch's outer pavement edge passes the host pavement edge
    // (lane_merge::TaperContact::railingBeginMeters). Not saved.
    float laneMergeRailingBeginMeters{};
    // Runtime only (Branch): the course pieces beyond the branch road that the
    // contact was measured over (in contact, or all when reachesEnd). Not saved.
    std::vector<ManagedLaneMergeChainPiece> laneMergeChain;
    float intervalFraction{};
    ManagedFloat3 physicalOrigin;
    ManagedFloat3 outwardTangent;
    // Runtime only (InteriorBefore/InteriorAfter): the host's native
    // centreline sample at the station (content.centerline[sampleInterval]).
    // Derived; never saved and never a paint or routing key.
    ManagedFloat3 interiorAnchor{};
    bool hasInteriorAnchor{};
    std::vector<ManagedJunctionPort> ports;
    std::vector<ManagedJunctionDivider> dividers;
};

struct ManagedJunctionPortRef final {
    ManagedJunctionApproachId approachId{NoManagedJunctionApproach};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
};

struct ManagedJunctionMovement final {
    ManagedJunctionMovementId id{};
    ManagedJunctionPortRef from;
    ManagedJunctionPortRef to;
    ManagedEndpointMovement movement{ManagedEndpointMovement::Continue};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    std::vector<TrafficCategoryId> supportedCategories;
    std::vector<TrafficCategoryId> allowedCategories;
    // Deterministic physical curve through the junction.  End points are the
    // lane-port positions; intermediate points preserve both approach
    // tangents.  The graph and geometry builder consume the same curve.
    std::vector<ManagedFloat3> centerline;
    // JUNCTION_ROUND.md C0.2 (J7, M3): an OD-21 lane drop (a derived Merge, junction_derivation.cpp:921-944): the
    // leftover lane merges into its neighbour. It yields: at a seam in the simulation (C4.3), elsewhere in the
    // controller (C4.4). Paint treats its lane as ending (C8).
    bool laneDrop{};
};

struct ManagedJunctionTerminal final {
    ManagedJunctionPortRef port;
    ManagedLaneCapability capability{ManagedLaneCapability::None};
};

// A road end that meets this junction but could not be built as an approach
// (no traversable port, no usable tangent). It stays a dead end for routing
// and is never serialized. `reason` is a static string.
struct ManagedJunctionRejectedArm final {
    WorldSegmentId segmentId{};
    ManagedEndpointSide side{ManagedEndpointSide::External};
    const char* reason{};
};

struct ManagedJunction final {
    ManagedJunctionId id{NoManagedJunction};
    // Owned by the Infrastructure runtime network, independently of native
    // endpoint allocation, retirement, and save-local endpoint identities.
    // Present only while native incidence remains the compatibility carrier.
    // Geometry and lane semantics never use this endpoint's centre position.
    WorldEndpointId compatibilityEndpointId{};
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    std::vector<ManagedJunctionApproach> approaches;
    // Authoritative physical lane correspondences selected during placement.
    // These use stable segment/side/lane references and are consulted before
    // derived maximum-overlap pairings are generated.
    std::vector<ManagedJunctionLanePair> bindings;
    std::vector<ManagedJunctionMovement> movements;
    // Movement IDs are runtime handles (grants, restrictions, graph arcs). A
    // rebuild keeps the ID of a movement with the same port pair; new ones are
    // allocated here, above every ID this junction has used. Not persisted:
    // movements are rebuilt on load and 0 derives max(id)+1.
    ManagedJunctionMovementId nextMovementId{};
    // Ports with no compatible movement anywhere in the completed junction.
    // Rendering may cap these; a lane merely unmatched with its opposite road
    // is absent here when it has a valid crossing turn.
    std::vector<ManagedJunctionTerminal> terminalPorts;
    // Persistent policy; phase clocks/occupancy belong to the live controller.
    traffic::JunctionControls controls;
    // Runtime quarantine; reconstructed on load, never serialized.
    bool runtimeUnavailable{};
    // Runtime only: arms left out of this junction (see above).
    std::vector<ManagedJunctionRejectedArm> rejectedArms;
    // Runtime only: movements are the physical fallback set (no signal
    // control) because the regular derivation failed. Still routable.
    bool runtimeDegraded{};
    // P10 (G6): the derived control cluster (DerivedJunction::cluster); 0 = none. Runtime only,
    // never persisted, kept by every rebuild. The junction controller's conflict domain.
    std::uint64_t controlCluster{};
    // SEAM_ROUND D5: derived class Through or ThroughPartition (a lane-count seam). Runtime only, never
    // persisted; makes IsManagedRoadTransition true for road-end approaches even when one is unbound.
    bool seam{};
};

struct ManagedJunctionNetwork final {
    std::uint64_t revision{};
    std::uint64_t registryGeneration{};
    std::vector<ManagedJunction> junctions;
};

// Approach kinds that occupy a road END (SegmentEnd, Branch, ReceivingRoadEnd).
// InteriorBefore/InteriorAfter sit at an interior station and share their
// (segment, side) with nothing at the road end.
[[nodiscard]] bool IsManagedJunctionEndKind(ManagedJunctionApproachKind kind) noexcept;

[[nodiscard]] bool IsManagedJunctionMergeJoinProtected(const ManagedJunctionNetwork& network,
    WorldSegmentId first, ManagedEndpointSide firstSide,
    WorldSegmentId second, ManagedEndpointSide secondSide) noexcept;

// After approach/lane removal, retain controls for surviving references and
// remove orphan phase-group memberships while preserving phase durations.
// Preparation is transactional; changed reflects a controls revision change.
[[nodiscard]] bool ReconcileManagedJunctionControls(
    ManagedJunction& junction, bool& changed) noexcept;

using ManagedJunctionNetworkPtr = std::shared_ptr<const ManagedJunctionNetwork>;

[[nodiscard]] const ManagedJunctionApproach* ManagedJunctionReceivingRoad(
    const ManagedJunction& junction) noexcept;
// Physical centre of an approach's cross-section: the midpoint of its outer
// port edges across the outward tangent. physicalOrigin is not a centre for a
// road end without an explicit origin (it is the first usable port's
// position), so side/lateral decisions must use this instead.
[[nodiscard]] ManagedFloat3 ManagedJunctionApproachCentre(
    const ManagedJunctionApproach& approach) noexcept;
// A side branch stored as a lane merge/split at placement (approach.laneMerge)
// that has a host road end to pair with: it connects only with the adjacent
// same-direction host lane. Never derived from the current geometry.
[[nodiscard]] bool IsManagedParallelBranch(const ManagedJunction& junction,
    const ManagedJunctionApproach& approach) noexcept;
// Every vehicle branch of the junction is a stored lane merge/split: rendered
// as a taper (no paving, stop line, crossings or receiving mouth) and never
// offered to the priority editor.
[[nodiscard]] bool IsManagedLaneMergeJunction(const ManagedJunction& junction) noexcept;
// The movement leaves a lane-merge branch (it yields to host traffic).
[[nodiscard]] bool IsManagedLaneMergeMovement(const ManagedJunction& junction,
    ManagedJunctionMovementId movement) noexcept;

// ---- Lane-merge chains across through nodes (bridge_B section 0) ----
// A lane-merge contact may run past the merge's own roads: the host and the
// branch can be cut into pieces joined by degree-two through nodes. The walk
// is content-free (topology and approach tangents only).
// The hop, length and kink limits are builder constants: ROAD_MERGE_CHAIN_HOST_MAX_HOPS, _BRANCH_MAX_HOPS,
// _BRANCH_MAX_LENGTH and _MAX_KINK (builder_constants.ini).
enum class ManagedLaneMergeChainSide : std::uint8_t { Host, Branch };
struct ManagedLaneMergeChainStep final {
    ManagedJunctionId mergeId{};
    ManagedJunctionApproachId branchApproachId{}, startApproachId{};
    ManagedLaneMergeChainSide side{};
    WorldSegmentId segmentId{};
    // The side of segmentId at which the chain enters it (the through node).
    ManagedEndpointSide entrySide{ManagedEndpointSide::External};
    std::uint8_t hop{};
    // Through nodes crossed from the merge up to and including this step.
    std::vector<ManagedJunctionId> path;
};
// segment -> indices of the junctions with an approach on it.
using ManagedJunctionIncidence = std::unordered_map<WorldSegmentId, std::vector<std::size_t>>;
[[nodiscard]] ManagedJunctionIncidence BuildManagedJunctionIncidence(
    const ManagedJunctionNetwork& network);
// The continuation of (segment, side) through `junction` when it is a through
// node: Host rule = exactly two non-Branch arms (branches allowed); Branch
// rule (K12) = exactly two approaches in total, no Branch arm. Both arms are
// SegmentEnd/ReceivingRoadEnd at side A or B on different roads and the node
// has no rejected arms. `geometric` also requires an available node and a
// kink of at most ROAD_MERGE_CHAIN_MAX_KINK degrees. nullptr when not a through node.
[[nodiscard]] const ManagedJunctionApproach* ManagedThroughNodeContinuation(
    const ManagedJunction& junction, WorldSegmentId segment, ManagedEndpointSide side,
    bool geometric, ManagedLaneMergeChainSide chainSide = ManagedLaneMergeChainSide::Host) noexcept;
// Clears `steps` and emits the host and branch steps of a lane-merge
// junction in walk order. Topology mode (geometric=false) is a superset of
// geometric mode: selection and invalidation use topology, measurement and
// cut emission geometric. Returns false when `merge` is not a lane merge.
bool CollectManagedLaneMergeChains(const ManagedJunctionNetwork& network,
    const ManagedJunction& merge, bool geometric, std::vector<ManagedLaneMergeChainStep>& steps,
    const ManagedJunctionIncidence* incident = nullptr) noexcept;
// PrepareLocalBundle re-cut rule (bridge_B section 5), topology mode: a lane
// merge is touched when it is affected, when one of its approach roads or
// step roads changed, or when a through node on its path is affected; every
// step road of a touched merge joins cutRoads.
void AppendManagedLaneMergeChainRecuts(const ManagedJunctionNetwork& network,
    const std::unordered_set<ManagedJunctionId>& affected,
    const std::unordered_set<WorldSegmentId>& changedRoads,
    std::unordered_set<WorldSegmentId>& cutRoads);
// Re-measure trigger (bridge_B section 7(a)): a lane merge of `walked` (the
// next or the prior network) with a Branch topology step on a changed road is
// marked affected when it exists in `next`.
void AppendManagedLaneMergeRemeasure(const ManagedJunctionNetwork& walked,
    const ManagedJunctionNetwork& next, const std::unordered_set<WorldSegmentId>& changedRoads,
    std::unordered_set<ManagedJunctionId>& affected);
// Half of the driving-width mouth (ROAD_JUNCTION_MOUTH_WIDTH_FACTOR x width), projected onto the receiving road and
// capped at ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR x that width so near-parallel branches cannot open huge mouths. 0 when
// a key is missing.
[[nodiscard]] float ManagedJunctionOpeningHalfWidth(const ManagedJunctionApproach& branch,
    const ManagedJunctionApproach& receiving) noexcept;
[[nodiscard]] bool IsManagedJunctionDividerOpen(const ManagedJunction& junction,
    const ManagedJunctionApproach& receiving, const ManagedJunctionDivider& divider) noexcept;
// Interval along receiving.outwardTangent, relative to divider.worldPosition.
[[nodiscard]] std::optional<std::pair<float,float>> ManagedJunctionDividerOpening(
    const ManagedJunction& junction, const ManagedJunctionApproach& receiving,
    const ManagedJunctionDivider& divider) noexcept;

[[nodiscard]] bool ValidateManagedJunction(
    const ManagedJunction& junction) noexcept;

// Replaces derived physical movements with deterministic, monotonic compatible
// turns. Current traffic direction is applied only when directed graph edges
// are published. Every approach pair is considered; U-turns are never emitted.
[[nodiscard]] bool BuildManagedJunctionMovements(
    ManagedJunction& junction) noexcept;

// Returns the lane boundary at which longitudinal segment travel hands off to
// junction movement geometry. Published networks use a derived station on the
// full road path. Standalone physical fixtures may use the adjacent guide.
[[nodiscard]] ManagedFloat3 ManagedJunctionBoundaryPosition(
    const ManagedJunctionPort& port) noexcept;

[[nodiscard]] std::vector<ManagedFloat3> BuildManagedJunctionCurve(
    const ManagedJunctionPort& from, const ManagedJunctionPort& to);

// JUNCTION_ROUND.md C0.2: Classify's straight sub-label (managed_junction.cpp Classify), exported for the adapter.
// Merge when `source` has more ports sharing `capabilities` than `destination`, Diverge when fewer, else Continue.
[[nodiscard]] ManagedEndpointMovement ManagedJunctionStraightLabel(const ManagedJunctionApproach& source,
    const ManagedJunctionApproach& destination, ManagedLaneCapability capabilities) noexcept;

[[nodiscard]] bool IsManagedJunctionInteriorLaneOccupied(
    const ManagedJunctionNetwork& network, WorldSegmentId segmentId,
    std::uint32_t sampleInterval,
    std::uint32_t definitionLaneIndex) noexcept;

[[nodiscard]] bool IsManagedJunctionSegmentEndConnected(
    const ManagedJunctionNetwork& network, WorldSegmentId segmentId,
    ManagedEndpointSide side) noexcept;

// Same-profile endpoint extensions and receiving splits without a branch are
// lane continuations. They retain connector storage for graph/save identities,
// but are not intersections and need no crossings, paint or surface cutbacks.
[[nodiscard]] bool IsManagedRoadContinuation(
    const ManagedJunction& junction) noexcept;
// A degree-two endpoint connection may change road type/width. Multiple facing
// terminal roads may also partition one profile through explicit, nonoverlapping
// physical lane bindings. Both retain road surfaces without an intersection;
// the multi-terminal case generates only its recorded lane correspondences.
[[nodiscard]] bool IsManagedRoadTransition(
    const ManagedJunction& junction) noexcept;
// P10 (OD-8): a DeadEnd turnaround: exactly one approach, of kind SegmentEnd. Its movements
// are the derived UTurns; it has no boundary, cut, surface or paint.
[[nodiscard]] bool IsManagedTurnaroundJunction(const ManagedJunction& junction) noexcept;
// Why a >2-approach endpoint is (not) a terminal profile partition. Callers may
// log a rejection; a rejected end is built as a full paved intersection.
enum class ManagedEndpointPartitionReason : std::uint8_t {
    Partition,
    TooFewApproaches,
    NoCompatibilityEndpoint,
    NoBindings,
    InvalidProfile,
    NotSegmentEnd,
    DuplicateApproach,
    UnboundApproach,
    UnresolvedBinding,
    DuplicateBinding,
};
[[nodiscard]] ManagedEndpointPartitionReason ManagedEndpointPartitionStatus(
    const ManagedJunction& junction) noexcept;
[[nodiscard]] const char* ManagedEndpointPartitionReasonName(
    ManagedEndpointPartitionReason reason) noexcept;
[[nodiscard]] bool IsManagedRoadConnection(
    const ManagedJunction& junction) noexcept;

// Native footpath branches retain native paving/construction. These junctions
// own connectivity only; neither receiving road is cropped for a vehicle mouth.
[[nodiscard]] bool IsManagedPedestrianBranch(const ManagedJunctionApproach& approach) noexcept;
[[nodiscard]] bool IsManagedPedestrianSegmentEnd(const ManagedJunctionApproach& approach) noexcept;
[[nodiscard]] bool IsManagedPedestrianSideJunction(const ManagedJunction& junction) noexcept;

// Compatibility name used by surface/marking consumers.
[[nodiscard]] bool IsManagedReceivingRoadContinuation(
    const ManagedJunction& junction) noexcept;

struct ManagedJunctionPolicySegment final {
    WorldSegmentId id{};
    ManagedSegmentContentPtr content;
};

// Derive lane boundaries from the intact sample paths, limiting neighboring
// cuts to their own half of the available road. Rebuilds movement curves using
// those boundaries. Invalid input leaves the caller's network unchanged.
// laneMergeCourses: geometric Branch steps (CollectManagedLaneMergeChains)
// whose road content is in `segments`; a lane-merge branch course is extended
// over them before its contact is measured. A missing piece truncates the
// course, as without courses.
[[nodiscard]] bool BuildManagedJunctionBoundaries(
    ManagedJunctionNetwork& network,
    std::span<const ManagedJunctionPolicySegment> segments,
    std::span<const ManagedJunctionId> selected = {},
    std::span<const ManagedLaneMergeChainStep> laneMergeCourses = {}) noexcept;

// Refreshes mutable direction and access policy from current lane state while
// retaining exact approach positions, identities, bindings, and geometry.
[[nodiscard]] bool RefreshManagedJunctionPolicies(
    ManagedJunctionNetwork& network,
    std::span<const ManagedJunctionPolicySegment> segments,
    bool& changed) noexcept;

struct ManagedJunctionNetworkSlot final {
    ManagedJunctionNetworkSlot() noexcept;
    ~ManagedJunctionNetworkSlot() noexcept;
    ManagedJunctionNetworkSlot(const ManagedJunctionNetworkSlot&) = delete;
    ManagedJunctionNetworkSlot& operator=(
        const ManagedJunctionNetworkSlot&) = delete;

    [[nodiscard]] bool Initialize() noexcept;
    [[nodiscard]] ManagedJunctionNetworkPtr Snapshot() const noexcept;
    [[nodiscard]] bool Publish(ManagedJunctionNetworkPtr network) noexcept;
    void Clear() noexcept;

private:
    struct State;
    std::unique_ptr<State> state_;
};

// Value-only: one SegmentEnd arm from an end point attachment.
[[nodiscard]] bool BuildManagedEndpointApproach(const ManagedEndpointAttachment& attachment,
    ManagedJunctionApproachId id, ManagedJunctionApproach& output);

// ---- Graph-integrity helpers ("degrade, never drop"). ----

// Same as BuildManagedEndpointApproach; returns nullptr on success or a static
// reason. A coincident adjacent guide falls back to another port's guide or to
// the attachment's approach frame instead of rejecting the arm.
[[nodiscard]] const char* BuildManagedEndpointApproachReason(
    const ManagedEndpointAttachment& attachment, ManagedJunctionApproachId id,
    ManagedJunctionApproach& output);

// Replaces port guide points that coincide with their lane end (<= 1 cm) by
// walking the current lane centreline inward until it is more than 1 cm away.
// Returns the number of repaired guides. Value-only; no native access.
std::size_t RepairManagedEndpointGuides(ManagedEndpointContent& endpoint,
    std::span<const ManagedJunctionPolicySegment> segments) noexcept;

// Physical fallback: drops invalid ports, approaches without ports (recorded
// as rejected arms) and unresolved bindings, keeps valid pedestrian/crossing
// movements, and joins every arriving vehicle port to the nearest compatible
// departing port of every other approach (nearest physical port when no
// directed pair exists). Clears signal control. Sets runtimeDegraded.
[[nodiscard]] bool BuildManagedJunctionDegradedMovements(ManagedJunction& junction) noexcept;

// Default (unsignalled, no priority) controls with a new controls revision.
void ResetManagedJunctionControls(ManagedJunction& junction) noexcept;

enum class ManagedJunctionRefreshFailure : std::uint8_t {
    None, MissingContent, LaneMissing, DividerChanged, CapabilityChanged, MovementRebuild,
};
[[nodiscard]] const char* ManagedJunctionRefreshFailureName(ManagedJunctionRefreshFailure) noexcept;
// RefreshManagedJunctionPolicies with a reason; failedJunction names the
// junction that stopped the refresh.
[[nodiscard]] bool RefreshManagedJunctionPoliciesReported(ManagedJunctionNetwork& network,
    std::span<const ManagedJunctionPolicySegment> segments, bool& changed,
    ManagedJunctionRefreshFailure& failure, ManagedJunctionId* failedJunction = nullptr) noexcept;

// Re-derives every approach's ports/dividers/tangent from current segment
// content (lane set or type changed, or a port-less load placeholder), keeping
// approach ids, kinds, attachedSourceLaneIndex, physical origin, markings and
// still-valid bindings and controls (invalid controls reset to defaults).
// Movements are rebuilt, falling back to the degraded set. Fails unchanged
// when an approach's content is missing or yields no port.
[[nodiscard]] bool RebuildManagedJunctionFromContent(ManagedJunction& junction,
    std::span<const ManagedJunctionPolicySegment> segments) noexcept;

// Revision-local normalization: removes the approaches on `missing` roads
// together with their movements, terminals, bindings and controls, keeping
// every other arm and movement identity. Marks the junction unavailable only
// when fewer than two approaches remain. Returns the number removed.
std::size_t DropManagedJunctionApproaches(ManagedJunction& junction,
    std::span<const WorldSegmentId> missing) noexcept;

// ---- Interior (no-split) lane-merge junctions (no_split WP-A) ----
// A lane-merge ramp joins an unsplit host at an interior station: an
// InteriorBefore/InteriorAfter pair at host sample m plus the Branch.

// Builds an interior arm of `segment` at managed sample m (0 < m < size-1,
// native-indexed): Before -> side B, tangent toward m-1; After -> side A,
// tangent toward m+1; physicalOrigin = lanes.front().centerline[m];
// interiorAnchor = content.centerline[m]. Ports and dividers come from the
// lanes at m. Value-only; false leaves `out` unspecified.
[[nodiscard]] bool BuildManagedInteriorApproach(const ManagedSegmentContent& content,
    WorldSegmentId segment, ManagedJunctionApproachKind kind, std::uint32_t managedSample,
    ManagedJunctionApproachId id, ManagedJunctionApproach& out);

// Any available junction with an interior arm on the segment.
[[nodiscard]] bool IsManagedJunctionSegmentInteriorConnected(const ManagedJunctionNetwork& network,
    WorldSegmentId segment) noexcept;
// Interior kind, fraction 0, 0 < m < size-1, native-indexed, anchored, and the
// content sample at m within 0.01 m XZ and under 1 m Y of interiorAnchor.
[[nodiscard]] bool ValidManagedInteriorAnchor(const ManagedSegmentContent& content,
    const ManagedJunctionApproach& approach) noexcept;

}  // namespace wo_infrastructure::builder::segment_ownership
