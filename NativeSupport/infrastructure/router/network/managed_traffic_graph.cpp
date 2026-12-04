#include "router/network/managed_traffic_graph.h"
#include "router/navigation/navigation_reclamation.h"

#include <algorithm>
#include <array>
#include <atomic>
#include <bit>
#include <cmath>
#include <iterator>
#include <limits>
#include <map>
#include <memory_resource>
#include <optional>
#include <set>
#include <tuple>
#include <unordered_map>

namespace wo_infrastructure::builder::segment_ownership {
namespace {

using LaneSampleKey = std::tuple<WorldSegmentId, std::uint32_t,
    std::uint32_t, bool>;
using ApproachLaneKey = std::pair<ManagedJunctionApproachId, std::uint32_t>;

// Temporary graph trees otherwise allocate/free one CRT block per sample or
// identity, contending with the frame thread even on a warm graph-cache build.
// Pool only scratch nodes, in bounded chunks; published vectors/cache records
// keep their normal allocator and never retain a reference to this resource.
constexpr std::pmr::pool_options GraphScratchPoolOptions{4096, 256};

struct SegmentGraphChunk {
    ManagedGraphSegmentView source;
    std::vector<std::uint64_t> cutKey;
    std::vector<ManagedGraphNode> nodes;
    std::vector<ManagedGraphEdge> edges;
    std::vector<std::pair<LaneSampleKey, std::uint32_t>> laneNodes;
};

bool ReclaimSegmentGraphChunk(SegmentGraphChunk& value,
    traffic::detail::ReclamationCursor& cursor,traffic::detail::ReclamationBudget& budget) noexcept {
    using namespace traffic::detail;
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredVector(value.edges,budget))return false;break;
        case 1: if(!DrainRetiredVector(value.nodes,budget))return false;break;
        case 2: if(!DrainRetiredVector(value.laneNodes,budget))return false;break;
        case 3: if(!DrainRetiredVector(value.cutKey,budget))return false;break;
        case 4: if(!ReleaseRetiredOwner(value.source.content,budget))return false;break;
        case 5: if(!ReleaseRetiredOwner(value.source.traffic,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

constexpr ManagedLaneCapability kGraphCapabilities[] = {
    ManagedLaneCapability::RoadVehicles,
    ManagedLaneCapability::Pedestrians,
    ManagedLaneCapability::Tram,
    ManagedLaneCapability::Trolley,
};

// A lane whose categories are TRAMS (and pedestrians) only has the Tram bit but
// not RoadVehicles, so it would produce Tram edges that no traveller uses. A
// tram traveller keeps the RoadVehicles capability, so such a lane is routed as
// a RoadVehicles lane; cars stay off it by category. The builder's and
// renderer's capability bits are untouched.
constexpr ManagedLaneCapability RoutingCapabilities(const ManagedLaneCapability bits) noexcept {
    return HasCapability(bits, ManagedLaneCapability::Tram) &&
        !HasCapability(bits, ManagedLaneCapability::RoadVehicles)
        ? bits | ManagedLaneCapability::RoadVehicles : bits;
}

ManagedTrafficNetworkKind NetworkForCapability(
    const ManagedTrafficNetworkKind segmentNetwork,
    const ManagedLaneCapability capability) noexcept {
    return capability == ManagedLaneCapability::Pedestrians
        ? ManagedTrafficNetworkKind::Footpath
        : segmentNetwork;
}

std::uint64_t Hash(std::initializer_list<std::uint64_t> values) noexcept {
    std::uint64_t value = 1469598103934665603ull;
    for (const auto item : values) {
        value ^= item;
        value *= 1099511628211ull;
    }
    return value ? value : 1;
}

float Distance(const ManagedFloat3& first, const ManagedFloat3& second) noexcept {
    const float x = second.x - first.x;
    const float y = second.y - first.y;
    const float z = second.z - first.z;
    return std::sqrt(x * x + y * y + z * z);
}

float Cross2D(const ManagedFloat3& a, const ManagedFloat3& b,
    const ManagedFloat3& c) noexcept {
    return (b.x - a.x) * (c.z - a.z) -
        (b.z - a.z) * (c.x - a.x);
}

bool Between(const float value, const float first, const float second) noexcept {
    constexpr float epsilon = 0.001f;
    return value >= std::min(first, second) - epsilon &&
        value <= std::max(first, second) + epsilon;
}

bool SegmentsIntersect(const ManagedFloat3& a, const ManagedFloat3& b,
    const ManagedFloat3& c, const ManagedFloat3& d) noexcept {
    constexpr float epsilon = 0.001f;
    const float abC = Cross2D(a, b, c);
    const float abD = Cross2D(a, b, d);
    const float cdA = Cross2D(c, d, a);
    const float cdB = Cross2D(c, d, b);
    if (((abC > epsilon && abD < -epsilon) ||
         (abC < -epsilon && abD > epsilon)) &&
        ((cdA > epsilon && cdB < -epsilon) ||
         (cdA < -epsilon && cdB > epsilon))) return true;
    const auto on = [&](const ManagedFloat3& point,
        const ManagedFloat3& first, const ManagedFloat3& second,
        const float cross) {
        return std::abs(cross) <= epsilon &&
            Between(point.x, first.x, second.x) &&
            Between(point.z, first.z, second.z);
    };
    return on(c, a, b, abC) || on(d, a, b, abD) ||
        on(a, c, d, cdA) || on(b, c, d, cdB);
}

bool CurvesConflict(const ManagedGraphEdge& first,
    const ManagedGraphEdge& second) noexcept {
    if (first.fromNodeIndex == second.fromNodeIndex ||
        first.fromNodeIndex == second.toNodeIndex ||
        first.toNodeIndex == second.fromNodeIndex ||
        first.toNodeIndex == second.toNodeIndex) return true;
    if (first.centerline.size() < 2 || second.centerline.size() < 2)
        return false;
    for (std::size_t a = 1; a < first.centerline.size(); ++a)
        for (std::size_t b = 1; b < second.centerline.size(); ++b)
            if (SegmentsIntersect(first.centerline[a - 1], first.centerline[a],
                    second.centerline[b - 1], second.centerline[b]))
                return true;
    return false;
}

ManagedGraphMovement GraphMovement(const ManagedEndpointMovement value) noexcept {
    switch (value) {
    case ManagedEndpointMovement::Continue: return ManagedGraphMovement::Continue;
    case ManagedEndpointMovement::Left: return ManagedGraphMovement::Left;
    case ManagedEndpointMovement::Right: return ManagedGraphMovement::Right;
    case ManagedEndpointMovement::UTurn: return ManagedGraphMovement::UTurn;
    case ManagedEndpointMovement::Merge: return ManagedGraphMovement::Merge;
    case ManagedEndpointMovement::Diverge: return ManagedGraphMovement::Diverge;
    case ManagedEndpointMovement::Crossing: return ManagedGraphMovement::Cross;
    default: return ManagedGraphMovement::None;
    }
}

// Same rule as the junction port capture (managed_junction.cpp TravelAtSide),
// evaluated against the lane direction the lane travel edges use.
ManagedEndpointTravel TravelAtSide(const ManagedLaneDirection direction,
    const ManagedEndpointSide side) noexcept {
    if (direction == ManagedLaneDirection::Both)
        return ManagedEndpointTravel::Enter | ManagedEndpointTravel::Exit;
    ManagedEndpointTravel result = ManagedEndpointTravel::None;
    if ((side == ManagedEndpointSide::A && direction == ManagedLaneDirection::BToA) ||
        (side == ManagedEndpointSide::B && direction == ManagedLaneDirection::AToB))
        result = result | ManagedEndpointTravel::Enter;
    if ((side == ManagedEndpointSide::A && direction == ManagedLaneDirection::AToB) ||
        (side == ManagedEndpointSide::B && direction == ManagedLaneDirection::BToA))
        result = result | ManagedEndpointTravel::Exit;
    return result;
}

bool CanEnter(const ManagedEndpointTravel travel) noexcept {
    return travel == ManagedEndpointTravel::None ||
        HasTravel(travel, ManagedEndpointTravel::Enter);
}

bool CanExit(const ManagedEndpointTravel travel) noexcept {
    return travel == ManagedEndpointTravel::None ||
        HasTravel(travel, ManagedEndpointTravel::Exit);
}

const ManagedJunctionPort* FindPort(const ManagedJunction& junction,
    const ManagedJunctionPortRef& reference) noexcept {
    const auto approach = std::find_if(junction.approaches.begin(),
        junction.approaches.end(), [&](const auto& candidate) {
            return candidate.id == reference.approachId;
        });
    if (approach == junction.approaches.end()) return nullptr;
    const auto port = std::find_if(approach->ports.begin(),
        approach->ports.end(), [&](const auto& candidate) {
            return candidate.definitionLaneIndex ==
                reference.definitionLaneIndex;
        });
    return port == approach->ports.end() ? nullptr : &*port;
}

std::uint32_t TrafficIndex(const ManagedGraphSegmentView& segment,
    const std::uint32_t lane) noexcept {
    if (!segment.traffic) return NoLaneTrafficStateIndex;
    for (std::uint32_t index = 0; index < segment.traffic->lanes.size(); ++index)
        if (segment.traffic->lanes[index] &&
            segment.traffic->lanes[index]->definitionLaneIndex == lane)
            return index;
    return NoLaneTrafficStateIndex;
}

void BuildAdjacency(const std::size_t nodeCount,
    const traffic::SectionedVector<ManagedGraphEdge>& edges, const bool incoming,
    std::vector<std::uint32_t>& offsets,
    std::vector<std::uint32_t>& indices) {
    offsets.assign(nodeCount + 1, 0);
    for (const auto& edge : edges) {
        const auto node = incoming ? edge.toNodeIndex : edge.fromNodeIndex;
        if (node < nodeCount) ++offsets[node + 1];
    }
    for (std::size_t index = 1; index < offsets.size(); ++index)
        offsets[index] += offsets[index - 1];
    indices.assign(edges.size(), 0);
    auto cursors = offsets;
    for (std::uint32_t edgeIndex = 0; edgeIndex < edges.size(); ++edgeIndex) {
        const auto node = incoming ? edges[edgeIndex].toNodeIndex :
            edges[edgeIndex].fromNodeIndex;
        indices[cursors[node]++] = edgeIndex;
    }
}

bool FinitePoint(const ManagedFloat3& p) noexcept {
    return std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z);
}

// First finite sample of a road (centreline, then lanes), for issue positions.
bool FirstFinitePoint(const ManagedSegmentContent& content, ManagedFloat3& point) noexcept {
    for (const auto& p : content.centerline) if (FinitePoint(p)) {point = p; return true;}
    for (const auto& lane : content.lanes)
        for (const auto& p : lane.centerline) if (FinitePoint(p)) {point = p; return true;}
    return false;
}

// P2 arm signature: per arm (segment, kind, side, interval) and per port lane
// (definition index, current sample count, current direction); sorted, hashed.
// 0 is never a valid signature.
template <class Find>
std::uint64_t ArmSignature(const ManagedJunction& junction, Find&& find) {
    std::vector<std::array<std::uint64_t, 7>> rows;
    for (const auto& approach : junction.approaches) {
        const auto kind = static_cast<std::uint64_t>(approach.kind);
        const auto side = static_cast<std::uint64_t>(approach.segmentSide);
        rows.push_back({0, approach.segmentId, kind, side, approach.sampleInterval, 0, 0});
        const ManagedGraphSegmentView* segment = find(approach.segmentId);
        for (const auto& port : approach.ports) {
            std::uint64_t samples{}, direction{};
            if (segment && segment->content)
                for (const auto& lane : segment->content->lanes)
                    if (lane.definitionLaneIndex == port.definitionLaneIndex) {
                        samples = lane.centerline.size();
                        direction = static_cast<std::uint64_t>(lane.direction);
                        break;
                    }
            rows.push_back({1, approach.segmentId, kind, side, port.definitionLaneIndex, samples, direction});
        }
    }
    std::sort(rows.begin(), rows.end());
    std::uint64_t value = 1469598103934665603ull;
    for (const auto& row : rows) for (const auto word : row) {value ^= word; value *= 1099511628211ull;}
    return value ? value : 1;
}

}  // namespace

// Stored J0 stage and junction edges of one Ok/Degraded junction (P2). Port
// nodes are kept as lane-sample keys plus the node id they had, so a reuse
// resolves them in a later build and refuses anything that no longer matches.
struct ManagedGraphLastGoodJunction::Graph {
    struct Stage {
        std::vector<std::tuple<WorldSegmentId, std::uint32_t, std::uint32_t>> cuts;
        std::vector<std::pair<LaneSampleKey, ManagedFloat3>> positions;
        std::vector<std::pair<LaneSampleKey, float>> stations;
        std::vector<std::pair<LaneSampleKey, bool>> bodies;
        std::vector<ApproachLaneKey> skipped;
    };
    struct Port {LaneSampleKey key; ManagedGraphNodeId id{}; ManagedJunctionApproachId approach{}; bool crossing{};};
    struct Edge {ManagedGraphEdge edge; LaneSampleKey from, to; ManagedGraphNodeId fromId{}, toId{};};
    Stage stage;
    std::vector<Port> ports;
    std::vector<Edge> edges;
    // Conflict zones by position in `edges`.
    std::vector<std::pair<ManagedGraphConflictZoneId, std::vector<std::uint32_t>>> zones;
    // Identity and movement ids only; indices are rebuilt on reuse.
    ManagedGraphJunction junction;
    bool transition{};
};

const char* ManagedGraphJunctionStatusText(const ManagedGraphJunctionStatus value) noexcept {
    switch (value) {
    case ManagedGraphJunctionStatus::Ok: return "ok";
    case ManagedGraphJunctionStatus::Degraded: return "degraded";
    case ManagedGraphJunctionStatus::ReusedLastGood: return "reused_last_good";
    case ManagedGraphJunctionStatus::DeadEndedByFailure: return "dead_ended_by_failure";
    }
    return "unknown";
}

std::uint64_t ManagedGraphArmSignature(const ManagedJunction& junction,
    const std::span<const ManagedGraphSegmentView> segments) noexcept {
    try {
        std::unordered_map<WorldSegmentId, const ManagedGraphSegmentView*> lookup;
        lookup.reserve(segments.size());
        for (const auto& segment : segments) if (segment.id && segment.content) lookup.try_emplace(segment.id, &segment);
        return ArmSignature(junction, [&](const WorldSegmentId id) -> const ManagedGraphSegmentView* {
            const auto found = lookup.find(id);
            return found == lookup.end() ? nullptr : found->second;
        });
    } catch (...) {
        return 0;
    }
}

ManagedGraphNodeId ManagedGraphLaneSampleNodeId(const WorldSegmentId segment,
    const std::uint32_t definitionLaneIndex, const std::uint32_t sample, const bool after) noexcept {
    return Hash({1, segment, definitionLaneIndex, sample, after ? 1ull : 0ull});
}

struct ManagedTrafficGraphBuildCache::State {
    std::unordered_map<WorldSegmentId, std::shared_ptr<const SegmentGraphChunk>> segments;
};
namespace {
bool ReclaimGraphCacheState(ManagedTrafficGraphBuildCache::State& value,
    traffic::detail::ReclamationCursor& cursor,traffic::detail::ReclamationBudget& budget) noexcept {
    if(cursor.stage)return true;
    if(!traffic::detail::DrainRetiredMap(value.segments,budget))return false;
    ++cursor.stage;return true;
}
}
std::size_t ManagedTrafficGraphBuildCache::SegmentCount() const noexcept {
    return state ? state->segments.size() : 0;
}

// The farthest a building-entrance node may lie from its connector (metres).
// The build skips vehicle access beyond it; the validator rejects it. Work
// objects are exempt: their vehicle access is the road end itself.
constexpr float MaxEntranceNodeOffset=16.0f;

ManagedFloat3 BuildingRoadPort(const ManagedBuildingEntrance& entrance,
    const ManagedFloat3& roadPort, bool entering) noexcept {
    // The connector record is the road centre. Project the real road lane port
    // onto its cross-section so the vehicle does not converge on that centre
    // before the separate building-local lane takes over.
    const float dx=entrance.position.x-entrance.directionPoint.x;
    const float dz=entrance.position.z-entrance.directionPoint.z;
    const float length=std::hypot(dx,dz);
    if (length<0.001f) return entrance.position;
    const float rightX=dz/length,rightZ=-dx/length;
    float lateral=(roadPort.x-entrance.position.x)*rightX+
        (roadPort.z-entrance.position.z)*rightZ;
    // An old single-centre road can still expose a zero-offset lane sample.
    // Give its entry and exit distinct ports until lane content supplies both.
    if (std::abs(lateral)<0.25f) lateral=entering ? -2.0f : 2.0f;
    return {entrance.position.x+rightX*lateral,entrance.position.y,
        entrance.position.z+rightZ*lateral};
}

ManagedLaneCapability EffectiveManagedLaneCapabilities(const ManagedLane& lane) noexcept {
    if (lane.capabilityBits)
        return static_cast<ManagedLaneCapability>(lane.capabilityBits);
    if (HasFeature(lane.features, ManagedLaneFeature::Divider))
        return ManagedLaneCapability::None;
    // Same derivation the junction ports use for a lane without explicit
    // capability bits (managed_network_runtime.cpp Capabilities()).
    try {
        ManagedEndpointPort temporary;
        temporary.laneFeatures = lane.features;
        temporary.supports = lane.supports;
        return DeriveManagedLaneCapabilities(temporary);
    } catch (...) {
        return ManagedLaneCapability::None;
    }
}

const char* ManagedGraphBuildFailureText(const ManagedGraphBuildFailure value) noexcept {
    switch (value) {
    case ManagedGraphBuildFailure::None: return "none";
    case ManagedGraphBuildFailure::Exception: return "exception during graph build";
    case ManagedGraphBuildFailure::DuplicateSegment: return "duplicate segment id";
    case ManagedGraphBuildFailure::SegmentWithoutContent: return "segment without lane content";
    case ManagedGraphBuildFailure::SegmentRegistryGeneration: return "segment registry generation differs";
    case ManagedGraphBuildFailure::NonFiniteGeometry: return "non-finite lane geometry";
    case ManagedGraphBuildFailure::InvalidJunction: return "junction record invalid";
    case ManagedGraphBuildFailure::JunctionRegistryGeneration: return "junction registry generation differs";
    case ManagedGraphBuildFailure::InteriorApproachInvalid: return "interior approach without sample interval";
    case ManagedGraphBuildFailure::ApproachSegmentMissing: return "junction approach segment missing";
    case ManagedGraphBuildFailure::ApproachSideInvalid: return "junction approach side invalid";
    case ManagedGraphBuildFailure::BoundaryStationInvalid: return "junction boundary station invalid";
    case ManagedGraphBuildFailure::DuplicateJunctionPort: return "two junction ports on one lane sample";
    case ManagedGraphBuildFailure::CutWithoutAfterPort: return "interior cut without after port";
    case ManagedGraphBuildFailure::PortNodeMissing: return "junction port lane node missing";
    case ManagedGraphBuildFailure::MovementPortMissing: return "movement references a missing port";
    case ManagedGraphBuildFailure::MovementApproachMissing: return "movement references a missing approach";
    case ManagedGraphBuildFailure::MovementNodeMissing: return "movement port node missing";
    case ManagedGraphBuildFailure::InvalidGraph: return "assembled graph failed validation";
    }
    return "unknown";
}

const char* ManagedGraphLaneIssueText(const ManagedGraphLaneIssue value) noexcept {
    switch (value) {
    case ManagedGraphLaneIssue::DerivedCapabilities: return "capabilities derived (capabilityBits 0)";
    case ManagedGraphLaneIssue::NoCapabilities: return "lane has no capabilities";
    case ManagedGraphLaneIssue::MissingDefinitionIndex: return "lane definition index missing";
    case ManagedGraphLaneIssue::TooFewSamples: return "lane centreline has fewer than 2 samples";
    case ManagedGraphLaneIssue::InvalidWidth: return "lane width invalid";
    case ManagedGraphLaneIssue::InvalidSpeed: return "lane speed invalid";
    case ManagedGraphLaneIssue::MissingLaneId: return "lane id missing";
    case ManagedGraphLaneIssue::DuplicateLaneId: return "duplicate lane id (first owner kept)";
    }
    return "unknown";
}

const char* ManagedGraphEntranceIssueText(const ManagedGraphEntranceIssue value) noexcept {
    switch (value) {
    case ManagedGraphEntranceIssue::SegmentAbsent: return "entrance segment absent from routing input";
    case ManagedGraphEntranceIssue::NoEligibleLane: return "no lane admits the entrance";
    case ManagedGraphEntranceIssue::LaneEndMissing: return "lane end node missing";
    case ManagedGraphEntranceIssue::DirectionBlocked: return "lane direction or connector flags block access";
    case ManagedGraphEntranceIssue::AttachedNearestNode: return "attached to nearest surviving lane node";
    case ManagedGraphEntranceIssue::ConnectorFarFromLane: return "connector too far across the lane for vehicle access";
    }
    return "unknown";
}

const char* ManagedGraphNodeKindText(const ManagedGraphNodeKind value) noexcept {
    switch (value) {
    case ManagedGraphNodeKind::LanePort: return "lane_port";
    case ManagedGraphNodeKind::LaneInterior: return "lane_interior";
    case ManagedGraphNodeKind::Crossing: return "crossing";
    case ManagedGraphNodeKind::BuildingEntrance: return "building_entrance";
    case ManagedGraphNodeKind::PassageEntry: return "passage_entry";
    case ManagedGraphNodeKind::PassageExit: return "passage_exit";
    }
    return "unknown";
}

const char* ManagedGraphEdgeKindText(const ManagedGraphEdgeKind value) noexcept {
    switch (value) {
    case ManagedGraphEdgeKind::LaneTravel: return "lane_travel";
    case ManagedGraphEdgeKind::JunctionMovement: return "junction_movement";
    case ManagedGraphEdgeKind::LaneChange: return "lane_change";
    case ManagedGraphEdgeKind::Crossing: return "crossing";
    case ManagedGraphEdgeKind::BuildingAccess: return "building_access";
    case ManagedGraphEdgeKind::EndpointContinuation: return "endpoint_continuation";
    case ManagedGraphEdgeKind::BuildingPassage: return "building_passage";
    case ManagedGraphEdgeKind::PassageApproach: return "passage_approach";
    }
    return "unknown";
}

void ExcludeUnavailableJunctions(ManagedJunctionNetwork& network,
    std::vector<ManagedGraphSegmentView>& segments) noexcept {
    // This path is used during local fault recovery as well as ordinary input
    // capture. Resolve affected approaches directly, without a world join.
    // Only arms that own a real road end give up its endpoint identity: an
    // interior lane-merge arm (InteriorBefore/After) sits mid-road on an
    // unsplit host whose two native ends stay live and joined elsewhere.
    const auto ownsEnd = [](const ManagedJunctionApproach& approach) noexcept {
        return approach.kind == ManagedJunctionApproachKind::SegmentEnd ||
            approach.kind == ManagedJunctionApproachKind::Branch ||
            approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd;
    };
    std::unordered_map<WorldSegmentId, ManagedGraphSegmentView*> lookup;
    try {
        lookup.reserve(segments.size());
        for (auto& segment : segments) lookup.emplace(segment.id, &segment);
    } catch (...) {
        // Allocation failure must still drop the unavailable arms' end identities.
        for (const auto& junction : network.junctions) if (junction.runtimeUnavailable)
            for (const auto& approach : junction.approaches) if (ownsEnd(approach))
                for (auto& segment : segments) if (segment.id == approach.segmentId) {
                    if (approach.segmentSide == ManagedEndpointSide::A) segment.endpointAId = 0;
                    if (approach.segmentSide == ManagedEndpointSide::B) segment.endpointBId = 0;
                }
        std::erase_if(network.junctions, [](const auto& j) { return j.runtimeUnavailable; });
        return;
    }
    for (const auto& junction : network.junctions) if (junction.runtimeUnavailable)
        for (const auto& approach : junction.approaches) if (ownsEnd(approach))
            if (const auto found = lookup.find(approach.segmentId); found != lookup.end()) {
                if (approach.segmentSide == ManagedEndpointSide::A) found->second->endpointAId = 0;
                if (approach.segmentSide == ManagedEndpointSide::B) found->second->endpointBId = 0;
            }
    std::erase_if(network.junctions, [](const auto& j) { return j.runtimeUnavailable; });
}

// One lane endpoint a captured connector can attach a passage port to. The
// entry/exit ports of a passage are distinct nodes, so an attachment must
// carry everything an approach edge needs: the resolved lane port node, the
// lane's own access policy and the connector's direction/flag permission.
struct PassageAttachment {
    std::uint32_t laneNode{NoGraphIndex};
    WorldLaneId laneId{};
    ManagedGraphAccess access;
    ManagedTrafficNetworkKind network{ManagedTrafficNetworkKind::Road};
    float maximumSpeedKmh{};
    std::uint32_t laneTrafficStateIndex{NoLaneTrafficStateIndex};
    bool pedestrians{}, vehicles{};
    bool entering{}, leaving{};
};

// Captured connector facts a passage port needs: the connector position is the
// port's world position, and the segment/endpoint identity keeps the port node
// in the connector's own routing section.
struct PassageConnector {
    ManagedFloat3 position;
    WorldSegmentId segmentId{};
    WorldEndpointId endpointId{};
    std::vector<PassageAttachment> lanes;
};

bool BuildManagedTrafficGraph(
    const std::span<const ManagedGraphSegmentView> segments,
    const ManagedJunctionNetwork& junctions, const std::uint64_t revision,
    ManagedTrafficGraph& output, const std::span<const ManagedBuildingEntrance> buildings,
    ManagedTrafficGraphBuildCache* cache, ManagedTrafficGraphBuildStats* stats,
    const std::span<const ManagedGraphPassageInput> passages,
    ManagedTrafficGraphBuildReport* report, const ManagedGraphLastGoodStore* lastGood) noexcept {
    try {
        if (report) *report = {};
        // Only Exception and InvalidGraph fail the build (P2); every other code
        // is a per-record ManagedGraphBuildIssue.
        const auto fail = [&](const ManagedGraphBuildFailure reason,
            const WorldSegmentId segment = 0, const std::uint32_t lane = NoGraphIndex,
            const ManagedJunctionId junction = 0) {
            if (report) {
                report->failure = reason;
                report->segmentId = segment;
                report->laneIndex = lane;
                report->junctionId = junction;
            }
            return false;
        };
        const auto noteJunction = [&](std::vector<ManagedJunctionId>& list, const ManagedJunctionId id) {
            if (report && list.size() < 64 &&
                std::find(list.begin(), list.end(), id) == list.end()) list.push_back(id);
        };
        ManagedTrafficGraphBuildStats work;
        auto retained = cache ? traffic::MakeNavigationOwnedWithCleanup<ManagedTrafficGraphBuildCache::State>(ReclaimGraphCacheState) : nullptr;
        if (retained) retained->segments.reserve(segments.size());
        ManagedTrafficGraph next;
        next.revision = revision;
        next.junctionRevision = junctions.revision;
        next.registryGeneration = junctions.registryGeneration;
        std::pmr::unsynchronized_pool_resource scratch{GraphScratchPoolOptions};
        std::pmr::map<LaneSampleKey, std::uint32_t> laneNodes{&scratch};
        std::pmr::map<LaneSampleKey, ManagedFloat3> junctionPositions{&scratch};
        std::pmr::map<LaneSampleKey, float> boundaryStations{&scratch};
        std::pmr::map<std::pair<WorldSegmentId, std::uint32_t>,
            std::pmr::vector<std::pair<float,float>>> boundaryRanges{&scratch};
        std::pmr::set<std::tuple<WorldSegmentId, std::uint32_t, std::uint32_t>> cuts{&scratch};

        // Per-record outcomes (P2): dropped roads and junction issues.
        std::vector<ManagedGraphBuildIssue> issues;
        std::pmr::set<WorldSegmentId> dropped{&scratch};
        const auto dropRoad = [&](const ManagedGraphSegmentView& segment, const ManagedGraphBuildFailure why,
            const std::uint32_t lane = NoGraphIndex) {
            ManagedGraphBuildIssue issue;
            issue.kind = ManagedGraphRecordKind::Segment;
            issue.failure = why;
            issue.segmentId = segment.id;
            issue.laneIndex = lane;
            if (segment.content) issue.hasPosition = FirstFinitePoint(*segment.content, issue.position);
            issues.push_back(issue);
            if (segment.id) dropped.insert(segment.id);
        };
        // Stage a0: road admission, input order. The first occurrence of an id
        // claims it; a later duplicate is dropped, and a claimed record that
        // fails its own checks is dropped without a stand-in.
        std::pmr::unordered_map<WorldSegmentId, const ManagedGraphSegmentView*> claims{&scratch};
        claims.reserve(segments.size());
        for (const auto& segment : segments) if (segment.id) claims.try_emplace(segment.id, &segment);
        std::vector<const ManagedGraphSegmentView*> roads;
        roads.reserve(segments.size());
        for (const auto& segment : segments) {
            if (!segment.id || !segment.content) {
                dropRoad(segment, ManagedGraphBuildFailure::SegmentWithoutContent);
                continue;
            }
            if (claims.at(segment.id) != &segment) {
                dropRoad(segment, ManagedGraphBuildFailure::DuplicateSegment);
                continue;
            }
            if (junctions.registryGeneration &&
                segment.content->registryGeneration != junctions.registryGeneration) {
                dropRoad(segment, ManagedGraphBuildFailure::SegmentRegistryGeneration);
                continue;
            }
            const auto nonFinite = std::find_if(segment.content->lanes.begin(), segment.content->lanes.end(),
                [](const ManagedLane& lane) {
                    return !HasFeature(lane.features, ManagedLaneFeature::Divider) &&
                        !std::all_of(lane.centerline.begin(), lane.centerline.end(), FinitePoint);
                });
            if (nonFinite != segment.content->lanes.end()) {
                dropRoad(segment, ManagedGraphBuildFailure::NonFiniteGeometry, nonFinite->definitionLaneIndex);
                continue;
            }
            roads.push_back(&segment);
        }
        std::pmr::unordered_map<WorldSegmentId, const ManagedGraphSegmentView*> roadById{&scratch};
        roadById.reserve(roads.size());
        for (const auto* road : roads) roadById.emplace(road->id, road);
        const auto findRoad = [&](const WorldSegmentId id) -> const ManagedGraphSegmentView* {
            const auto found = roadById.find(id);
            return found == roadById.end() ? nullptr : found->second;
        };

        // Lane admission is lane-local: one bad strip is skipped (or its
        // capabilities derived) and recorded, the rest of the road is kept.
        // A duplicate lane identity keeps one deterministic owner: the lowest
        // segment id, then the first lane in that segment.
        std::pmr::unordered_map<WorldLaneId, std::pair<WorldSegmentId, const ManagedLane*>> laneOwners{&scratch};
        for (const auto* road : roads) for (const auto& lane : road->content->lanes) {
            const auto& segment = *road;
            if (HasFeature(lane.features, ManagedLaneFeature::Divider) || !lane.id) continue;
            const auto [found, inserted] = laneOwners.try_emplace(lane.id, segment.id, &lane);
            if (!inserted && segment.id < found->second.first) found->second = {segment.id, &lane};
        }
        std::pmr::unordered_map<const ManagedLane*, ManagedLaneCapability> laneCapabilities{&scratch};
        std::pmr::set<WorldSegmentId> duplicateOwners{&scratch};
        const auto noteLane = [&](const ManagedGraphSegmentView& segment, const ManagedLane& lane,
            const ManagedGraphLaneIssue issue) {
            if (!report) return;
            ManagedGraphLaneIssueRecord record;
            record.segmentId = segment.id;
            record.laneId = lane.id;
            record.definitionLaneIndex = lane.definitionLaneIndex;
            record.issue = issue;
            if (!lane.centerline.empty()) {record.position = lane.centerline.front(); record.hasPosition = true;}
            else if (!segment.content->centerline.empty()) {
                record.position = segment.content->centerline.front(); record.hasPosition = true;
            }
            report->lanes.push_back(record);
        };
        for (const auto* road : roads) for (const auto& lane : road->content->lanes) {
            const auto& segment = *road;
            if (HasFeature(lane.features, ManagedLaneFeature::Divider)) continue;
            std::optional<ManagedGraphLaneIssue> skip;
            if (!lane.id) skip = ManagedGraphLaneIssue::MissingLaneId;
            else if (laneOwners.at(lane.id).second != &lane) {
                skip = ManagedGraphLaneIssue::DuplicateLaneId;
                duplicateOwners.insert(segment.id);
            } else if (lane.definitionLaneIndex == NoLaneIndex)
                skip = ManagedGraphLaneIssue::MissingDefinitionIndex;
            else if (lane.centerline.size() < 2) skip = ManagedGraphLaneIssue::TooFewSamples;
            else if (!std::isfinite(lane.widthMeters) || lane.widthMeters <= 0)
                skip = ManagedGraphLaneIssue::InvalidWidth;
            else if (!std::isfinite(lane.maximumSpeedKmh) || lane.maximumSpeedKmh < 0)
                skip = ManagedGraphLaneIssue::InvalidSpeed;
            if (skip) {noteLane(segment, lane, *skip); continue;}
            const auto capabilities = EffectiveManagedLaneCapabilities(lane);
            if (capabilities == ManagedLaneCapability::None) {
                noteLane(segment, lane, ManagedGraphLaneIssue::NoCapabilities);
                continue;
            }
            if (!lane.capabilityBits) noteLane(segment, lane, ManagedGraphLaneIssue::DerivedCapabilities);
            laneCapabilities.emplace(&lane, RoutingCapabilities(capabilities));
        }
        const auto capabilitiesOf = [&](const ManagedLane& lane) {
            const auto found = laneCapabilities.find(&lane);
            return found == laneCapabilities.end() ? ManagedLaneCapability::None : found->second;
        };
        const auto usable = [&](const ManagedLane& lane) {return laneCapabilities.contains(&lane);};

        const auto laneOf = [](const ManagedGraphSegmentView& segment,
            const std::uint32_t definitionLaneIndex) -> const ManagedLane* {
            const auto& lanes = segment.content->lanes;
            const auto found = std::find_if(lanes.begin(), lanes.end(), [&](const auto& candidate) {
                return candidate.definitionLaneIndex == definitionLaneIndex;
            });
            return found == lanes.end() ? nullptr : &*found;
        };
        const auto isInterior = [](const ManagedJunctionApproach& approach) {
            return approach.kind == ManagedJunctionApproachKind::InteriorBefore ||
                approach.kind == ManagedJunctionApproachKind::InteriorAfter;
        };
        // The lane sample a port occupies: the road end, or the interior cut.
        const auto portKey = [&](const ManagedJunctionApproach& approach, const ManagedLane& lane) {
            std::uint32_t sample{};
            bool after{};
            if (isInterior(approach)) {
                sample = approach.sampleInterval;
                after = approach.kind == ManagedJunctionApproachKind::InteriorAfter;
            } else if (approach.segmentSide == ManagedEndpointSide::B) {
                sample = static_cast<std::uint32_t>(lane.centerline.size() - 1);
            }
            return LaneSampleKey{approach.segmentId, lane.definitionLaneIndex, sample, after};
        };

        // ---- J0: junction staging, ascending junction id (P2) ----
        // A junction's cuts, port positions, boundary stations and body sides
        // are validated as a whole and committed only when the whole junction
        // passes; a failed junction cuts nothing and claims no lane sample.
        using JunctionStage = ManagedGraphLastGoodJunction::Graph::Stage;
        // Ports whose lane is missing or skipped are left out of the junction;
        // their movements are skipped instead of rejecting the junction.
        std::pmr::set<ApproachLaneKey> skippedPorts{&scratch};
        // Which side of a junction port node is the free lane body: true when
        // the body continues toward increasing stations (endpoint A, interior
        // after), false toward decreasing stations (endpoint B, interior before).
        std::pmr::map<LaneSampleKey, bool> portBodyIncreasing{&scratch};
        enum class Phase : std::uint8_t {Staged, Reuse, Built, Dead, Duplicate};
        struct JunctionWork {
            Phase phase{Phase::Staged};
            JunctionStage stage;
            const ManagedGraphLastGoodJunction* reuse{};
            bool degraded{}, hasIssue{};
            std::size_t skippedPorts{};
            ManagedGraphBuildFailure failure{ManagedGraphBuildFailure::None};
            WorldSegmentId segmentId{};
            std::uint32_t laneIndex{NoGraphIndex};
        };
        struct Failure {
            ManagedGraphBuildFailure code{ManagedGraphBuildFailure::None};
            WorldSegmentId segmentId{};
            std::uint32_t laneIndex{NoGraphIndex};
        };
        // The first reason a junction failed or degraded becomes its issue.
        const auto noteIssue = [](JunctionWork& w, const ManagedGraphBuildFailure code,
            const WorldSegmentId segment = 0, const std::uint32_t lane = NoGraphIndex) {
            if (w.hasIssue) return;
            w.hasIssue = true; w.failure = code; w.segmentId = segment; w.laneIndex = lane;
        };
        const auto stageJunction = [&](const ManagedJunction& junction, JunctionStage& stage,
            JunctionWork& w) -> Failure {
            if (!ValidateManagedJunction(junction)) return {ManagedGraphBuildFailure::InvalidJunction};
            if (junctions.registryGeneration && junction.registryGeneration != junctions.registryGeneration)
                return {ManagedGraphBuildFailure::JunctionRegistryGeneration};
            std::pmr::set<LaneSampleKey> staged{&scratch};
            for (const auto& approach : junction.approaches) {
                const bool interior = isInterior(approach);
                if (interior) {
                    if (approach.sampleInterval == NoNativeSampleIndex || approach.intervalFraction != 0.0f)
                        return {ManagedGraphBuildFailure::InteriorApproachInvalid, approach.segmentId};
                } else if (approach.segmentSide != ManagedEndpointSide::A &&
                           approach.segmentSide != ManagedEndpointSide::B) {
                    return {ManagedGraphBuildFailure::ApproachSideInvalid, approach.segmentId};
                }
                const auto* road = findRoad(approach.segmentId);
                if (!road) {
                    // An arm on a dropped or missing road: its ports are
                    // skipped and the junction continues as Degraded.
                    for (const auto& port : approach.ports) {
                        stage.skipped.emplace_back(approach.id, port.definitionLaneIndex);
                        ++w.skippedPorts;
                    }
                    w.degraded = true;
                    noteIssue(w, ManagedGraphBuildFailure::ApproachSegmentMissing, approach.segmentId);
                    continue;
                }
                if (interior) for (const auto& port : approach.ports)
                    stage.cuts.emplace_back(approach.segmentId, port.definitionLaneIndex, approach.sampleInterval);
                for (const auto& port : approach.ports) {
                    const auto* lane = laneOf(*road, port.definitionLaneIndex);
                    if (!lane || !usable(*lane)) {
                        stage.skipped.emplace_back(approach.id, port.definitionLaneIndex);
                        ++w.skippedPorts;
                        w.degraded = true;
                        noteIssue(w, ManagedGraphBuildFailure::PortNodeMissing, approach.segmentId,
                            port.definitionLaneIndex);
                        continue;
                    }
                    const auto key = portKey(approach, *lane);
                    if (port.boundary) {
                        const float station = port.boundary->sampleStation;
                        if (!std::isfinite(station) || station < 0 ||
                            station > static_cast<float>(lane->centerline.size() - 1))
                            return {ManagedGraphBuildFailure::BoundaryStationInvalid, approach.segmentId,
                                port.definitionLaneIndex};
                        stage.stations.emplace_back(key, station);
                    }
                    const auto position = ManagedJunctionBoundaryPosition(port);
                    if (!FinitePoint(position))
                        return {ManagedGraphBuildFailure::BoundaryStationInvalid, approach.segmentId,
                            port.definitionLaneIndex};
                    // One lane sample, one owner: a lower-id junction keeps it.
                    if (!staged.insert(key).second || junctionPositions.contains(key))
                        return {ManagedGraphBuildFailure::DuplicateJunctionPort, approach.segmentId,
                            port.definitionLaneIndex};
                    stage.positions.emplace_back(key, position);
                    stage.bodies.emplace_back(key, interior ? std::get<3>(key) :
                        approach.segmentSide == ManagedEndpointSide::A);
                }
            }
            // An interior cut needs its InteriorAfter port (moved from stage a).
            for (const auto& cut : stage.cuts) {
                const auto* road = findRoad(std::get<0>(cut));
                const auto* lane = road ? laneOf(*road, std::get<1>(cut)) : nullptr;
                if (!lane || !usable(*lane)) continue;
                const LaneSampleKey after{std::get<0>(cut), std::get<1>(cut), std::get<2>(cut), true};
                if (!staged.contains(after) && !junctionPositions.contains(after))
                    return {ManagedGraphBuildFailure::CutWithoutAfterPort, std::get<0>(cut), std::get<1>(cut)};
            }
            return {};
        };
        const auto commitStage = [&](const JunctionStage& stage) {
            for (const auto& cut : stage.cuts) cuts.insert(cut);
            for (const auto& [key, position] : stage.positions) junctionPositions.emplace(key, position);
            for (const auto& [key, station] : stage.stations) boundaryStations.emplace(key, station);
            for (const auto& [key, increasing] : stage.bodies) portBodyIncreasing.emplace(key, increasing);
            for (const auto& key : stage.skipped) skippedPorts.insert(key);
        };
        // Last-good reuse needs the same arm signature as the stored build.
        const auto storedFor = [&](const ManagedJunction& junction) -> const ManagedGraphLastGoodJunction* {
            if (!lastGood) return nullptr;
            const auto found = lastGood->junctions.find(junction.id);
            if (found == lastGood->junctions.end() || !found->second || !found->second->graph) return nullptr;
            return ArmSignature(junction, findRoad) == found->second->armSignature ? found->second.get() : nullptr;
        };
        // A stored stage fits while every port sample is unclaimed and its lane
        // is still usable over the same samples.
        const auto stageFits = [&](const JunctionStage& stage) {
            for (const auto& entry : stage.positions) {
                const auto& key = entry.first;
                if (junctionPositions.contains(key)) return false;
                const auto* road = findRoad(std::get<0>(key));
                const auto* lane = road ? laneOf(*road, std::get<1>(key)) : nullptr;
                if (!lane || !usable(*lane) || std::get<2>(key) >= lane->centerline.size()) return false;
            }
            return true;
        };
        std::vector<JunctionWork> junctionWork(junctions.junctions.size());
        {
            std::vector<std::size_t> order(junctions.junctions.size());
            for (std::size_t i = 0; i < order.size(); ++i) order[i] = i;
            std::stable_sort(order.begin(), order.end(), [&](const std::size_t a, const std::size_t b) {
                return junctions.junctions[a].id < junctions.junctions[b].id;
            });
            for (std::size_t at = 0; at < order.size(); ++at) {
                const auto index = order[at];
                const auto& junction = junctions.junctions[index];
                auto& w = junctionWork[index];
                if (at && junctions.junctions[order[at - 1]].id == junction.id) {
                    // A later record with the same id: the first keeps the id.
                    w.phase = Phase::Duplicate;
                    noteIssue(w, ManagedGraphBuildFailure::InvalidJunction);
                    continue;
                }
                const auto failure = stageJunction(junction, w.stage, w);
                if (failure.code == ManagedGraphBuildFailure::None) {commitStage(w.stage); continue;}
                w = JunctionWork{};
                noteIssue(w, failure.code, failure.segmentId, failure.laneIndex);
                const auto* stored = storedFor(junction);
                if (stored && stageFits(stored->graph->stage)) {
                    commitStage(stored->graph->stage);
                    w.phase = Phase::Reuse;
                    w.reuse = stored;
                } else {
                    w.phase = Phase::Dead;
                }
            }
        }
        // Two junctions pulled back along one short lane can meet or cross.
        // Clamp each facing pair so the boundary stations never cross, and
        // remember it: the two port nodes are joined by a connector edge, so a
        // lane with ports always keeps a body.
        std::pmr::set<std::pair<LaneSampleKey, LaneSampleKey>> facingPorts{&scratch};
        {
            struct PortEntry {std::uint32_t sample; bool increasing; LaneSampleKey key; float station;};
            std::pmr::map<std::pair<WorldSegmentId, std::uint32_t>, std::pmr::vector<PortEntry>> perLane{&scratch};
            for (const auto& [key, increasing] : portBodyIncreasing) {
                const auto boundary = boundaryStations.find(key);
                perLane[{std::get<0>(key), std::get<1>(key)}].push_back({std::get<2>(key), increasing, key,
                    boundary == boundaryStations.end() ? static_cast<float>(std::get<2>(key)) : boundary->second});
            }
            for (auto& [lane, entries] : perLane) {
                // Decreasing-body ports sort before increasing ones at one
                // sample, so an interior before/after pair is never "facing".
                std::sort(entries.begin(), entries.end(), [](const auto& a, const auto& b) {
                    return std::pair{a.sample, a.increasing} < std::pair{b.sample, b.increasing};
                });
                for (std::size_t i = 1; i < entries.size(); ++i) {
                    auto& left = entries[i - 1];
                    auto& right = entries[i];
                    if (!left.increasing || right.increasing || left.sample >= right.sample ||
                        left.station < right.station) continue;
                    if (left.station > right.station) {
                        const float middle = std::clamp((left.station + right.station) * 0.5f,
                            static_cast<float>(left.sample), static_cast<float>(right.sample));
                        left.station = right.station = middle;
                        boundaryStations[left.key] = middle;
                        boundaryStations[right.key] = middle;
                        if (report) ++report->clampedBoundaryPairs;
                    }
                    facingPorts.emplace(left.key, right.key);
                }
            }
        }
        for (const auto& [key, station] : boundaryStations) {
            const auto sample = static_cast<float>(std::get<2>(key));
            boundaryRanges[{std::get<0>(key), std::get<1>(key)}].push_back(
                {std::min(sample, station), std::max(sample, station)});
        }

        const auto addNode = [&](const ManagedGraphNode& node) {
            next.nodes.push_back(node);
            return static_cast<std::uint32_t>(next.nodes.size() - 1);
        };
        const auto cutKeyFor = [&](WorldSegmentId id) {
            std::vector<std::uint64_t> key;
            // Map order and explicit record tags make this an exact value key,
            // including same-revision boundary edits and empty/nonempty cuts.
            for (auto i=cuts.lower_bound({id,0,0}); i!=cuts.end() && std::get<0>(*i)==id; ++i)
                key.insert(key.end(),{1,std::get<1>(*i),std::get<2>(*i)});
            for (auto i=junctionPositions.lower_bound({id,0,0,false});
                 i!=junctionPositions.end() && std::get<0>(i->first)==id; ++i) {
                const auto& [k,p]=*i;
                key.insert(key.end(),{2,std::get<1>(k),std::get<2>(k),std::get<3>(k),
                    std::bit_cast<std::uint32_t>(p.x),std::bit_cast<std::uint32_t>(p.y),std::bit_cast<std::uint32_t>(p.z)});
            }
            for (auto i=boundaryStations.lower_bound({id,0,0,false});
                 i!=boundaryStations.end() && std::get<0>(i->first)==id; ++i) {
                const auto& [k,station]=*i;
                key.insert(key.end(),{3,std::get<1>(k),std::get<2>(k),std::get<3>(k),
                    std::bit_cast<std::uint32_t>(station)});
            }
            for (auto i=boundaryRanges.lower_bound({id,0});
                 i!=boundaryRanges.end() && i->first.first==id; ++i)
                for (const auto& [first,last]:i->second)
                    key.insert(key.end(),{4,i->first.second,std::bit_cast<std::uint32_t>(first),
                        std::bit_cast<std::uint32_t>(last)});
            return key;
        };
        // Stage a: road bodies of admitted roads, cut only by committed stages.
        for (const auto* road : roads) {
            const auto& segment = *road;
            auto key = cache ? cutKeyFor(segment.id) : std::vector<std::uint64_t>{};
            // World-wide lane identity is re-evaluated every build. A segment
            // that currently loses a duplicate lane never reuses a fragment.
            if (cache && cache->state && !duplicateOwners.contains(segment.id)) {
                const auto found=cache->state->segments.find(segment.id);
                if (found!=cache->state->segments.end()) {
                    const auto& chunk=*found->second;
                    const auto& old=chunk.source;
                    if (old.content==segment.content && old.traffic==segment.traffic &&
                        old.network==segment.network && old.endpointAId==segment.endpointAId &&
                        old.endpointBId==segment.endpointBId && chunk.cutKey==key) {
                        const auto base=static_cast<std::uint32_t>(next.nodes.size());
                        next.nodes.insert(next.nodes.end(),chunk.nodes.begin(),chunk.nodes.end());
                        for (auto edge:chunk.edges) {
                            edge.fromNodeIndex+=base; edge.toNodeIndex+=base;
                            next.edges.push_back(std::move(edge));
                        }
                        for (const auto& [sample,node]:chunk.laneNodes) laneNodes[sample]=node+base;
                        retained->segments.emplace(segment.id,found->second);
                        ++work.segmentChunksReused;
                        continue;
                    }
                }
            }
            const auto firstNode=next.nodes.size(), firstEdge=next.edges.size();
            ++work.segmentChunksBuilt;
            for (const auto& lane : segment.content->lanes) {
                if (HasFeature(lane.features, ManagedLaneFeature::Divider) || !usable(lane))
                    continue;
                const auto effective = capabilitiesOf(lane);
                work.sourceSamplesBuilt+=lane.centerline.size();
                const auto& ranges = boundaryRanges[{segment.id,lane.definitionLaneIndex}];
                const auto insideCut = [&](const float station) {
                    return std::any_of(ranges.begin(),ranges.end(),[&](const auto& range) {
                        // The junction port replaces the sample at the boundary
                        // too. Keeping both creates equal-station nodes with no
                        // travel edge between them. Explicit junction nodes are
                        // retained separately by the junctionPositions check.
                        return station >= range.first && station <= range.second;
                    });
                };
                std::vector<std::pair<float,std::uint32_t>> orderedNodes;
                std::map<std::uint32_t, LaneSampleKey> portKeys;
                const auto remember = [&](const LaneSampleKey& key, const ManagedGraphNode& node) {
                    const auto index = addNode(node);
                    laneNodes[key] = index;
                    if (junctionPositions.contains(key)) portKeys.emplace(index, key);
                    const auto boundary = boundaryStations.find(key);
                    orderedNodes.emplace_back(boundary == boundaryStations.end() ?
                        static_cast<float>(std::get<2>(key)) : boundary->second, index);
                };
                for (std::uint32_t sample = 0; sample < lane.centerline.size(); ++sample) {
                    const bool cut = cuts.contains({segment.id,
                        lane.definitionLaneIndex, sample});
                    ManagedGraphNode before;
                    before.id = ManagedGraphLaneSampleNodeId(segment.id, lane.definitionLaneIndex,
                        sample, false);
                    before.kind = cut ? ManagedGraphNodeKind::LanePort :
                        (sample == 0 || sample + 1 == lane.centerline.size() ?
                            ManagedGraphNodeKind::LanePort :
                            ManagedGraphNodeKind::LaneInterior);
                    const LaneSampleKey beforeKey{segment.id,
                        lane.definitionLaneIndex, sample, false};
                    const auto beforePosition = junctionPositions.find(beforeKey);
                    if (beforePosition == junctionPositions.end() && insideCut(static_cast<float>(sample)))
                        continue;
                    before.worldPosition = beforePosition == junctionPositions.end() ?
                        lane.centerline[sample] : beforePosition->second;
                    before.segmentId = segment.id;
                    if (sample == 0)
                        before.endpointId = segment.endpointAId;
                    else if (sample + 1 == lane.centerline.size())
                        before.endpointId = segment.endpointBId;
                    before.laneId = lane.id;
                    before.lanePortId = sample == 0 ? lane.endpointAPort :
                        sample + 1 == lane.centerline.size() ? lane.endpointBPort :
                        NoLanePort;
                    remember(beforeKey,before);
                    // J0 commits a cut only with its InteriorAfter port; a
                    // missing one leaves the lane uncut here, never failing.
                    const LaneSampleKey afterKey{segment.id,
                        lane.definitionLaneIndex, sample, true};
                    const auto afterPosition = cut ? junctionPositions.find(afterKey) : junctionPositions.end();
                    if (afterPosition != junctionPositions.end()) {
                        auto after = before;
                        after.id = ManagedGraphLaneSampleNodeId(segment.id, lane.definitionLaneIndex,
                            sample, true);
                        after.lanePortId = NoLanePort;
                        after.worldPosition = afterPosition->second;
                        remember(afterKey,after);
                    }
                }

                const ManagedGraphAccess laneAccess{lane.supports, lane.allowedLongitudinal};
                const auto addTravel = [&](const std::uint32_t from,
                    const std::uint32_t to,
                    const std::uint32_t interval, const bool followsDirection,
                    const bool connector = false) {
                    const auto capabilities = effective;
                    if (!followsDirection &&
                        !HasCapability(capabilities, ManagedLaneCapability::Pedestrians)) return;
                    const SharedGraphVector<ManagedFloat3> curve{
                        next.nodes[from].worldPosition, next.nodes[to].worldPosition};
                    for (const auto capability : kGraphCapabilities) {
                        if (!HasCapability(capabilities, capability)) continue;
                        // Pedestrian travel is bidirectional even on a shared one-way vehicle lane.
                        if (!followsDirection && capability != ManagedLaneCapability::Pedestrians) continue;
                        ManagedGraphEdge edge;
                        // A short-link connector shares its interval with no
                        // ordinary travel edge, but carries its own tag anyway.
                        edge.id = connector ? Hash({2, segment.id,
                            lane.definitionLaneIndex, interval,
                            from < to ? 0ull : 1ull,
                            static_cast<std::uint64_t>(capability), 0xF5Aull}) :
                            Hash({2, segment.id,
                            lane.definitionLaneIndex, interval,
                            from < to ? 0ull : 1ull,
                            static_cast<std::uint64_t>(capability)});
                        edge.fromNodeIndex = from;
                        edge.toNodeIndex = to;
                        edge.kind = ManagedGraphEdgeKind::LaneTravel;
                        edge.network = NetworkForCapability(segment.network,
                            capability);
                        edge.capabilities = capability;
                        edge.segmentId = segment.id;
                        edge.laneId = lane.id;
                        edge.laneTrafficStateIndex = TrafficIndex(segment,
                            lane.definitionLaneIndex);
                        edge.lengthMeters = Distance(
                            next.nodes[from].worldPosition,
                            next.nodes[to].worldPosition);
                        edge.maximumSpeedKmh = lane.maximumSpeedKmh;
                        edge.baseTraversalCost = edge.lengthMeters;
                        edge.access = laneAccess;
                        edge.centerline = curve;
                        next.edges.push_back(std::move(edge));
                    }
                };
                std::sort(orderedNodes.begin(),orderedNodes.end());
                for (std::size_t i = 1; i < orderedNodes.size(); ++i) {
                    const auto [firstStation,increasingFrom] = orderedNodes[i-1];
                    const auto [lastStation,increasingTo] = orderedNodes[i];
                    if (firstStation == lastStation) {
                        // Two facing junction ports that met (or were clamped
                        // to meet) still need a lane body between them.
                        const auto a = portKeys.find(increasingFrom), b = portKeys.find(increasingTo);
                        if (a == portKeys.end() || b == portKeys.end()) continue;
                        std::uint32_t from = NoGraphIndex, to = NoGraphIndex;
                        if (facingPorts.contains({a->second, b->second})) {from = increasingFrom; to = increasingTo;}
                        else if (facingPorts.contains({b->second, a->second})) {from = increasingTo; to = increasingFrom;}
                        if (from == NoGraphIndex) continue;
                        const auto sample = static_cast<std::uint32_t>(firstStation);
                        addTravel(from, to, sample,
                            lane.direction == ManagedLaneDirection::AToB || lane.direction == ManagedLaneDirection::Both, true);
                        addTravel(to, from, sample,
                            lane.direction == ManagedLaneDirection::BToA || lane.direction == ManagedLaneDirection::Both, true);
                        if (report) ++report->shortLinkConnectors;
                        continue;
                    }
                    if (std::any_of(ranges.begin(),ranges.end(),[&](const auto& range) {
                            return range.first < lastStation && range.second > firstStation;
                        })) continue;
                    const auto sample = static_cast<std::uint32_t>(firstStation);
                    addTravel(increasingFrom, increasingTo, sample,
                        lane.direction == ManagedLaneDirection::AToB || lane.direction == ManagedLaneDirection::Both);
                    addTravel(increasingTo, increasingFrom, sample,
                        lane.direction == ManagedLaneDirection::BToA || lane.direction == ManagedLaneDirection::Both);
                }
            }
            if (retained && !duplicateOwners.contains(segment.id)) {
                auto chunk=traffic::MakeNavigationOwnedWithCleanup<SegmentGraphChunk>(ReclaimSegmentGraphChunk);
                chunk->source=segment; chunk->cutKey=std::move(key);
                chunk->nodes.assign(next.nodes.begin()+firstNode,next.nodes.end());
                chunk->edges.assign(next.edges.begin()+firstEdge,next.edges.end());
                for (auto& edge:chunk->edges) {
                    edge.fromNodeIndex-=static_cast<std::uint32_t>(firstNode);
                    edge.toNodeIndex-=static_cast<std::uint32_t>(firstNode);
                }
                for (auto i=laneNodes.lower_bound({segment.id,0,0,false});
                     i!=laneNodes.end() && std::get<0>(i->first)==segment.id; ++i)
                    chunk->laneNodes.emplace_back(i->first,i->second-static_cast<std::uint32_t>(firstNode));
                retained->segments.emplace(segment.id,std::move(chunk));
            }
        }

        // A junction movement needs a lane body on both sides (the validator
        // requires a same-capability LaneTravel into its source node and out of
        // its target node). Movements without one are skipped and counted, so
        // one inconsistent port never rejects the whole junction or graph.
        std::pmr::set<std::pair<std::uint32_t, std::uint64_t>> travelInto{&scratch}, travelOutOf{&scratch};
        for (const auto& edge : next.edges) if (edge.kind == ManagedGraphEdgeKind::LaneTravel) {
            travelInto.emplace(edge.toNodeIndex, static_cast<std::uint64_t>(edge.capabilities));
            travelOutOf.emplace(edge.fromNodeIndex, static_cast<std::uint64_t>(edge.capabilities));
        }
        // ---- Stage b: junctions, input order (P2) ----
        // Port ownership, movement edges and conflict zones are built into a
        // local stage and committed only on success. A failed junction reuses
        // its last good build when the arm signature matches; otherwise it is
        // dead-ended: no graph junction and free lane ends. A failure never
        // invents a connection.
        struct BuiltJunction {
            struct Port {std::uint32_t node{}; ManagedJunctionApproachId approach{}; bool crossing{}; LaneSampleKey key;};
            std::vector<Port> ports;
            // Final node indices; edgePorts names each edge's ports in `ports`.
            std::vector<ManagedGraphEdge> edges;
            std::vector<std::pair<std::uint32_t, std::uint32_t>> edgePorts;
            // Conflict zones by position in `edges`.
            std::vector<std::pair<ManagedGraphConflictZoneId, std::vector<std::uint32_t>>> zones;
            std::size_t skippedMovements{}, directionMismatches{}, conflictPairs{};
            bool transition{};
        };
        const auto buildJunction = [&](const ManagedJunction& junction, BuiltJunction& out) -> Failure {
            const bool transition = out.transition = IsManagedRoadTransition(junction);
            std::pmr::map<ApproachLaneKey, std::uint32_t> approachPorts{&scratch};
            // Enter/exit permission from the CURRENT lane direction at this
            // approach side, the same direction the lane travel edges use. The
            // port's captured travel can lag a lane-direction edit.
            std::pmr::map<ApproachLaneKey, ManagedEndpointTravel> currentTravel{&scratch};
            for (const auto& approach : junction.approaches) {
                const auto* road = findRoad(approach.segmentId);
                if (!road) continue; // its ports were skipped in J0
                for (const auto& port : approach.ports) {
                    if (skippedPorts.contains({approach.id, port.definitionLaneIndex})) continue;
                    const auto* lane = laneOf(*road, port.definitionLaneIndex);
                    if (!lane)
                        return {ManagedGraphBuildFailure::PortNodeMissing, approach.segmentId,
                            port.definitionLaneIndex};
                    currentTravel[{approach.id, port.definitionLaneIndex}] =
                        TravelAtSide(lane->direction, approach.segmentSide);
                    if (port.laneDirection != lane->direction) ++out.directionMismatches;
                    const auto key = portKey(approach, *lane);
                    const auto found = laneNodes.find(key);
                    if (found == laneNodes.end())
                        return {ManagedGraphBuildFailure::PortNodeMissing, approach.segmentId,
                            port.definitionLaneIndex};
                    const bool crossingNode = std::any_of(
                        junction.movements.begin(), junction.movements.end(),
                        [&](const auto& movement) {
                            if (movement.movement !=
                                ManagedEndpointMovement::Crossing) return false;
                            const auto matches = [&](const auto& reference) {
                                return reference.approachId == approach.id &&
                                    reference.definitionLaneIndex ==
                                        port.definitionLaneIndex;
                            };
                            return matches(movement.from) ||
                                matches(movement.to);
                        });
                    approachPorts[{approach.id, port.definitionLaneIndex}] =
                        static_cast<std::uint32_t>(out.ports.size());
                    out.ports.push_back({found->second, approach.id, crossingNode, key});
                }
            }
            for (const auto& movement : junction.movements) {
                const auto* fromPort = FindPort(junction, movement.from);
                const auto* toPort = FindPort(junction, movement.to);
                if (!fromPort || !toPort) return {ManagedGraphBuildFailure::MovementPortMissing};
                const auto fromApproach = std::find_if(
                    junction.approaches.begin(), junction.approaches.end(),
                    [&](const auto& approach) {
                        return approach.id == movement.from.approachId;
                    });
                if (fromApproach == junction.approaches.end())
                    return {ManagedGraphBuildFailure::MovementApproachMissing};
                const ApproachLaneKey fromKey{movement.from.approachId, movement.from.definitionLaneIndex};
                const ApproachLaneKey toKey{movement.to.approachId, movement.to.definitionLaneIndex};
                const auto* fromSegment = findRoad(fromApproach->segmentId);
                if (!fromSegment || skippedPorts.contains(fromKey) || skippedPorts.contains(toKey)) {
                    ++out.skippedMovements;
                    continue;
                }
                const auto from = approachPorts.find(fromKey);
                const auto to = approachPorts.find(toKey);
                if (from == approachPorts.end() || to == approachPorts.end())
                    return {ManagedGraphBuildFailure::MovementNodeMissing};
                const auto fromNode = out.ports[from->second].node, toNode = out.ports[to->second].node;
                const auto fromTravel = currentTravel.find(fromKey);
                const auto toTravel = currentTravel.find(toKey);
                const bool enters = fromTravel == currentTravel.end() || CanEnter(fromTravel->second);
                const bool exits = toTravel == currentTravel.end() || CanExit(toTravel->second);
                const SharedGraphVector<ManagedFloat3> movementCurve{movement.centerline};
                const ManagedGraphAccess movementAccess{
                    movement.supportedCategories, movement.allowedCategories};
                const auto movementCapabilities = RoutingCapabilities(movement.capabilities);
                for (const auto capability : kGraphCapabilities) {
                    if (!HasCapability(movementCapabilities, capability))
                        continue;
                    if (capability != ManagedLaneCapability::Pedestrians && (!enters || !exits)) continue;
                    const auto capabilityKey = static_cast<std::uint64_t>(capability);
                    if (!transition && (!travelInto.contains({fromNode, capabilityKey}) ||
                                        !travelOutOf.contains({toNode, capabilityKey}))) {
                        ++out.skippedMovements;
                        continue;
                    }
                    ManagedGraphEdge edge;
                    edge.id = Hash({3, junction.id, movement.id,
                        static_cast<std::uint64_t>(capability)});
                    edge.fromNodeIndex = fromNode;
                    edge.toNodeIndex = toNode;
                    edge.kind = transition ? ManagedGraphEdgeKind::EndpointContinuation : movement.movement ==
                            ManagedEndpointMovement::Crossing
                        ? ManagedGraphEdgeKind::Crossing
                        : ManagedGraphEdgeKind::JunctionMovement;
                    edge.movement = GraphMovement(movement.movement);
                    edge.network = NetworkForCapability(fromSegment->network,
                        capability);
                    edge.capabilities = capability;
                    edge.segmentId = fromApproach->segmentId;
                    edge.managedJunctionId = transition ? 0 : junction.id;
                    if (transition) edge.endpointId = junction.compatibilityEndpointId ?
                        junction.compatibilityEndpointId :
                        (fromApproach->segmentSide == ManagedEndpointSide::A ?
                            fromSegment->endpointAId : fromSegment->endpointBId);
                    edge.laneId = fromPort->laneId;
                    edge.junctionMovementId = transition ? 0 : movement.id;
                    edge.laneDrop = movement.laneDrop;  // JUNCTION_ROUND.md C4.2, also on a seam (transition)
                    edge.centerline = movementCurve;
                    edge.lengthMeters = 0.0f;
                    for (std::size_t point = 1;
                        point < edge.centerline.size(); ++point)
                        edge.lengthMeters += Distance(edge.centerline[point - 1],
                            edge.centerline[point]);
                    edge.baseTraversalCost = edge.lengthMeters;
                    edge.access = movementAccess;
                    out.edges.push_back(std::move(edge));
                    out.edgePorts.emplace_back(from->second, to->second);
                }
            }
            if (transition) return {}; // no intersection controller or conflict reservations
            for (std::uint32_t first = 0; first < out.edges.size(); ++first) {
                const auto& firstEdge = out.edges[first];
                for (std::uint32_t second = first + 1; second < out.edges.size(); ++second) {
                    const auto& secondEdge = out.edges[second];
                    ++out.conflictPairs;
                    if (firstEdge.junctionMovementId ==
                            secondEdge.junctionMovementId ||
                        (firstEdge.fromNodeIndex == secondEdge.toNodeIndex &&
                         firstEdge.toNodeIndex == secondEdge.fromNodeIndex) ||
                        !CurvesConflict(firstEdge, secondEdge)) continue;
                    out.zones.push_back({Hash({4, junction.id, firstEdge.id, secondEdge.id}), {first, second}});
                }
            }
            return {};
        };
        const auto emitJunction = [&](const ManagedGraphJunction& identity, const std::vector<std::uint32_t>& ports,
            const std::uint32_t base, const std::size_t edgeCount,
            const std::vector<std::pair<ManagedGraphConflictZoneId, std::vector<std::uint32_t>>>& zones) {
            ManagedGraphJunction graphJunction = identity;
            graphJunction.portNodeIndices = ports;
            for (std::uint32_t i = 0; i < edgeCount; ++i) graphJunction.movementEdgeIndices.push_back(base + i);
            for (const auto& [id, positions] : zones) {
                ManagedGraphConflictZone zone;
                zone.id = id;
                for (const auto position : positions) zone.conflictingEdgeIndices.push_back(base + position);
                graphJunction.conflictZones.push_back(std::move(zone));
            }
            std::sort(graphJunction.portNodeIndices.begin(),
                graphJunction.portNodeIndices.end());
            graphJunction.portNodeIndices.erase(std::unique(
                graphJunction.portNodeIndices.begin(),
                graphJunction.portNodeIndices.end()),
                graphJunction.portNodeIndices.end());
            next.junctions.push_back(std::move(graphJunction));
        };
        const auto junctionIdentity = [](const ManagedJunction& junction) {
            ManagedGraphJunction graphJunction;
            graphJunction.id = junction.id;
            graphJunction.managedJunctionId = junction.id;
            graphJunction.compatibilityEndpointId = junction.compatibilityEndpointId;
            graphJunction.movementIds.reserve(junction.movements.size());
            for (const auto& movement : junction.movements)
                graphJunction.movementIds.push_back(movement.id);
            return graphJunction;
        };
        const auto claimPort = [&](const std::uint32_t index, const ManagedJunctionApproachId approach,
            const bool crossing, const bool transition, const ManagedJunctionId junction) {
            auto& node = next.nodes[index];
            node.externalOwnerId = approach;
            // Segment-end identity does not make the endpoint the
            // junction's owner; interior cut nodes keep their zero key.
            node.managedJunctionId = transition ? 0 : junction;
            if (crossing) node.kind = ManagedGraphNodeKind::Crossing;
        };
        const auto commitJunction = [&](const ManagedJunction& junction, const BuiltJunction& out) {
            std::vector<std::uint32_t> ports;
            for (const auto& port : out.ports) {
                claimPort(port.node, port.approach, port.crossing, out.transition, junction.id);
                ports.push_back(port.node);
            }
            const auto base = static_cast<std::uint32_t>(next.edges.size());
            for (const auto& edge : out.edges) next.edges.push_back(edge);
            work.junctionConflictPairs += out.conflictPairs;
            if (!out.transition) emitJunction(junctionIdentity(junction), ports, base, out.edges.size(), out.zones);
        };
        // Reuse: stored ports and edges resolved by lane-sample key and node
        // id; anything unresolved, already owned or without its lane travel
        // refuses the whole reuse.
        const auto applyStored = [&](const ManagedJunction& junction, const ManagedGraphLastGoodJunction& stored) {
            const auto& graph = *stored.graph;
            const auto resolve = [&](const LaneSampleKey& key, const ManagedGraphNodeId id) {
                const auto found = laneNodes.find(key);
                return found != laneNodes.end() && next.nodes[found->second].id == id ? found->second : NoGraphIndex;
            };
            std::vector<std::uint32_t> ports;
            for (const auto& port : graph.ports) {
                const auto node = resolve(port.key, port.id);
                if (node == NoGraphIndex || next.nodes[node].externalOwnerId || next.nodes[node].managedJunctionId)
                    return false;
                ports.push_back(node);
            }
            std::vector<ManagedGraphEdge> edges;
            for (const auto& item : graph.edges) {
                const auto from = resolve(item.from, item.fromId), to = resolve(item.to, item.toId);
                if (from == NoGraphIndex || to == NoGraphIndex) return false;
                const auto capability = static_cast<std::uint64_t>(item.edge.capabilities);
                if (!graph.transition && (!travelInto.contains({from, capability}) ||
                                          !travelOutOf.contains({to, capability}))) return false;
                auto edge = item.edge;
                edge.fromNodeIndex = from;
                edge.toNodeIndex = to;
                edges.push_back(std::move(edge));
            }
            for (std::size_t i = 0; i < ports.size(); ++i)
                claimPort(ports[i], graph.ports[i].approach, graph.ports[i].crossing, graph.transition, junction.id);
            const auto base = static_cast<std::uint32_t>(next.edges.size());
            for (auto& edge : edges) next.edges.push_back(std::move(edge));
            if (!graph.transition) emitJunction(graph.junction, ports, base, graph.edges.size(), graph.zones);
            return true;
        };
        std::vector<std::pair<ManagedJunctionId, ManagedGraphLastGoodPtr>> lastGoodOut;
        const auto storeLastGood = [&](const ManagedJunction& junction, JunctionWork& w, const BuiltJunction& out) {
            auto graph = std::make_shared<ManagedGraphLastGoodJunction::Graph>();
            graph->stage = std::move(w.stage);
            graph->transition = out.transition;
            for (const auto& port : out.ports)
                graph->ports.push_back({port.key, next.nodes[port.node].id, port.approach, port.crossing});
            for (std::size_t i = 0; i < out.edges.size(); ++i) {
                const auto& from = out.ports[out.edgePorts[i].first];
                const auto& to = out.ports[out.edgePorts[i].second];
                graph->edges.push_back({out.edges[i], from.key, to.key, next.nodes[from.node].id, next.nodes[to.node].id});
            }
            graph->zones = out.zones;
            graph->junction = junctionIdentity(junction);
            auto entry = std::make_shared<ManagedGraphLastGoodJunction>();
            entry->record = junction;
            entry->armSignature = ArmSignature(junction, findRoad);
            entry->graph = std::move(graph);
            lastGoodOut.emplace_back(junction.id, std::move(entry));
        };
        // A dead-ended junction's lanes stay free nodes: pedestrian connectivity
        // between road ends comes only from derived junctions (P7).
        for (std::size_t index = 0; index < junctions.junctions.size(); ++index) {
            const auto& junction = junctions.junctions[index];
            auto& w = junctionWork[index];
            if (w.phase == Phase::Duplicate || w.phase == Phase::Dead) continue;
            if (w.phase == Phase::Reuse) {
                if (!applyStored(junction, *w.reuse)) w.phase = Phase::Dead;
                continue;
            }
            BuiltJunction out;
            const auto failure = buildJunction(junction, out);
            if (failure.code != ManagedGraphBuildFailure::None) {
                w.degraded = false; w.hasIssue = false; w.skippedPorts = 0;
                noteIssue(w, failure.code, failure.segmentId, failure.laneIndex);
                const auto* stored = storedFor(junction);
                w.phase = stored && applyStored(junction, *stored) ? Phase::Reuse : Phase::Dead;
                continue;
            }
            commitJunction(junction, out);
            if (out.skippedMovements) {
                w.degraded = true;
                noteIssue(w, ManagedGraphBuildFailure::MovementNodeMissing);
            }
            if (report) {
                report->skippedJunctionPorts += w.skippedPorts;
                report->skippedMovements += out.skippedMovements;
                report->portDirectionMismatches += out.directionMismatches;
                if (out.skippedMovements) noteJunction(report->skippedMovementJunctions, junction.id);
                if (out.directionMismatches) noteJunction(report->directionMismatchJunctions, junction.id);
                storeLastGood(junction, w, out);
            }
            w.phase = Phase::Built;
        }

        // Lane attachments of every captured connector, recorded while the
        // owning segment is still in hand. Passage ports reuse exactly the
        // lane endpoint the entrance loop resolved.
        std::pmr::map<std::pair<void*,std::uint32_t>,PassageConnector> entrancePassage{&scratch};
        for (const auto& entrance : buildings) {
            next.buildingEntrances.push_back(entrance);
            ManagedGraphNode node;
            node.id=Hash({5,reinterpret_cast<std::uintptr_t>(entrance.building),entrance.connectorIndex});
            node.kind=ManagedGraphNodeKind::BuildingEntrance;
            node.worldPosition=entrance.position;
            node.segmentId=entrance.segmentId;
            node.endpointId=entrance.endpointId;
            node.buildingEntranceIndex=static_cast<std::uint32_t>(next.buildingEntrances.size()-1);
            const auto buildingNode=addNode(node);
            auto& connector=entrancePassage[{entrance.building,entrance.connectorIndex}];
            connector.position=entrance.position;
            connector.segmentId=entrance.segmentId;
            connector.endpointId=entrance.endpointId;
            const auto* segment = findRoad(entrance.segmentId);
            const auto noteEntrance=[&](const ManagedGraphEntranceIssue issue) {
                if (!report) return;
                report->entrances.push_back({entrance.segmentId,entrance.endpointId,
                    entrance.connectorIndex,issue,entrance.position});
            };
            // Footpath records can exist before managed lane content does. Keep
            // their entrance data; never invent a lane or nearest-road connection.
            // A dropped road counts as absent: its entrance node stays, unbound.
            if (!segment) {noteEntrance(ManagedGraphEntranceIssue::SegmentAbsent);continue;}
            const bool start=entrance.side==ManagedEndpointSide::A;
            bool eligibleLane{},laneEnd{},attached{},farConnector{};
            const auto arcsBefore=next.edges.size();
            for (const auto& lane : segment->content->lanes) {
                if (HasFeature(lane.features,ManagedLaneFeature::Divider)) continue;
                const ManagedGraphAccess laneAccess{lane.supports,lane.allowedLongitudinal};
                for (const auto capability : {ManagedLaneCapability::RoadVehicles,
                                              ManagedLaneCapability::Pedestrians}) {
                const bool pedestrian=capability==ManagedLaneCapability::Pedestrians;
                if (entrance.connectorKind==2 && !pedestrian) continue;
                if (pedestrian && entrance.connectorKind!=0 && entrance.connectorKind!=2) continue;
                if (!HasCapability(capabilitiesOf(lane),capability) ||
                    lane.supports.empty() || lane.allowedLongitudinal.empty()) continue;
                eligibleLane=true;
                const auto sample=start ? 0u : static_cast<std::uint32_t>(lane.centerline.size()-1);
                auto port=laneNodes.find({segment->id,lane.definitionLaneIndex,sample,false});
                if (port==laneNodes.end()) {
                    // The end sample lies inside a junction cut range: attach
                    // to the nearest surviving node of the same lane instead
                    // of leaving the building without access.
                    const auto& end=lane.centerline[sample];
                    float best=std::numeric_limits<float>::infinity();
                    for (auto i=laneNodes.lower_bound({segment->id,lane.definitionLaneIndex,0u,false});
                         i!=laneNodes.end() && std::get<0>(i->first)==segment->id &&
                         std::get<1>(i->first)==lane.definitionLaneIndex; ++i) {
                        const float distance=Distance(next.nodes[i->second].worldPosition,end);
                        if (distance<best) {best=distance;port=i;}
                    }
                    if (port==laneNodes.end()) continue;
                    if (!attached) noteEntrance(ManagedGraphEntranceIssue::AttachedNearestNode);
                    attached=true;
                }
                laneEnd=true;
                const auto toward=start ? ManagedLaneDirection::BToA : ManagedLaneDirection::AToB;
                const auto away=start ? ManagedLaneDirection::AToB : ManagedLaneDirection::BToA;
                // Passage ports attach to this same lane endpoint. Pedestrians
                // obey only road-footpath eligibility, never the vehicle
                // one-way flag; vehicle transit additionally requires the
                // connector's own input/output flag and the lane's direction.
                PassageAttachment attachment;
                attachment.laneNode=port->second;
                attachment.laneId=lane.id;
                attachment.access=laneAccess;
                attachment.network=NetworkForCapability(segment->network,capability);
                attachment.maximumSpeedKmh=lane.maximumSpeedKmh;
                attachment.laneTrafficStateIndex=TrafficIndex(*segment,lane.definitionLaneIndex);
                if (pedestrian) {
                    attachment.pedestrians=true;
                    attachment.entering=attachment.leaving=true;
                } else {
                    attachment.vehicles=true;
                    attachment.entering=entrance.inputEnabled&&
                        (lane.direction==toward||lane.direction==ManagedLaneDirection::Both);
                    attachment.leaving=entrance.outputEnabled&&
                        (lane.direction==away||lane.direction==ManagedLaneDirection::Both);
                }
                if (attachment.entering||attachment.leaving) connector.lanes.push_back(attachment);
                const auto link=[&](bool entering) {
                    std::uint32_t accessNode=buildingNode;
                    if (!pedestrian) {
                        ManagedGraphNode roadNode=node;
                        roadNode.id=Hash({5,node.id,lane.id,entering ? 1ull : 0ull});
                        // A work object's deliveries stop at the road end its
                        // connector is bound to, however far away the site is
                        // (DDR29 2026-10-23: conveyor demolitions 10-92 m off;
                        // long electricity lines reach hundreds of metres).
                        roadNode.worldPosition=entrance.workObject ? next.nodes[port->second].worldPosition :
                            BuildingRoadPort(entrance,next.nodes[port->second].worldPosition,entering);
                        if (!entrance.workObject &&
                            Distance(roadNode.worldPosition,entrance.position)>MaxEntranceNodeOffset) {
                            farConnector=true;
                            return;
                        }
                        accessNode=addNode(roadNode);
                    }
                    ManagedGraphEdge edge;
                    edge.id=Hash({6,node.id,lane.id,entering ? 1ull : 0ull});
                    if (pedestrian && entrance.connectorKind==0)
                        edge.id=Hash({6,node.id,lane.id,entering ? 1ull : 0ull,2});
                    edge.kind=ManagedGraphEdgeKind::BuildingAccess;
                    edge.fromNodeIndex=entering ? port->second : accessNode;
                    edge.toNodeIndex=entering ? accessNode : port->second;
                    edge.network=NetworkForCapability(segment->network,capability);
                    edge.capabilities=capability;
                    edge.segmentId=segment->id;
                    edge.endpointId=entrance.endpointId;
                    edge.laneId=lane.id;
                    edge.maximumSpeedKmh=lane.maximumSpeedKmh;
                    edge.laneTrafficStateIndex=TrafficIndex(*segment,lane.definitionLaneIndex);
                    edge.access=laneAccess;
                    edge.centerline={next.nodes[edge.fromNodeIndex].worldPosition,
                        next.nodes[edge.toNodeIndex].worldPosition};
                    edge.lengthMeters=Distance(edge.centerline.front(),edge.centerline.back());
                    edge.baseTraversalCost=edge.lengthMeters;
                    next.edges.push_back(std::move(edge));
                };
                if ((pedestrian || entrance.inputEnabled) &&
                    (pedestrian || lane.direction==toward || lane.direction==ManagedLaneDirection::Both)) link(true);
                // Pedestrian entrances are destinations; vehicle flags do not
                // establish pedestrian departures (user's current graph policy).
                if (!pedestrian && entrance.outputEnabled &&
                    (lane.direction==away || lane.direction==ManagedLaneDirection::Both)) link(false);
                }
            }
            if (farConnector) noteEntrance(ManagedGraphEntranceIssue::ConnectorFarFromLane);
            if (next.edges.size()==arcsBefore)
                noteEntrance(!eligibleLane ? ManagedGraphEntranceIssue::NoEligibleLane :
                    !laneEnd ? ManagedGraphEntranceIssue::LaneEndMissing :
                    ManagedGraphEntranceIssue::DirectionBlocked);
        }
        // Captured passages join dedicated directional entry/exit ports instead
        // of the terminal building entrances. An actor on an attached lane
        // enters the entry port, crosses the captured interior and leaves onto
        // the far lane, so a gate is traversable without any arrival-state
        // exception for ordinary destination entrances. An entry port never
        // links back to the lane it received from, so no lane -> entry -> lane
        // shortcut exists.
        std::pmr::map<std::tuple<std::uint64_t,std::uint64_t,std::uint32_t,std::uint32_t,bool,
            ManagedGraphNodeKind>,std::uint32_t> passagePorts{&scratch};
        const auto passagePort=[&](const PassageConnector& connector,
            const std::uint64_t buildingId,const std::uint64_t worldGeneration,
            const std::uint32_t from,const std::uint32_t to,const bool reverse,
            const ManagedGraphNodeKind kind) {
            const auto key=std::make_tuple(buildingId,worldGeneration,from,to,reverse,kind);
            if (const auto found=passagePorts.find(key);found!=passagePorts.end())
                return found->second;
            ManagedGraphNode node;
            node.id=Hash({8,buildingId,worldGeneration,from,to,reverse ? 1ull : 0ull,
                kind==ManagedGraphNodeKind::PassageEntry ? 1ull : 2ull});
            node.kind=kind;
            node.worldPosition=connector.position;
            node.segmentId=connector.segmentId;
            node.endpointId=connector.endpointId;
            const auto index=addNode(node);
            passagePorts.emplace(key,index);
            return index;
        };
        for (const auto& passage : passages) {
            // A passage without the owning building's managed identity cannot
            // survive address reuse, so it is rejected rather than hashed by
            // pointer.
            if (!passage.buildingId || !passage.worldGeneration) continue;
            const auto entry = entrancePassage.find({passage.building, passage.entryIndex});
            const auto exit = entrancePassage.find({passage.building, passage.exitIndex});
            if (entry == entrancePassage.end() || exit == entrancePassage.end()) continue;
            const bool walking = passage.pedestrians && passage.centerline.size() >= 2;
            const bool drivingForward =
                passage.vehicles && passage.vehicleCenterline.size() >= 2;
            const bool drivingReverse =
                passage.vehiclesReverse && passage.vehicleCenterlineReverse.size() >= 2;
            if (!walking && !drivingForward && !drivingReverse) continue;
            const auto hasPedestrian=[&](const PassageConnector& connector) {
                return std::any_of(connector.lanes.begin(),connector.lanes.end(),
                    [](const auto& a) {return a.pedestrians;});
            };
            const auto hasEntryVehicle=[&](const PassageConnector& connector) {
                return std::any_of(connector.lanes.begin(),connector.lanes.end(),
                    [](const auto& a) {return a.vehicles && a.entering;});
            };
            const auto hasExitVehicle=[&](const PassageConnector& connector) {
                return std::any_of(connector.lanes.begin(),connector.lanes.end(),
                    [](const auto& a) {return a.vehicles && a.leaving;});
            };
            // Each mode is admitted independently. A captured pedestrian
            // interior whose external lanes do not admit pedestrians must not
            // remove a perfectly valid vehicle passage, and vice versa, so the
            // per-mode attachment test lives inside each branch below.
            const bool walkAttached = walking &&
                hasPedestrian(entry->second) && hasPedestrian(exit->second);
            const auto mergeAccess=[](ManagedGraphAccess& access,const ManagedGraphAccess& source) {
                for(const auto value:source.supports)
                    if(std::find(access.supports.begin(),access.supports.end(),value)==
                        access.supports.end())access.supports.push_back(value);
                for(const auto value:source.allowed)
                    if(std::find(access.allowed.begin(),access.allowed.end(),value)==
                        access.allowed.end())access.allowed.push_back(value);
            };
            // A captured interior carries geometry only, so its usable speed is
            // the fastest attached lane of the same mode. Both ends contribute.
            const auto laneSpeed=[&](const PassageConnector& connector,const bool vehicles) {
                float speed=0;
                for(const auto& a:connector.lanes)
                    if(vehicles?a.vehicles:a.pedestrians)
                        speed=std::max(speed,a.maximumSpeedKmh);
                return speed;
            };
            for (const bool reverse : {false, true}) {
                const auto& from = reverse ? exit->second : entry->second;
                const auto& to = reverse ? entry->second : exit->second;
                const auto forward = reverse ? passage.exitIndex : passage.entryIndex;
                const auto backward = reverse ? passage.entryIndex : passage.exitIndex;
                const auto entryPort=passagePort(from,passage.buildingId,passage.worldGeneration,
                    forward,backward,reverse,ManagedGraphNodeKind::PassageEntry);
                const auto exitPort=passagePort(to,passage.buildingId,passage.worldGeneration,
                    forward,backward,reverse,ManagedGraphNodeKind::PassageExit);
                const auto interior=[&](const ManagedGraphAccess& access,
                    const ManagedLaneCapability capability,
                    const float maximumSpeedKmh,
                    const std::vector<ManagedFloat3>& line) {
                    // A passage whose ends admit no category, or whose captured
                    // centreline is degenerate, is unusable; omit it rather
                    // than publishing a dead edge.
                    if (access.supports.empty()||access.allowed.empty()||line.size()<2||
                        !(maximumSpeedKmh>0)) return false;
                    ManagedGraphEdge edge;
                    edge.id=Hash({7,passage.buildingId,passage.worldGeneration,forward,backward,
                        capability==ManagedLaneCapability::RoadVehicles ? 1ull : 0ull});
                    edge.kind=ManagedGraphEdgeKind::BuildingPassage;
                    edge.fromNodeIndex=entryPort;edge.toNodeIndex=exitPort;
                    edge.capabilities=capability;
                    edge.network=capability==ManagedLaneCapability::RoadVehicles ?
                        ManagedTrafficNetworkKind::Road : ManagedTrafficNetworkKind::Footpath;
                    // The traversed connector's endpoint identity carries the
                    // native restrictions that govern this end of the passage.
                    edge.endpointId=from.endpointId;
                    edge.destinationEndpointId=to.endpointId;
                    edge.access=access;
                    // The captured interior carries geometry only; its usable
                    // speed is bounded by the fastest attached lane of the same
                    // mode. A passage with no positive attached speed is omitted
                    // (fail closed) rather than published as an impassable or
                    // infinitely cheap arc.
                    edge.maximumSpeedKmh=maximumSpeedKmh;
                    edge.centerline.assign(line.begin(),line.end());
                    for(std::size_t i=1;i<edge.centerline.size();++i)
                        edge.lengthMeters+=Distance(edge.centerline[i-1],edge.centerline[i]);
                    if (!(edge.lengthMeters>0)) return false;
                    edge.baseTraversalCost=edge.lengthMeters;
                    edge.passageBuildingId=passage.buildingId;
                    edge.passageWorldGeneration=passage.worldGeneration;
                    edge.passageEntryIndex=forward;
                    edge.passageExitIndex=backward;
                    edge.passageWires=passage.passageWires;
                    next.edges.push_back(std::move(edge));
                    return true;
                };
                const auto approach=[&](const std::uint32_t port,const PassageConnector& owner,
                    const PassageAttachment& attachment,const bool entering) {
                    ManagedGraphEdge edge;
                    edge.id=Hash({9,passage.buildingId,passage.worldGeneration,forward,backward,
                        attachment.laneId,entering ? 1ull : 0ull,
                        attachment.vehicles ? 1ull : 2ull});
                    edge.kind=ManagedGraphEdgeKind::PassageApproach;
                    edge.fromNodeIndex=entering ? attachment.laneNode : port;
                    edge.toNodeIndex=entering ? port : attachment.laneNode;
                    edge.network=attachment.network;
                    edge.capabilities=attachment.vehicles ? ManagedLaneCapability::RoadVehicles :
                        ManagedLaneCapability::Pedestrians;
                    edge.segmentId=owner.segmentId;
                    edge.endpointId=owner.endpointId;
                    edge.laneId=attachment.laneId;
                    edge.maximumSpeedKmh=attachment.maximumSpeedKmh;
                    edge.laneTrafficStateIndex=attachment.laneTrafficStateIndex;
                    edge.access=attachment.access;
                    edge.centerline={next.nodes[edge.fromNodeIndex].worldPosition,
                        next.nodes[edge.toNodeIndex].worldPosition};
                    edge.lengthMeters=Distance(edge.centerline.front(),edge.centerline.back());
                    edge.baseTraversalCost=edge.lengthMeters;
                    next.edges.push_back(std::move(edge));
                };
                if (walkAttached) {
                    ManagedGraphAccess access;
                    for(const auto& a:from.lanes)if(a.pedestrians)mergeAccess(access,a.access);
                    for(const auto& a:to.lanes)if(a.pedestrians)mergeAccess(access,a.access);
                    std::vector<ManagedFloat3> line(passage.centerline.begin(),passage.centerline.end());
                    if (reverse) std::reverse(line.begin(),line.end());
                    if (interior(access,ManagedLaneCapability::Pedestrians,
                            std::max(laneSpeed(from,false),laneSpeed(to,false)),line)) {
                        for(const auto& a:from.lanes)if(a.pedestrians)approach(entryPort,from,a,true);
                        for(const auto& a:to.lanes)if(a.pedestrians)approach(exitPort,to,a,false);
                    }
                }
                // Each direction uses its own captured interior. Reversing the
                // forward line would put both directions on one physical side,
                // which is exactly what the native `+`/`-` branches avoid.
                const bool driving = reverse ? drivingReverse : drivingForward;
                if (driving) {
                    // Each direction is admitted independently: a gate may
                    // accept vehicles from one road and not the other, which is
                    // exactly what the connector input/output flags and the
                    // lane directions describe.
                    if (hasEntryVehicle(from) && hasExitVehicle(to)) {
                        ManagedGraphAccess access;
                        for(const auto& a:from.lanes)if(a.vehicles)mergeAccess(access,a.access);
                        for(const auto& a:to.lanes)if(a.vehicles)mergeAccess(access,a.access);
                        const auto& source = reverse ? passage.vehicleCenterlineReverse
                                                     : passage.vehicleCenterline;
                        std::vector<ManagedFloat3> line(source.begin(), source.end());
                        if (interior(access,ManagedLaneCapability::RoadVehicles,
                                std::max(laneSpeed(from,true),laneSpeed(to,true)),line)) {
                            for(const auto& a:from.lanes)if(a.vehicles&&a.entering)
                                approach(entryPort,from,a,true);
                            for(const auto& a:to.lanes)if(a.vehicles&&a.leaving)
                                approach(exitPort,to,a,false);
                        }
                    }
                }
            }
        }
        BuildAdjacency(next.nodes.size(), next.edges, false,
            next.outgoingOffsets, next.outgoingEdges);
        BuildAdjacency(next.nodes.size(), next.edges, true,
            next.incomingOffsets, next.incomingEdges);
        // Per-record report (P2): every input junction's status, one issue per
        // dropped road or non-Ok junction, dropped ids and last-good entries.
        if (report) {
            for (std::size_t index = 0; index < junctions.junctions.size(); ++index) {
                const auto& junction = junctions.junctions[index];
                const auto& w = junctionWork[index];
                auto status = w.degraded ? ManagedGraphJunctionStatus::Degraded : ManagedGraphJunctionStatus::Ok;
                if (w.phase == Phase::Reuse) status = ManagedGraphJunctionStatus::ReusedLastGood;
                else if (w.phase == Phase::Dead || w.phase == Phase::Duplicate)
                    status = ManagedGraphJunctionStatus::DeadEndedByFailure;
                if (junction.id && w.phase != Phase::Duplicate) report->junctionStatus.emplace_back(junction.id, status);
                if (status == ManagedGraphJunctionStatus::Ok) continue;
                ManagedGraphBuildIssue issue;
                issue.kind = ManagedGraphRecordKind::Junction;
                issue.status = status;
                issue.failure = w.failure;
                issue.segmentId = w.segmentId;
                issue.laneIndex = w.laneIndex;
                issue.junctionId = junction.id;
                for (const auto& approach : junction.approaches) if (FinitePoint(approach.physicalOrigin)) {
                    issue.position = approach.physicalOrigin; issue.hasPosition = true; break;
                }
                issues.push_back(issue);
            }
            std::sort(report->junctionStatus.begin(), report->junctionStatus.end(),
                [](const auto& a, const auto& b) {return a.first < b.first;});
            const auto issueId = [](const ManagedGraphBuildIssue& issue) {
                return issue.kind == ManagedGraphRecordKind::Segment ? issue.segmentId : issue.junctionId;
            };
            std::stable_sort(issues.begin(), issues.end(), [&](const auto& a, const auto& b) {
                return std::pair{a.kind, issueId(a)} < std::pair{b.kind, issueId(b)};
            });
            constexpr std::size_t MaxIssues = 256;
            if (issues.size() > MaxIssues) {
                report->issuesSuppressed = issues.size() - MaxIssues;
                issues.resize(MaxIssues);
            }
            report->issues = std::move(issues);
            report->droppedSegments.assign(dropped.begin(), dropped.end());
            std::sort(lastGoodOut.begin(), lastGoodOut.end(),
                [](const auto& a, const auto& b) {return a.first < b.first;});
            report->lastGood = std::move(lastGoodOut);
            // P10 (G4, OD-8), counters only. Mirrors network_model.h MinimumBodyMeters
            // and BackwardStationMeters (this file includes no road_builder header).
            constexpr float ShortArcMeters = 0.5f, IdentityArcMeters = 0.01f, BackwardMeters = 0.01f;
            std::size_t shortArcs{}, backwardStations{}, degenerateMovements{}, uturnEdges{};
            for (const auto& edge : next.edges) {
                const bool curve = edge.kind == ManagedGraphEdgeKind::JunctionMovement ||
                    edge.kind == ManagedGraphEdgeKind::Crossing ||
                    edge.kind == ManagedGraphEdgeKind::EndpointContinuation;
                const bool uturn = edge.kind == ManagedGraphEdgeKind::JunctionMovement &&
                    edge.movement == ManagedGraphMovement::UTurn;
                if (uturn) ++uturnEdges;
                if (curve && edge.centerline.size() < 2) ++degenerateMovements;
                if (std::isfinite(edge.lengthMeters) && edge.lengthMeters > IdentityArcMeters &&
                    edge.lengthMeters < ShortArcMeters) ++shortArcs;
                if (uturn || edge.centerline.size() < 2) continue;
                const auto& first = edge.centerline[0];
                const auto& last = edge.centerline[edge.centerline.size() - 1];
                const float chord = Distance(first, last);
                if (!std::isfinite(chord) || chord <= IdentityArcMeters) continue;
                const ManagedFloat3 along{(last.x - first.x) / chord, (last.y - first.y) / chord,
                    (last.z - first.z) / chord};
                for (std::size_t point = 1; point < edge.centerline.size(); ++point) {
                    const auto& a = edge.centerline[point - 1];
                    const auto& b = edge.centerline[point];
                    if ((b.x - a.x) * along.x + (b.y - a.y) * along.y + (b.z - a.z) * along.z < -BackwardMeters)
                        ++backwardStations;
                }
            }
            report->shortArcs = shortArcs;
            report->backwardStations = backwardStations;
            report->degenerateMovements = degenerateMovements;
            report->uturnEdges = uturnEdges;
        }
        // A cross-record fault passes every per-record check; carry the
        // validator's named check and records so recovery can act on them.
        ManagedGraphValidationIssue invalid;
        if (!ValidateManagedTrafficGraph(next, &invalid)) {
            if (report) report->validation = invalid;
            return fail(ManagedGraphBuildFailure::InvalidGraph, invalid.segmentId, NoGraphIndex,
                invalid.managedJunctionId);
        }
        work.nodesAssembled=next.nodes.size(); work.edgesAssembled=next.edges.size();
        output = std::move(next);
        if (cache) cache->state=std::move(retained);
        if (stats) *stats=work;
        return true;
    } catch (...) {
        // The cache is optional. Release it and retry the reference path once
        // if cache construction/copying ran out of resources.
        if (cache) {cache->state.reset();return BuildManagedTrafficGraph(segments,junctions,revision,output,buildings,nullptr,stats,passages,report,lastGood);}
        if (report) report->failure = ManagedGraphBuildFailure::Exception;
        return false;
    }
}

bool ValidateManagedTrafficGraph(const ManagedTrafficGraph& graph) noexcept {
    return ValidateManagedTrafficGraph(graph, nullptr);
}

bool ValidateManagedTrafficGraph(const ManagedTrafficGraph& graph,
    ManagedGraphValidationIssue* const issue) noexcept {
    if (issue) *issue = {};
    // Diagnostics only (2026-10-10): every rejection names its check and the
    // records at hand, the first rejection wins. Notes never allocate and never
    // change the verdict. Main fills the offending record's identity, Detail
    // only its index/kind/position, Other the second party.
    enum class Note {Main, Detail, Other};
    const auto open=[&] {return issue && !issue->check;};
    const auto reject=[&](const char* check) {
        if (open()) issue->check=check;
        return false;
    };
    const auto at=[&](const ManagedFloat3& p) {
        if (open() && !issue->hasPosition && std::isfinite(p.x) && std::isfinite(p.y) && std::isfinite(p.z)) {
            issue->position=p; issue->hasPosition=true;
        }
    };
    // The entrance record behind a building node, or behind a passage port
    // (same end point and exact connector position). Failure path only.
    const auto entranceOf=[&](const ManagedGraphNode& node) -> std::size_t {
        if (node.buildingEntranceIndex!=NoGraphIndex)
            return graph.buildingEntrances.Live(node.buildingEntranceIndex) ? node.buildingEntranceIndex : NoGraphIndex;
        if (node.kind!=ManagedGraphNodeKind::PassageEntry && node.kind!=ManagedGraphNodeKind::PassageExit) return NoGraphIndex;
        std::size_t found=NoGraphIndex;
        graph.buildingEntrances.ForEachLive([&](const auto slot,const auto& entrance) {
            if (found==NoGraphIndex && entrance.endpointId==node.endpointId &&
                Distance(entrance.position,node.worldPosition)<.0001f) found=slot;
        });
        return found;
    };
    const auto noteEntrance=[&](const std::size_t index,const Note note) {
        if (!open()) return;
        auto& slot=note==Note::Other ? issue->otherIndex : issue->entranceIndex;
        slot=static_cast<std::uint32_t>(index);
        if (!graph.buildingEntrances.Live(index)) return;
        const auto& e=graph.buildingEntrances[index];
        if (note==Note::Other) {
            issue->otherBuilding=e.building; issue->otherConnectorIndex=e.connectorIndex;
            issue->otherSegmentId=e.segmentId;
            return;
        }
        issue->building=e.building; issue->connectorIndex=e.connectorIndex;
        if (!issue->segmentId) issue->segmentId=e.segmentId;
        if (!issue->endpointId) issue->endpointId=e.endpointId;
        at(e.position);
    };
    const auto noteNode=[&](const std::size_t index,const Note note) {
        if (!open()) return;
        auto& slot=note==Note::Other ? issue->otherIndex : issue->nodeIndex;
        slot=static_cast<std::uint32_t>(index);
        if (!graph.nodes.Live(index)) return;
        const auto& n=graph.nodes[index];
        const auto entrance=entranceOf(n);
        const auto* e=entrance==NoGraphIndex ? nullptr : &graph.buildingEntrances[entrance];
        if (note==Note::Other) {
            issue->otherSegmentId=n.segmentId; issue->otherJunctionId=n.managedJunctionId;
            if (e) {issue->otherBuilding=e->building; issue->otherConnectorIndex=e->connectorIndex;}
            return;
        }
        issue->nodeId=n.id; issue->nodeKind=n.kind;
        if (note==Note::Main) {
            if (!issue->segmentId) issue->segmentId=n.segmentId;
            if (!issue->laneId) issue->laneId=n.laneId;
            if (!issue->managedJunctionId) issue->managedJunctionId=n.managedJunctionId;
            if (!issue->endpointId) issue->endpointId=n.endpointId;
            if (e && !issue->building) {issue->building=e->building; issue->connectorIndex=e->connectorIndex;}
        }
        at(n.worldPosition);
    };
    const auto noteEdge=[&](const std::size_t index,const Note note) {
        if (!open()) return;
        auto& slot=note==Note::Other ? issue->otherIndex : issue->edgeIndex;
        slot=static_cast<std::uint32_t>(index);
        if (!graph.edges.Live(index)) return;
        const auto& e=graph.edges[index];
        if (note==Note::Other) {
            issue->otherSegmentId=e.segmentId; issue->otherJunctionId=e.managedJunctionId;
            return;
        }
        issue->edgeId=e.id; issue->edgeKind=e.kind;
        if (note==Note::Main) {
            issue->segmentId=e.segmentId; issue->laneId=e.laneId;
            issue->managedJunctionId=e.managedJunctionId; issue->endpointId=e.endpointId;
            // An access or passage arc also names its building entrance.
            for (const auto node : {e.fromNodeIndex,e.toNodeIndex}) {
                if (!graph.nodes.Live(node)) continue;
                const auto entrance=entranceOf(graph.nodes[node]);
                if (entrance==NoGraphIndex) continue;
                issue->building=graph.buildingEntrances[entrance].building;
                issue->connectorIndex=graph.buildingEntrances[entrance].connectorIndex;
                break;
            }
        }
        if (!e.centerline.empty()) at(e.centerline.front());
        else if (graph.nodes.Live(e.fromNodeIndex)) at(graph.nodes[e.fromNodeIndex].worldPosition);
    };
    const auto noteJunction=[&](const ManagedGraphJunction& junction) {
        if (!open()) return;
        issue->managedJunctionId=junction.managedJunctionId ? junction.managedJunctionId : junction.id;
        if (!issue->endpointId) issue->endpointId=junction.compatibilityEndpointId;
        for (const auto node : junction.portNodeIndices) if (graph.nodes.Live(node)) {
            if (!issue->segmentId) issue->segmentId=graph.nodes[node].segmentId;
            at(graph.nodes[node].worldPosition);
            break;
        }
    };
    try {
        if(graph.nodes.size()>=NoGraphIndex||graph.edges.size()>=NoGraphIndex)return reject("graph_too_large");
        if(graph.sectioned) {
            // Published section graphs have exactly one adjacency authority.
            if(!graph.outgoingOffsets.empty()||!graph.incomingOffsets.empty()||
                !graph.outgoingEdges.empty()||!graph.incomingEdges.empty())return reject("sectioned_flat_adjacency");
        } else {
            if (graph.nodes.LiveSize()!=graph.nodes.size()||graph.edges.LiveSize()!=graph.edges.size()||
                graph.junctions.LiveSize()!=graph.junctions.size()||
                graph.buildingEntrances.LiveSize()!=graph.buildingEntrances.size()) return reject("flat_sparse_records");
            if (graph.outgoingOffsets.size() != graph.nodes.size() + 1 ||
                graph.incomingOffsets.size() != graph.nodes.size() + 1 ||
                graph.outgoingEdges.size() != graph.edges.size() ||
                graph.incomingEdges.size() != graph.edges.size() ||
                graph.outgoingOffsets.front() != 0 ||
                graph.incomingOffsets.front() != 0 ||
                graph.outgoingOffsets.back() != graph.edges.size() ||
                graph.incomingOffsets.back() != graph.edges.size() ||
                !std::is_sorted(graph.outgoingOffsets.begin(), graph.outgoingOffsets.end()) ||
                !std::is_sorted(graph.incomingOffsets.begin(), graph.incomingOffsets.end())) return reject("adjacency_offsets");
        }
        // Skip absent pages and absent elements inside retained pages. Scratch
        // grows with live records, never with the sparse slot high-water.
        const auto everyLive=[](const auto& records,auto&& predicate) {
            bool valid=true;
            records.ForEachLive([&](auto slot,const auto& value) {
                if(valid)valid=predicate(slot,value);
            });
            return valid;
        };
        const auto adjacency=[&](std::uint32_t node,bool incoming)->std::span<const std::uint32_t> {
            if(graph.sectioned) {
                const auto& records=incoming?graph.incomingByNode:graph.outgoingByNode;
                return records.Live(node)?std::span<const std::uint32_t>(records[node]):std::span<const std::uint32_t>{};
            }
            const auto& offsets=incoming?graph.incomingOffsets:graph.outgoingOffsets;
            const auto& edges=incoming?graph.incomingEdges:graph.outgoingEdges;
            return std::span<const std::uint32_t>(edges).subspan(offsets[node],offsets[node+1]-offsets[node]);
        };
        // Declared before every borrower and confined to this call. Local
        // per-junction sets return their nodes to the pool for the next junction.
        std::pmr::unsynchronized_pool_resource scratch{GraphScratchPoolOptions};
        // Identity -> first owner's slot, so a duplicate names both records.
        std::pmr::map<ManagedGraphNodeId,std::uint32_t> nodeIds{&scratch};
        std::pmr::map<ManagedGraphEdgeId,std::uint32_t> edgeIds{&scratch};
        std::pmr::map<std::pair<void*,std::uint32_t>,std::uint32_t> entranceIds{&scratch};
        if(!everyLive(graph.buildingEntrances,[&](auto slot,const auto& entrance) {
            const auto rejectEntrance=[&](const char* check) {noteEntrance(slot,Note::Main);return reject(check);};
            if (!entrance.building || !entrance.connectorRecord || !entrance.nativeSegment ||
                !entrance.nativeEndpoint || !entrance.segmentId || !entrance.endpointId)
                return rejectEntrance("entrance_missing_identity");
            if (entrance.connectorKind!=0 && entrance.connectorKind!=2) return rejectEntrance("entrance_connector_kind");
            if (entrance.side!=ManagedEndpointSide::A && entrance.side!=ManagedEndpointSide::B)
                return rejectEntrance("entrance_side");
            const auto [first,inserted]=entranceIds.try_emplace(
                std::pair<void*,std::uint32_t>{entrance.building,entrance.connectorIndex},static_cast<std::uint32_t>(slot));
            if (!inserted) {noteEntrance(first->second,Note::Other);return rejectEntrance("entrance_duplicate_connector");}
            for (const auto p : {entrance.position,entrance.directionPoint})
                if (!std::isfinite(p.x) || !std::isfinite(p.y) || !std::isfinite(p.z))
                    return rejectEntrance("entrance_non_finite");
            return true;
        }))return false;
        std::pmr::set<std::uint32_t> entranceNodes{&scratch};
        if(!everyLive(graph.nodes,[&](auto slot,const auto& node) {
            const auto rejectNode=[&](const char* check) {noteNode(slot,Note::Main);return reject(check);};
            if (!node.id) return rejectNode("node_missing_id");
            const auto [first,inserted]=nodeIds.try_emplace(node.id,static_cast<std::uint32_t>(slot));
            if (!inserted) {noteNode(first->second,Note::Other);return rejectNode("duplicate_node_id");}
            if (!std::isfinite(node.worldPosition.x) ||
                !std::isfinite(node.worldPosition.y) ||
                !std::isfinite(node.worldPosition.z)) return rejectNode("node_non_finite");
            if (node.kind!=ManagedGraphNodeKind::BuildingEntrance)
                return node.buildingEntranceIndex==NoGraphIndex || rejectNode("node_entrance_index_on_non_entrance");
            if (!graph.buildingEntrances.Live(node.buildingEntranceIndex)) return rejectNode("entrance_node_without_record");
            const auto& e=graph.buildingEntrances[node.buildingEntranceIndex];
            if (node.segmentId!=e.segmentId || node.endpointId!=e.endpointId)
                return rejectNode("entrance_node_identity_mismatch");
            const auto distance=Distance(node.worldPosition,e.position);
            if (distance>MaxEntranceNodeOffset && !e.workObject) return rejectNode("entrance_node_too_far");
            if (distance<.0001f) entranceNodes.insert(node.buildingEntranceIndex);
            return true;
        }))return false;
        if(entranceNodes.size()!=graph.buildingEntrances.LiveSize()) {
            // Name the first entrance left without a node at its exact position.
            bool named=false;
            graph.buildingEntrances.ForEachLive([&](auto slot,const auto&) {
                if (!named && !entranceNodes.contains(static_cast<std::uint32_t>(slot))) {
                    named=true; noteEntrance(slot,Note::Main);
                }
            });
            return reject("entrance_without_node");
        }
        const auto laneBound=[](const ManagedGraphEdgeKind kind) {
            return kind == ManagedGraphEdgeKind::LaneTravel ||
                kind == ManagedGraphEdgeKind::JunctionMovement ||
                kind == ManagedGraphEdgeKind::Crossing ||
                kind == ManagedGraphEdgeKind::BuildingAccess ||
                kind == ManagedGraphEdgeKind::PassageApproach ||
                kind == ManagedGraphEdgeKind::EndpointContinuation;
        };
        if(!everyLive(graph.edges,[&](auto slot,const auto& edge) {
            const auto rejectEdge=[&](const char* check) {noteEdge(slot,Note::Main);return reject(check);};
            if (!edge.id) return rejectEdge("edge_missing_id");
            const auto [first,inserted]=edgeIds.try_emplace(edge.id,static_cast<std::uint32_t>(slot));
            if (!inserted) {noteEdge(first->second,Note::Other);return rejectEdge("duplicate_edge_id");}
            if (!graph.nodes.Live(edge.fromNodeIndex) || !graph.nodes.Live(edge.toNodeIndex))
                return rejectEdge("edge_node_missing");
            const bool movement=edge.kind == ManagedGraphEdgeKind::JunctionMovement ||
                edge.kind == ManagedGraphEdgeKind::Crossing;
            if (laneBound(edge.kind) && (edge.capabilities == ManagedLaneCapability::None ||
                    !edge.segmentId || !edge.laneId)) return rejectEdge("edge_lane_identity_missing");
            if (movement && (!edge.junctionMovementId || !edge.managedJunctionId))
                return rejectEdge("movement_identity_missing");
            // P10 (OD-8): a U-turn returns on its own approach: both port nodes
            // are claimed by one junction approach (claimPort). A transition's
            // U-turn is an EndpointContinuation edge and obeys the same rule.
            const bool continuation=edge.kind == ManagedGraphEdgeKind::EndpointContinuation;
            if ((movement || continuation) && edge.movement == ManagedGraphMovement::UTurn &&
                (graph.nodes[edge.fromNodeIndex].externalOwnerId != graph.nodes[edge.toNodeIndex].externalOwnerId ||
                 graph.nodes[edge.fromNodeIndex].managedJunctionId != graph.nodes[edge.toNodeIndex].managedJunctionId))
                return rejectEdge("uturn_not_same_approach");
            if (edge.kind == ManagedGraphEdgeKind::Crossing && edge.movement != ManagedGraphMovement::Cross)
                return rejectEdge("crossing_movement_kind");
            if (edge.kind == ManagedGraphEdgeKind::BuildingPassage &&
                 (edge.capabilities == ManagedLaneCapability::None ||
                  edge.centerline.size() < 2 || !std::isfinite(edge.lengthMeters) ||
                  edge.lengthMeters <= 0 ||
                  edge.segmentId || edge.laneId ||
                  graph.nodes[edge.fromNodeIndex].kind != ManagedGraphNodeKind::PassageEntry ||
                  graph.nodes[edge.toNodeIndex].kind != ManagedGraphNodeKind::PassageExit ||
                  !edge.endpointId)) return rejectEdge("passage_edge_invalid");
            // A passage approach must attach one real lane endpoint to the
            // matching port kind; it may never terminate at a terminal
            // building entrance, which is what keeps destination entrances
            // out of transit.
            if (edge.kind == ManagedGraphEdgeKind::PassageApproach &&
                  !((graph.nodes[edge.fromNodeIndex].kind == ManagedGraphNodeKind::LanePort &&
                     graph.nodes[edge.toNodeIndex].kind == ManagedGraphNodeKind::PassageEntry) ||
                    (graph.nodes[edge.fromNodeIndex].kind == ManagedGraphNodeKind::PassageExit &&
                     graph.nodes[edge.toNodeIndex].kind == ManagedGraphNodeKind::LanePort)))
                return rejectEdge("passage_approach_ports");
            if (edge.kind == ManagedGraphEdgeKind::JunctionMovement && edge.movement == ManagedGraphMovement::Cross)
                return rejectEdge("movement_cross_kind");
            if (continuation &&
                 (!edge.endpointId || (edge.movement!=ManagedGraphMovement::Continue &&
                                       edge.movement!=ManagedGraphMovement::UTurn) ||
                  edge.junctionMovementId || edge.managedJunctionId)) return rejectEdge("continuation_fields");
            if (!std::isfinite(edge.lengthMeters) || edge.lengthMeters < 0.0f ||
                !std::isfinite(edge.baseTraversalCost) || edge.baseTraversalCost < 0.0f)
                return rejectEdge("edge_length_cost");
            return true;
        }))return false;
        if(graph.sectioned) {
            const auto validAdjacency=[&](const auto& records,bool incoming) {
                std::pmr::set<std::uint32_t> seen{&scratch};
                if(!everyLive(records,[&](auto node,const auto& edges) {
                    if(!graph.nodes.Live(node)) {
                        noteNode(node,Note::Main);
                        return reject(incoming?"incoming_adjacency_without_node":"outgoing_adjacency_without_node");
                    }
                    for(const auto edge:edges) {
                        if(!graph.edges.Live(edge)) {
                            noteEdge(edge,Note::Main);noteNode(node,Note::Main);
                            return reject("adjacency_edge_missing");
                        }
                        if(!seen.insert(edge).second) {noteEdge(edge,Note::Main);return reject("adjacency_edge_repeated");}
                        const auto& value=graph.edges[edge];
                        if((incoming?value.toNodeIndex:value.fromNodeIndex)!=node) {
                            noteEdge(edge,Note::Main);noteNode(node,Note::Detail);
                            return reject("adjacency_wrong_node");
                        }
                    }
                    return true;
                }))return false;
                // Every live directed edge appears exactly once in each index;
                // absent/empty adjacency records are legal only for empty lists.
                if(seen.size()==graph.edges.LiveSize())return true;
                bool named=false;
                graph.edges.ForEachLive([&](auto slot,const auto&) {
                    if(!named&&!seen.contains(static_cast<std::uint32_t>(slot))) {named=true;noteEdge(slot,Note::Main);}
                });
                return reject(incoming?"incoming_adjacency_missing_edge":"outgoing_adjacency_missing_edge");
            };
            if(!validAdjacency(graph.outgoingByNode,false)||!validAdjacency(graph.incomingByNode,true))return false;
        } else {
            for (const auto edge : graph.outgoingEdges)
                if (edge >= graph.edges.size()) {noteEdge(edge,Note::Main);return reject("outgoing_adjacency_edge_range");}
            for (const auto edge : graph.incomingEdges)
                if (edge >= graph.edges.size()) {noteEdge(edge,Note::Main);return reject("incoming_adjacency_edge_range");}
            for (std::uint32_t node = 0; node < graph.nodes.size(); ++node) {
                for(const auto edge:adjacency(node,false))
                    if(graph.edges[edge].fromNodeIndex!=node) {
                        noteEdge(edge,Note::Main);noteNode(node,Note::Detail);
                        return reject("outgoing_adjacency_wrong_node");
                    }
                for(const auto edge:adjacency(node,true))
                    if(graph.edges[edge].toNodeIndex!=node) {
                        noteEdge(edge,Note::Main);noteNode(node,Note::Detail);
                        return reject("incoming_adjacency_wrong_node");
                    }
            }
        }
        std::pmr::map<ManagedGraphJunctionId,std::uint32_t> junctionIds{&scratch};
        std::pmr::map<ManagedGraphConflictZoneId,std::uint32_t> conflictIds{&scratch};
        // First owner of a duplicate junction or conflict-zone identity.
        const auto otherJunction=[&](const std::uint32_t index) {
            if (!open()) return;
            issue->otherIndex=index;
            if (graph.junctions.Live(index)) issue->otherJunctionId=graph.junctions[index].managedJunctionId;
        };
        if(!everyLive(graph.junctions,[&](auto slot,const auto& junction) {
            const auto rejectJunction=[&](const char* check) {noteJunction(junction);return reject(check);};
            if (!junction.id || !junction.managedJunctionId) return rejectJunction("junction_missing_id");
            const auto [first,inserted]=junctionIds.try_emplace(junction.id,static_cast<std::uint32_t>(slot));
            if (!inserted) {otherJunction(first->second);return rejectJunction("duplicate_junction_id");}
            std::pmr::set<ManagedJunctionMovementId> publishedMovements{&scratch};
            for (const auto movement : junction.movementIds)
                if (!movement || !publishedMovements.insert(movement).second)
                    return rejectJunction("junction_movement_id");
            for (const auto node : junction.portNodeIndices) {
                if (!graph.nodes.Live(node)) {noteNode(node,Note::Detail);return rejectJunction("junction_port_node_missing");}
                if (graph.nodes[node].managedJunctionId != junction.managedJunctionId) {
                    // The port's road and its current owner; rejectJunction then
                    // names this junction as the record to act on.
                    noteNode(node,Note::Main);
                    if (open()) {issue->otherIndex=node;issue->otherJunctionId=graph.nodes[node].managedJunctionId;}
                    return rejectJunction("junction_port_wrong_junction");
                }
            }
            std::pmr::set<std::uint32_t> movementEdges{&scratch};
            for (const auto edge : junction.movementEdgeIndices) {
                const char* check=nullptr;
                if (!graph.edges.Live(edge)) check="junction_movement_edge_missing";
                else if (graph.edges[edge].kind != ManagedGraphEdgeKind::JunctionMovement &&
                         graph.edges[edge].kind != ManagedGraphEdgeKind::Crossing) check="junction_movement_edge_kind";
                else if (graph.edges[edge].managedJunctionId != junction.managedJunctionId)
                    check="junction_movement_edge_wrong_junction";
                else if (!publishedMovements.contains(graph.edges[edge].junctionMovementId))
                    check="junction_movement_unpublished";
                else if (!movementEdges.insert(edge).second) check="junction_movement_edge_repeated";
                if (!check) continue;
                noteEdge(edge,Note::Detail);
                if (open() && graph.edges.Live(edge) && graph.edges[edge].managedJunctionId != junction.managedJunctionId)
                    issue->otherJunctionId=graph.edges[edge].managedJunctionId;
                return rejectJunction(check);
            }
            for (const auto& zone : junction.conflictZones) {
                if (!zone.id || zone.conflictingEdgeIndices.size() < 2) return rejectJunction("conflict_zone_invalid");
                const auto [owner,fresh]=conflictIds.try_emplace(zone.id,static_cast<std::uint32_t>(slot));
                if (!fresh) {otherJunction(owner->second);return rejectJunction("duplicate_conflict_zone_id");}
                for (const auto edge : zone.conflictingEdgeIndices)
                    if (!movementEdges.contains(edge)) {noteEdge(edge,Note::Detail);return rejectJunction("conflict_zone_edge");}
            }
            return true;
        }))return false;
        return everyLive(graph.edges,[&](auto slot,const auto& edge) {
            if (edge.kind != ManagedGraphEdgeKind::JunctionMovement && edge.kind != ManagedGraphEdgeKind::Crossing)return true;
            const auto incoming=adjacency(edge.fromNodeIndex,true),outgoing=adjacency(edge.toNodeIndex,false);
            const bool inbound=std::any_of(incoming.begin(),incoming.end(),[&](const auto laneIndex) {
                const auto& lane=graph.edges[laneIndex];
                return lane.kind==ManagedGraphEdgeKind::LaneTravel&&lane.capabilities==edge.capabilities&&
                    lane.toNodeIndex==edge.fromNodeIndex;
            });
            const bool outbound=std::any_of(outgoing.begin(),outgoing.end(),[&](const auto laneIndex) {
                const auto& lane=graph.edges[laneIndex];
                return lane.kind==ManagedGraphEdgeKind::LaneTravel&&lane.capabilities==edge.capabilities&&
                    lane.fromNodeIndex==edge.toNodeIndex;
            });
            if (inbound&&outbound) return true;
            // The movement names its junction; the node is the lane end
            // that has no same-capability travel edge.
            noteEdge(slot,Note::Main);
            noteNode(inbound?edge.toNodeIndex:edge.fromNodeIndex,Note::Detail);
            return reject(inbound?"movement_without_outbound_lane":"movement_without_inbound_lane");
        });
    } catch (...) {
        return reject("validation_exception");
    }
}
struct ManagedTrafficGraphSlot::State final {
    std::atomic<ManagedTrafficGraphPtr> active;
};

ManagedTrafficGraphSlot::ManagedTrafficGraphSlot() noexcept = default;
ManagedTrafficGraphSlot::~ManagedTrafficGraphSlot() noexcept = default;

bool ManagedTrafficGraphSlot::Initialize() noexcept {
    if (state_) return true;
    try {
        state_ = std::make_unique<State>();
        return true;
    } catch (...) {
        return false;
    }
}

ManagedTrafficGraphPtr ManagedTrafficGraphSlot::Snapshot() const noexcept {
    if (!state_) return {};
    return state_->active.load(std::memory_order_acquire);
}

bool ManagedTrafficGraphSlot::Publish(ManagedTrafficGraphPtr graph) noexcept {
    if (!state_) return false;
    state_->active.store(std::move(graph), std::memory_order_release);
    return true;
}

void ManagedTrafficGraphSlot::Clear() noexcept {
    if (state_) state_->active.store({}, std::memory_order_release);
}

}  // namespace wo_infrastructure::builder::segment_ownership
