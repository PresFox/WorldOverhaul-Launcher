#pragma once

#include "builder/core/registry.h"
#include "builder/tools/lane_merge_contact_zone.h"

#include <cstddef>
#include <cstdint>
#include <optional>
#include <memory>
#include <map>
#include <set>
#include <string>
#include <tuple>
#include <vector>

namespace wo_infrastructure::registry { struct LinearInfrastructureLayout; }
namespace wo_infrastructure::builder::segment_ownership { struct ManagedJunction; }

namespace wo_infrastructure::builder::lane_attachment {

enum class ToolFamily : std::uint8_t {
    Road,
    Footpath,
};

enum class AttachmentOperation : std::uint8_t {
    Native,
    // A separate native footpath end; roadside connectivity is managed.
    ManagedPedestrianSide,
};

struct NativeTargetState final {
    std::uintptr_t genericA{};
    std::uintptr_t genericB{};
    std::uintptr_t building{};
    std::uintptr_t footpathEndpoint{};
};

[[nodiscard]] bool HasNativePriorityTarget(ToolFamily tool,
    const NativeTargetState& targets) noexcept;

// Split junctions use lane sample targets, not the native shared centre.
[[nodiscard]] bool IsLaneStationJunction(
    const segment_ownership::ManagedEndpointContent& endpoint) noexcept;

struct Candidate final {
    AttachmentOperation operation{AttachmentOperation::Native};
    std::uint64_t receivingJunctionId{};
    std::uint64_t receivingJunctionRevision{};
    std::uint32_t receivingLaneIndex{segment_ownership::NoLaneIndex};
    segment_ownership::WorldEndpointId preservedRoadEndpointId{};
    segment_ownership::WorldEndpointId preservedFootpathEndpointId{};
    std::uint64_t preservedRoadEndpointRevision{};
    std::uint64_t preservedFootpathEndpointRevision{};
    bool endpointAlignment{};
    void* sourceController{};
    segment_ownership::NativeEndpointCompat* parentEndpoint{};
    segment_ownership::WorldEndpointId parentEndpointId{};
    std::uint64_t endpointRevision{};
    std::wstring selectedDefinition;
    std::vector<std::uint32_t> existingGroup;
    std::vector<std::uint32_t> selectedGroup;
    segment_ownership::ManagedFloat3 alignmentGuide;
    ToolFamily toolFamily{ToolFamily::Road};
    segment_ownership::NativeSegmentCompat* segment{};
    segment_ownership::WorldSegmentId segmentId{};
    segment_ownership::WorldLaneId laneId{};
    segment_ownership::WorldLanePortId portId{
        segment_ownership::NoLanePort};
    segment_ownership::ManagedLaneEndpointPtr laneEndpoint;
    segment_ownership::ManagedEndpointSide endpointSide{
        segment_ownership::ManagedEndpointSide::External};
    std::uint32_t definitionLaneIndex{};
    std::size_t sampleInterval{};
    std::size_t nativeSampleIndex{};
    std::uint32_t nativeSide{};
    std::uint64_t registryGeneration{};
    std::uint64_t contentRevision{};
    std::uint64_t directionJunctionRevision{};
    float intervalFraction{};
    float distanceMeters{};
    segment_ownership::ManagedFloat3 centerlineAnchor;
    segment_ownership::ManagedFloat3 lanePosition;
    // The selected road is seen from A before the first click, from B while
    // choosing its finish. Keep this frame with the advertised socket.
    segment_ownership::ManagedEndpointSide selectedEndpointSide{
        segment_ownership::ManagedEndpointSide::A};
    bool bridgeMerge{};
    std::int8_t bridgeEdge{};
};

// A managed side join: an interior Road socket, or an existing lane endpoint
// joined by a Road or a managed pedestrian side.
[[nodiscard]] inline bool IsManagedSideJoin(const Candidate& candidate) noexcept {
    return !candidate.endpointAlignment &&
        ((candidate.endpointSide == segment_ownership::ManagedEndpointSide::External &&
          candidate.toolFamily == ToolFamily::Road) ||
         (candidate.laneEndpoint && (candidate.toolFamily == ToolFamily::Road ||
          candidate.operation == AttachmentOperation::ManagedPedestrianSide)));
}

// The road side joins a lane merge/split decision can apply to.
[[nodiscard]] inline bool IsManagedRoadSideJoin(const Candidate& candidate) noexcept {
    return IsManagedSideJoin(candidate) && candidate.toolFamily == ToolFamily::Road &&
        candidate.operation != AttachmentOperation::ManagedPedestrianSide;
}

// Use the fixed drag origin and the target's local axis, not the hover position:
// crossing the centre with the cursor must not expose sockets on the far side.
[[nodiscard]] int OutsideApproachSide(
    const segment_ownership::ManagedSegmentContent& content, std::size_t sample,
    const segment_ownership::ManagedFloat3& origin) noexcept;
// Endpoint profile alignments are exempt from this side-socket rule. Their
// identity, lane availability and frame must still pass socket validation;
// native preview remains responsible for the actual curve and collisions.
[[nodiscard]] bool AllowsApproach(const Candidate& candidate,
    const segment_ownership::ManagedSegmentContent& content,
    const segment_ownership::ManagedFloat3& origin) noexcept;
// Physical endpoint proximity measurement; not an attachment eligibility gate.
[[nodiscard]] bool NearRoadEnd(const segment_ownership::ManagedSegmentContent& content,
    std::size_t sample, float clearanceMeters = 5.0f) noexcept;
// Occupancy controls side attachments. The availability index separately
// admits open receiving-road and native T-junction boundary sockets.
[[nodiscard]] bool AllowsSideSocket(const Candidate& candidate,
    const segment_ownership::ManagedSegmentContent& content,
    bool receivingRoadEnd, bool occupied) noexcept;

// Ordinary native T junctions have no authored Branch/ReceivingRoadEnd tags.
// Resolve only their physical through-road sockets opposite the third arm.
[[nodiscard]] std::vector<segment_ownership::ManagedJunctionLaneRef>
OpenNativeTJunctionSockets(const segment_ownership::ManagedJunction& junction) noexcept;

// Only the opposite roadside of a proven two-arm road hub is admitted. The
// native +D0 pair describes the first arm, not occupancy of every lane socket.
[[nodiscard]] std::vector<segment_ownership::ManagedJunctionLaneRef>
ManagedPedestrianSideSockets(const segment_ownership::ManagedJunction& junction,
    const segment_ownership::ManagedEndpointContent& firstFootpath) noexcept;

// Build once from the query's immutable junction snapshot. Generation and
// native endpoint validity remain the caller's existing responsibility.
class SideSocketAvailabilityIndex final {
    using End = std::pair<segment_ownership::WorldSegmentId,
        segment_ownership::ManagedEndpointSide>;
    std::set<End> branchEnds_;
    // Native junction incidence (segment end, branch end or receiving road
    // end). Keeps a connected terminal closed now that distance no longer does.
    std::set<End> connectedEnds_;
    std::map<End,std::set<std::uint32_t>> receivingLanes_;
    std::map<End,std::set<std::uint32_t>> nativeOpenLanes_;
    std::map<End,std::set<std::uint32_t>> pedestrianOpenLanes_;
    std::set<std::tuple<segment_ownership::WorldSegmentId,std::uint32_t,
        std::uint32_t>> occupied_;
    // Host contact areas of available lane merges/splits; no new socket there.
    std::vector<lane_merge_zone::ContactZone> contactZones_;
public:
    void IncludeJunction(const segment_ownership::ManagedJunction& junction);
    void IncludePedestrianSockets(
        const std::vector<segment_ownership::ManagedJunctionLaneRef>& sockets);
    [[nodiscard]] bool Allows(const Candidate& candidate,
        const segment_ownership::ManagedSegmentContent& content) const noexcept;
};

// Select the physical strip under the dot, including non-driving strips so a
// divider/sidewalk cannot silently select an adjacent vehicle lane.
[[nodiscard]] std::uint32_t FindLaneUnderPoint(
    const segment_ownership::ManagedSegmentContent& content,
    const segment_ownership::ManagedFloat3& point) noexcept;

// Ordered physical strips in the outward preview frame. Sidewalks are omitted.
struct AlignmentStrip final {
    bool divider{};
    std::uint32_t definitionIndex{};
    float center{};
    float width{};
    segment_ownership::ManagedEndpointTravel travel{segment_ownership::ManagedEndpointTravel::None};
    bool supportsTrams{};
    bool supportsTrolleybuses{};
};
struct LaneAlignment final {
    std::vector<std::uint32_t> existingGroup;
    std::vector<std::uint32_t> selectedGroup;
    float originOffset{};
};
[[nodiscard]] std::vector<AlignmentStrip> BuildAlignmentStrips(
    const wo_infrastructure::registry::LinearInfrastructureLayout& layout,
    segment_ownership::ManagedEndpointSide selectedSide = segment_ownership::ManagedEndpointSide::A);
// Same-definition extensions must match the full physical vehicle profile,
// and transit equipment. Travel conflicts do not block physical attachment;
// the graph enforces the lanes' directions. Other road-type joins may merge or
// diverge through partial groups, as before.
[[nodiscard]] std::vector<LaneAlignment> FindEndpointAlignments(
    const std::vector<AlignmentStrip>& existing,
    const std::vector<AlignmentStrip>& selected,
    const std::vector<std::uint32_t>& unavailableExisting = {},
    bool requireSameProfile = false);
[[nodiscard]] bool IsJunctionLaneGroupAvailable(
    const segment_ownership::ManagedEndpointContent& junction,
    segment_ownership::WorldSegmentId segment,
    segment_ownership::ManagedEndpointSide side,
    const std::vector<std::uint32_t>& group) noexcept;
// Shared query policy: a known lane binding occupies its lanes, not the whole
// road end. Unknown managed connections and interior stations remain closed.
[[nodiscard]] std::vector<LaneAlignment> FindAvailableEndpointAlignments(
    const segment_ownership::ManagedEndpointContent& endpoint,
    segment_ownership::WorldSegmentId segment,
    segment_ownership::ManagedEndpointSide side,
    const std::vector<AlignmentStrip>& existing,
    const std::vector<AlignmentStrip>& selected,
    bool managedConnected, bool requireSameProfile = false);
[[nodiscard]] bool IsCurrentEndpointAlignment(const Candidate& candidate,
    std::wstring_view selectedDefinition, std::uint64_t registryGeneration,
    const segment_ownership::ManagedSegmentSnapshot& segment,
    const segment_ownership::ManagedEndpointSnapshot& endpoint) noexcept;
[[nodiscard]] bool EndpointReservationsOverlap(const Candidate& start,
    const Candidate& finish) noexcept;

enum class PlacementAnchorKind : std::uint8_t {
    PersistentEndpoint,
    ManagedSideSocket,
    NewPosition,
    Rejected,
};

// A managed side socket is deliberately not a native endpoint: it stays
// transient until a junction is published for it.
struct ResolvedPlacementAnchor final {
    PlacementAnchorKind kind{PlacementAnchorKind::NewPosition};
    segment_ownership::NativeEndpointCompat* persistentEndpoint{};
    std::optional<Candidate> managedSocket;
};

// A selected socket is either admitted with its connection identity or rejected;
// invalid selection is distinct from a click with no managed target.
[[nodiscard]] ResolvedPlacementAnchor ResolveManagedPlacementStart(
    const Candidate& candidate, bool current, std::wstring_view selectedDefinition);

// Immutable sample locations captured with a live-network publication revision.
// Consumers must rebuild after that revision changes before borrowing natives.
class NearbyCandidateIndex final {
    struct Data;
    std::shared_ptr<const Data> data_;
    friend bool BuildNearbyCandidateIndex(const std::vector<segment_ownership::ManagedSegmentSnapshot>&,
        ToolFamily, NearbyCandidateIndex&, bool) noexcept;
    friend std::vector<Candidate> CollectNearby(const segment_ownership::ManagedFloat3&,
        const NearbyCandidateIndex&, float, const segment_ownership::ManagedFloat3*,
        const segment_ownership::ManagedFloat3*) noexcept;
};
[[nodiscard]] bool BuildNearbyCandidateIndex(
    const std::vector<segment_ownership::ManagedSegmentSnapshot>& segments,
    ToolFamily tool, NearbyCandidateIndex& output, bool bridgeEdges = false) noexcept;
[[nodiscard]] std::vector<Candidate> CollectNearby(
    const segment_ownership::ManagedFloat3& cursor, const NearbyCandidateIndex& index,
    float maximumDistanceMeters,
    const segment_ownership::ManagedFloat3* viewDirection = nullptr,
    const segment_ownership::ManagedFloat3* approachOrigin = nullptr) noexcept;

// Interior samples have no laneEndpoint/portId; their native sample mapping
// survives selection without inventing persistent junction objects.
[[nodiscard]] std::vector<Candidate> CollectNearby(
    const segment_ownership::ManagedFloat3& cursor,
    ToolFamily tool,
    const std::vector<segment_ownership::ManagedSegmentSnapshot>& segments,
    float maximumDistanceMeters) noexcept;

[[nodiscard]] std::optional<Candidate> SelectNearest(
    const segment_ownership::ManagedFloat3& cursor,
    ToolFamily tool,
    const std::vector<segment_ownership::ManagedSegmentSnapshot>& segments,
    float maximumDistanceMeters) noexcept;

}  // namespace wo_infrastructure::builder::lane_attachment
