#include "rendering/road_markings.h"
#include "rendering/road_marking_geometry.h"
#include "builder/core/builder_constants.h"
#include "builder/tools/lane_merge_policy.h"
#include "builder/network/managed_lane_policy.h"
#include "builder/roads/road_geometry_probe.h"
#include <algorithm>
#include <clipper2/clipper.h>
#include <cmath>
#include <iterator>
#include <map>
#include <optional>
#include <set>
#include <stdexcept>
#include <tuple>
#include <unordered_map>
#include <unordered_set>
namespace wo_infrastructure::rendering::road_markings
{
namespace
{
bool AutomaticDirections(const ManagedSegmentContent& content, const ManagedLane& lane)
{
    const auto roadVehicle = [](const ManagedLane& candidate) {
        return !HasFeature(candidate.features, ManagedLaneFeature::Divider) &&
            (candidate.capabilityBits & static_cast<std::uint64_t>(ManagedLaneCapability::RoadVehicles));
    };
    if (content.definitionIdentity.manager != 0 || !roadVehicle(lane) ||
        lane.direction == ManagedLaneDirection::None)
        return false;
    // Only the ordinary one-AB/one-BA road omits automatic arrows. Count the
    // whole road, ignoring dividers, sidewalks and transit-only lanes. This
    // derived default never changes the persisted tool-enable flag.
    unsigned vehicles{}, ab{}, ba{};
    for (const auto& other : content.lanes)
        if (roadVehicle(other)) {
            ++vehicles;
            ab += other.direction == ManagedLaneDirection::AToB;
            ba += other.direction == ManagedLaneDirection::BToA;
        }
    // ROAD_MARKING_TWO_WAY_AUTO_ARROWS = 1 gives the plain two-lane two-way road repeated arrows too.
    return vehicles != 2 || ab != 1 || ba != 1 || T().twoWayAutoArrows;
}
const ManagedLane *Lane(const ManagedSegmentSnapshot &s, std::uint32_t index)
{
    if (s.content)
        for (const auto &l : s.content->lanes)
            if (l.definitionLaneIndex == index)
                return &l;
    return nullptr;
}
bool PedestrianAllowed(const ManagedLane &l)
{
    const auto has = [](const auto &c) {
        ManagedEndpointPort p;
        p.supports = c;
        return HasCapability(DeriveManagedLaneCapabilities(p), ManagedLaneCapability::Pedestrians);
    };
    return has(l.crossing) && has(l.allowedCrossing);
}
struct RepeatedLaneSampling {
    const ManagedLane& lane;
    std::vector<float> stations, lengths;
    float height{};
    RepeatedSamplingWork* work{};

    RepeatedLaneSampling(const ManagedSegmentSnapshot& segment, const ManagedLane& source,
                         RepeatedSamplingWork* counters)
        : lane(source), stations(source.centerline.size()), lengths(source.centerline.size()),
          height(Height(segment, source.definitionLaneIndex)), work(counters) {
        if (work) ++work->preparedLanes;
        // Use the original float accumulation order, including duplicate/tiny
        // intervals, so range selection and repeat phase retain their stations.
        for (std::size_t i = 1; i < stations.size(); ++i) {
            lengths[i] = builder::lane_policy::Distance(lane.centerline[i - 1], lane.centerline[i]);
            stations[i] = stations[i - 1] + lengths[i];
            if (work) ++work->preparedSegments;
        }
    }
    std::size_t First(float begin) const {
        return std::size_t(std::upper_bound(stations.begin() + 1, stations.end(), begin,
            [&](float value, float station) {
                if (work) ++work->rangeComparisons;
                return value < station;
            }) - stations.begin());
    }
    ManagedFloat3 PointWithin(std::size_t i, float station) const {
        // LaneDecal has already intersected this range with interval i. No
        // projection or second search is needed for either clipped endpoint.
        // Preserve the dense sampler's special handling of tiny intervals.
        if (lengths[i] <= 1e-6f) return Point(lane.centerline, station, work);
        if (work) { ++work->endpointSamples; ++work->endpointSegments; }
        return Mix(lane.centerline[i - 1], lane.centerline[i],
            std::clamp((station - stations[i - 1]) / lengths[i], 0.f, 1.f));
    }
};
std::vector<std::pair<float, float>> Interior(const ManagedJunctionNetwork &network,
                                              WorldSegmentId segment, const ManagedLane &lane)
{
    std::vector<std::pair<float, float>> out;
    const float length = builder::lane_policy::Length(lane.centerline);
    for (const auto &j : network.junctions)
    {
        // P10 (OD-8): a turnaround cuts no paint; the lane runs to its end.
        if (IsManagedReceivingRoadContinuation(j) || IsManagedTurnaroundJunction(j))
            continue;
        for (const auto &a : j.approaches)
            if (a.segmentId == segment)
                for (const auto &p : a.ports)
                    if (p.definitionLaneIndex == lane.definitionLaneIndex)
                    {
                        const float station = builder::lane_policy::Station(
                            lane.centerline, ManagedJunctionBoundaryPosition(p));
                        if (a.kind == ManagedJunctionApproachKind::InteriorBefore ||
                            a.kind == ManagedJunctionApproachKind::InteriorAfter)
                        {
                            const float center =
                                builder::lane_policy::Station(lane.centerline, p.worldPosition);
                            out.emplace_back(std::min(station, center), std::max(station, center));
                        }
                        else if (a.segmentSide == ManagedEndpointSide::A)
                            out.emplace_back(0.f, station);
                        else if (a.segmentSide == ManagedEndpointSide::B)
                            out.emplace_back(station, length);
                        else
                        {
                            const float center =
                                builder::lane_policy::Station(lane.centerline, p.worldPosition);
                            out.emplace_back(std::min(station, center), std::max(station, center));
                        }
                    }
    }
    return out;
}
std::vector<ManagedFloat3> ApproachCrossing(const ManagedJunctionApproach &approach,
                                           const std::vector<ManagedFloat3> &path)
{
    auto outward = approach.outwardTangent;
    for (const auto &port : approach.ports)
        if (port.boundary && HasCapability(port.capabilities, ManagedLaneCapability::RoadVehicles))
        {
            outward = port.boundary->outwardTangent;
            break;
        }
    const float length = std::hypot(outward.x, outward.z);
    if (length < 1e-6f) return {};
    outward = {outward.x / length, 0, outward.z / length};
    const auto origin = approach.physicalOrigin;
    const auto along = [&](ManagedFloat3 p) {
        return (double(p.x) - origin.x) * outward.x + (double(p.z) - origin.z) * outward.z;
    };
    double boundary = -1e30, innerEdge = 1e30;
    for (const auto &port : approach.ports)
    {
        constexpr auto vehicles = ManagedLaneCapability::RoadVehicles |
                                  ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley;
        if ((static_cast<unsigned>(port.capabilities) & static_cast<unsigned>(vehicles)) == 0)
            continue;
        const auto tangent = port.boundary ? port.boundary->outwardTangent : outward;
        const float size = std::hypot(tangent.x, tangent.z);
        const double edge = size > 1e-6f
            ? std::abs(-tangent.z * outward.x + tangent.x * outward.z) / size * port.widthMeters * .5
            : 0;
        boundary = std::max(boundary, along(ManagedJunctionBoundaryPosition(port)) + edge);
    }
    if (boundary == -1e30) return {};
    for (std::size_t k = 1; k < path.size(); ++k)
        for (auto p : Quad(path[k - 1], path[k], T().crossingWidth))
            innerEdge = std::min(innerEdge, along(p));
    // Move the entire walking band, not just its centre, onto the intact approach.
    // A small clearance absorbs engine-float/Clipper rounding at the cut edge.
    const float shift = float(std::max(0.0, boundary + .02 - innerEdge));
    auto moved = path;
    for (auto &p : moved)
    {
        p.x += outward.x * shift;
        p.z += outward.z * shift;
    }
    return moved;
}
bool LaneDecal(Decal &decal, const ManagedSegmentSnapshot &segment, const ManagedLane &lane,
               float begin, float end, const std::vector<std::pair<float, float>> &excluded,
               const ClipPaths &crossings, float width,
               std::optional<ManagedLaneDirection> direction = {},
               const RepeatedLaneSampling* sampling = nullptr,
               RepeatedSamplingWork* work = nullptr)
{
    const float full = end - begin;
    if (full < .05f)
        return true;
    float station = 0;
    for (std::size_t i = sampling ? sampling->First(begin) : 1; i < lane.centerline.size(); ++i)
    {
        if (sampling) {
            station = sampling->stations[i - 1];
            if (station >= end) break;
        }
        if (work) ++work->visitedSegments;
        const float step = sampling ? sampling->lengths[i] :
            builder::lane_policy::Distance(lane.centerline[i - 1], lane.centerline[i]);
        const float lo = std::max(begin, station), hi = std::min(end, station + step);
        station += step;
        if (hi <= lo)
            continue;
        std::vector<std::pair<float, float>> intervals{{lo, hi}};
        for (auto cut : excluded)
        {
            std::vector<std::pair<float, float>> kept;
            for (auto range : intervals)
            {
                if (cut.second <= range.first || cut.first >= range.second)
                    kept.push_back(range);
                else
                {
                    if (cut.first > range.first)
                        kept.emplace_back(range.first, cut.first);
                    if (cut.second < range.second)
                        kept.emplace_back(cut.second, range.second);
                }
            }
            intervals = std::move(kept);
        }
        for (auto range : intervals)
        {
            auto a = sampling ? sampling->PointWithin(i, range.first) : Point(lane.centerline, range.first, work);
            auto b = sampling ? sampling->PointWithin(i, range.second) : Point(lane.centerline, range.second, work);
            auto q = Quad(a, b, width);
            auto paths = DifferenceLocal(PathsD{Path(q)}, crossings);
            if(!Emit(decal, paths, q, a, {b.x - a.x, b.y - a.y, b.z - a.z}, width, full,
                 (range.first - begin) / full,
                 // The registry's clockwise 90-degree one-way variant points +V.
                 // Yield artwork points +V toward approaching drivers (upstream).
                 // Junction arrows point -V along travel.
                 (direction.value_or(lane.direction) == ManagedLaneDirection::AToB ? 1.f : -1.f) *
                     (decal.kind == Kind::Repeated ? -1.f : 1.f),
                 sampling ? sampling->height : Height(segment, lane.definitionLaneIndex)))return false;
        }
    }
    return true;
}
bool DirectionDecals(std::vector<Decal>& output, const ManagedSegmentSnapshot& segment,
    const ManagedLane& lane, void* material, float station, float width,
    const std::vector<std::pair<float,float>>& excluded, const ClipPaths& crossings,
    const RepeatedLaneSampling* sampling, RepeatedSamplingWork* work)
{
    // A shared bidirectional lane needs both arrows, in adjacent footprints.
    // Do not accidentally paint it as a one-way lane or change its policy.
    const bool both = lane.direction == ManagedLaneDirection::Both;
    bool success=true;
    for (unsigned i=0; i<(both?2u:1u); ++i) {
        try {
        const float half = both ? width*.5f : width;
        const float center = both ? station + (i?half:-half) : station;
        const auto direction = both ? (i?ManagedLaneDirection::BToA:ManagedLaneDirection::AToB) : lane.direction;
        Decal decal{Kind::Repeated,segment.id,lane.definitionLaneIndex,0,material};
        if(!LaneDecal(decal,segment,lane,center-half,center+half,excluded,crossings,half,direction,sampling,work)) {success=false;continue;}
        if(!decal.vertices.empty())output.push_back(std::move(decal));
        } catch(const std::bad_alloc&) {throw;} catch(...) {success=false;}
    }
    return success;
}

// Port of a movement reference: the first approach with that id, then its
// port for the lane (the graph builder's FindPort order).
struct MovementPort {
    const ManagedJunctionApproach* approach{};
    const ManagedJunctionPort* port{};
};
MovementPort FindMovementPort(const ManagedJunction& junction, const ManagedJunctionPortRef& reference) noexcept
{
    for (const auto& a : junction.approaches)
        if (a.id == reference.approachId) {
            for (const auto& p : a.ports)
                if (p.definitionLaneIndex == reference.definitionLaneIndex) return {&a, &p};
            return {&a, nullptr};
        }
    return {};
}
// Local copy of managed_traffic_graph.cpp TravelAtSide/CanEnter/CanExit: the
// current lane direction at an approach side, as the movement edges use it.
ManagedEndpointTravel TravelAtSide(const ManagedLaneDirection direction, const ManagedEndpointSide side) noexcept
{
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
bool CanEnter(const ManagedEndpointTravel travel) noexcept
{
    return travel == ManagedEndpointTravel::None || HasTravel(travel, ManagedEndpointTravel::Enter);
}
bool CanExit(const ManagedEndpointTravel travel) noexcept
{
    return travel == ManagedEndpointTravel::None || HasTravel(travel, ManagedEndpointTravel::Exit);
}
struct BuildLookup {
    std::span<const ManagedSegmentSnapshot> segments;
    LaneLookup lanes;
    std::unordered_map<WorldSegmentId,std::size_t> segmentIndices;
    std::unordered_map<WorldSegmentId,ManagedJunctionNetwork> localNetworks;
    std::unordered_map<WorldSegmentId,std::vector<const ManagedJunction*>> incident;
    std::unordered_map<ManagedJunctionId,std::vector<std::size_t>> members;
    std::unordered_map<const ManagedLane*,bool> validLanes;
    std::map<std::pair<WorldSegmentId,std::uint32_t>,std::vector<std::pair<float,float>>> cuts;
    // Chain piece -> the lane-merge branches whose stored laneMergeChain holds
    // it (stored data only; markings never walk the network themselves).
    std::unordered_map<WorldSegmentId,std::vector<std::pair<const ManagedJunction*,const ManagedJunctionApproach*>>> laneMergeChains;
    ManagedJunctionNetwork empty;
    BuildLookup(std::span<const ManagedSegmentSnapshot> source,const ManagedJunctionNetwork& network)
        :segments(source),lanes(source) {
        for(std::size_t i=0;i<source.size();++i)segmentIndices.emplace(source[i].id,i);
        empty.revision=network.revision;empty.registryGeneration=network.registryGeneration;
        for(const auto& junction:network.junctions) {
            // P10 (OD-8): a turnaround draws nothing and bounds no lane.
            if(IsManagedTurnaroundJunction(junction))continue;
            std::unordered_set<WorldSegmentId> seen;
            auto& indices=members[junction.id];
            for(const auto& approach:junction.approaches)if(seen.insert(approach.segmentId).second) {
                incident[approach.segmentId].push_back(&junction);
                if(const auto found=segmentIndices.find(approach.segmentId);found!=segmentIndices.end())
                    indices.push_back(found->second);
            }
            std::sort(indices.begin(),indices.end());
            for(const auto& approach:junction.approaches)
                if(approach.kind==ManagedJunctionApproachKind::Branch&&approach.laneMerge)
                    for(const auto& piece:approach.laneMergeChain)
                        laneMergeChains[piece.segmentId].emplace_back(&junction,&approach);
        }
    }
    const ManagedSegmentSnapshot* Segment(WorldSegmentId id) const {
        const auto found=segmentIndices.find(id);return found==segmentIndices.end()?nullptr:&segments[found->second];
    }
    // A real sidewalk/footpath lane at one movement port.
    bool PedestrianCorridor(const ManagedJunction& junction,const ManagedJunctionPortRef& reference) const {
        const auto port=FindMovementPort(junction,reference);
        const auto* lane=port.port?lanes.Find(port.approach->segmentId,reference.definitionLaneIndex):nullptr;
        return lane&&
            HasCapability(static_cast<ManagedLaneCapability>(lane->capabilityBits),ManagedLaneCapability::Pedestrians)&&
            !HasFeature(lane->features,ManagedLaneFeature::Divider)&&!builder::lane_policy::Vehicle(*lane);
    }
    const ManagedJunctionNetwork& Network(WorldSegmentId id) {
        const auto [found,inserted]=localNetworks.try_emplace(id);
        if(inserted) {
            found->second.revision=empty.revision;found->second.registryGeneration=empty.registryGeneration;
            if(const auto entries=incident.find(id);entries!=incident.end())
                for(const auto* junction:entries->second)found->second.junctions.push_back(*junction);
        }
        return found->second;
    }
    bool Valid(const ManagedLane& lane) {
        const auto [found,inserted]=validLanes.emplace(&lane,false);
        if(inserted) found->second=std::isfinite(lane.widthMeters)&&lane.widthMeters>0&&
            std::all_of(lane.centerline.begin(),lane.centerline.end(),[](auto p){
                return std::isfinite(p.x)&&std::isfinite(p.y)&&std::isfinite(p.z);});
        return found->second;
    }
    const std::vector<std::pair<float,float>>& Cuts(WorldSegmentId id,const ManagedLane& lane) {
        const auto [found,inserted]=cuts.try_emplace({id,lane.definitionLaneIndex});
        if(inserted)found->second=Interior(Network(id),id,lane);
        return found->second;
    }
};
constexpr auto GuidanceVehicles = ManagedLaneCapability::RoadVehicles |
                                  ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley;
bool GuidanceVehicle(ManagedLaneCapability capabilities)
{
    return (static_cast<unsigned>(capabilities) & static_cast<unsigned>(GuidanceVehicles)) != 0;
}
bool Arriving(const ManagedJunctionApproach& a, const ManagedLane& lane)
{
    return (a.segmentSide == ManagedEndpointSide::A && lane.direction == ManagedLaneDirection::BToA) ||
           (a.segmentSide == ManagedEndpointSide::B && lane.direction == ManagedLaneDirection::AToB) ||
           (a.kind == ManagedJunctionApproachKind::InteriorBefore && lane.direction == ManagedLaneDirection::AToB) ||
           (a.kind == ManagedJunctionApproachKind::InteriorAfter && lane.direction == ManagedLaneDirection::BToA);
}
bool Departing(const ManagedJunctionApproach& a, const ManagedLane& lane)
{
    return !Arriving(a, lane) &&
           ((a.segmentSide == ManagedEndpointSide::A && lane.direction == ManagedLaneDirection::AToB) ||
            (a.segmentSide == ManagedEndpointSide::B && lane.direction == ManagedLaneDirection::BToA) ||
            (a.kind == ManagedJunctionApproachKind::InteriorAfter && lane.direction == ManagedLaneDirection::AToB) ||
            (a.kind == ManagedJunctionApproachKind::InteriorBefore && lane.direction == ManagedLaneDirection::BToA));
}
// Current vehicle movement policy of one junction: its own movements counted
// by MovementCapabilities (the graph builder's publication rule on the current
// lanes), the same for intersections, continuations and transitions. Paint
// never waits for a routing revision and survives a dead-ended graph junction.
// Read-only: a wrong-direction continuation simply has no current movement.
struct LaneMovements {
    const ManagedJunction& junction;
    const LaneLookup& lanes;
    // outgoing=true: a vehicle movement leaves this port; false: one ends in it.
    bool Any(const ManagedJunctionApproach& a, const ManagedJunctionPort& p, bool outgoing) const {
        for (const auto& m : junction.movements) {
            // JUNCTION_ROUND.md C8 (M3, M4): a lane drop is not a continuation; its lane is a dead end.
            if (m.laneDrop) continue;
            const auto& own = outgoing ? m.from : m.to;
            if (own.approachId == a.id && own.definitionLaneIndex == p.definitionLaneIndex &&
                GuidanceVehicle(MovementCapabilities(junction, m, lanes)))
                return true;
        }
        return false;
    }
};
// Nearest same-direction vehicle lane of this approach that still continues:
// true = geometric left (the Classify/arrow_left convention), false = right.
std::optional<bool> MergeSide(const LaneMovements& movements, const ManagedSegmentSnapshot& segment,
    const ManagedJunctionApproach& a, const ManagedJunctionPort& p, const ManagedLane& lane)
{
    const auto origin = ManagedJunctionBoundaryPosition(p);
    const float boundary = builder::lane_policy::Station(lane.centerline, origin);
    const bool forward = lane.direction == ManagedLaneDirection::AToB;
    auto from = Point(lane.centerline, boundary + (forward ? -1.f : 1.f));
    auto to = Point(lane.centerline, boundary);
    if (std::hypot(to.x - from.x, to.z - from.z) < 1e-4f) {
        from = forward ? lane.centerline.front() : lane.centerline.back();
        to = forward ? lane.centerline.back() : lane.centerline.front();
    }
    const float tx = to.x - from.x, tz = to.z - from.z;
    if (std::hypot(tx, tz) < 1e-4f) return {};
    float best = 1e30f;
    std::optional<bool> side;
    for (const auto& q : a.ports) {
        if (q.definitionLaneIndex == p.definitionLaneIndex) continue;
        const auto* other = Lane(segment, q.definitionLaneIndex);
        if (!other || !builder::lane_policy::Vehicle(*other) || other->direction != lane.direction ||
            (other->capabilityBits & lane.capabilityBits & static_cast<std::uint64_t>(GuidanceVehicles)) == 0 ||
            !movements.Any(a, q, true))
            continue;
        const auto position = ManagedJunctionBoundaryPosition(q);
        const float dx = position.x - origin.x, dz = position.z - origin.z;
        const float lateral = (tx * dz - tz * dx) / std::hypot(tx, tz);
        const float distance = std::abs(lateral);
        if (distance < 1e-3f) continue;
        // Equal distances prefer the left neighbour deterministically.
        if (distance < best - 1e-3f || (distance < best + 1e-3f && lateral > 0)) {
            best = std::min(best, distance);
            side = lateral > 0;
        }
    }
    return side;
}
// ---- Lane-merge ramp paint (merge_arrows) ----
// The clear point: walking a ramp lane's centreline away from the join, the
// first point where paint w wide centred on it lies wholly beyond the host
// driving edge (lane_merge::ClearDistance, tolerance 0), in the host frame
// stored on the branch approach. Ramp paint never lies on a host driving
// lane, so it cannot overlap a host arrow either, on split and unsplit hosts
// alike. Helper names avoid near/far: they are empty macros in Windows headers.

// The stored host frame's unit lateral toward the branch; nullopt = the frame
// was not measured (no ramp paint, no repeat blocking).
std::optional<ManagedFloat3> LaneMergeHostLateral(const ManagedJunctionApproach& a)
{
    const auto n = builder::lane_merge::Horizontal(a.laneMergeTowardBranch);
    if (!n || !std::isfinite(a.laneMergeHostCentre.x) || !std::isfinite(a.laneMergeHostCentre.z) ||
        !std::isfinite(a.laneMergeHostDrivingEdgeMeters))
        return std::nullopt;
    return n;
}
// Horizontal arc length from the join-side end of `line` to its 3D lane
// station `station` (stations run from the A end). Ramp courses are measured
// horizontally (lane_merge), lane paint by 3D station.
float HorizontalFromJoin(const std::vector<ManagedFloat3>& line, bool joinAtA, float station)
{
    const float length = builder::lane_policy::Length(line);
    float remaining = std::clamp(joinAtA ? station : length - station, 0.f, length), horizontal = 0;
    const std::size_t count = line.size();
    for (std::size_t k = 1; k < count; ++k) {
        const auto& a = joinAtA ? line[k - 1] : line[count - k];
        const auto& b = joinAtA ? line[k] : line[count - k - 1];
        const float d = builder::lane_policy::Distance(a, b), h = std::hypot(b.x - a.x, b.z - a.z);
        if (remaining <= d) return horizontal + (d > 1e-6f ? h * remaining / d : 0.f);
        remaining -= d;
        horizontal += h;
    }
    return horizontal;
}
// The inverse: the 3D lane station (from the A end) at horizontal arc length
// `meters` from the join-side end, clamped to the lane.
float StationFromJoin(const std::vector<ManagedFloat3>& line, bool joinAtA, float meters)
{
    const float length = builder::lane_policy::Length(line);
    float remaining = std::max(0.f, meters), travelled = 0;
    const std::size_t count = line.size();
    for (std::size_t k = 1; k < count; ++k) {
        const auto& a = joinAtA ? line[k - 1] : line[count - k];
        const auto& b = joinAtA ? line[k] : line[count - k - 1];
        const float d = builder::lane_policy::Distance(a, b), h = std::hypot(b.x - a.x, b.z - a.z);
        if (remaining <= h) {
            travelled += h > 1e-6f ? d * remaining / h : 0.f;
            return joinAtA ? travelled : length - travelled;
        }
        remaining -= h;
        travelled += d;
    }
    return joinAtA ? length : 0.f;
}
// One lane of a ramp course: the branch lane, then the lane continuing it on
// each laneMergeChain piece. `start` is the course arc length at its
// join-side end.
struct LaneMergeCoursePiece {
    const ManagedSegmentSnapshot* segment{};
    const ManagedLane* lane{};
    bool joinAtA{};
    float start{};
};
struct LaneMergeCourse {
    std::vector<ManagedFloat3> points;   // lane centreline from the join
    std::vector<LaneMergeCoursePiece> pieces;
    bool truncated{};                    // a stored chain piece is not in this build
};
// The lane of chain piece `piece` that continues lane `index` of the previous
// course piece through their two-approach node (its movement), else the same
// definition lane index (a node without movements, the BUG5 shape).
std::uint32_t LaneMergeChainLane(BuildLookup& lookup, WorldSegmentId previous, ManagedEndpointSide previousSide,
    std::uint32_t index, const ManagedLaneMergeChainPiece& piece)
{
    const auto found = lookup.incident.find(piece.segmentId);
    if (found == lookup.incident.end()) return index;
    for (const auto* j : found->second) {
        if (j->approaches.size() != 2) continue;
        const ManagedJunctionApproach* from{};
        const ManagedJunctionApproach* to{};
        for (const auto& x : j->approaches) {
            if (!IsManagedJunctionEndKind(x.kind)) continue;
            if (x.segmentId == previous && x.segmentSide == previousSide) from = &x;
            else if (x.segmentId == piece.segmentId && x.segmentSide == piece.joiningSide) to = &x;
        }
        if (!from || !to) continue;
        for (const auto& m : j->movements) {
            if (m.from.approachId == from->id && m.from.definitionLaneIndex == index && m.to.approachId == to->id)
                return m.to.definitionLaneIndex;
            if (m.to.approachId == from->id && m.to.definitionLaneIndex == index && m.from.approachId == to->id)
                return m.from.definitionLaneIndex;
        }
        break;
    }
    return index;
}
// The ramp lane course from the join: the branch lane, then its chain pieces
// in stored order, each reversed per joining side. Stops at the first piece
// whose snapshot or lane is not in this build (truncated).
LaneMergeCourse LaneMergeLaneCourse(BuildLookup& lookup, const ManagedJunctionApproach& a,
    const ManagedSegmentSnapshot& segment, const ManagedLane& lane)
{
    LaneMergeCourse course;
    const auto append = [&](const ManagedSegmentSnapshot& s, const ManagedLane& l, bool joinAtA) {
        if (l.centerline.size() < 2 || !lookup.Valid(l)) return false;
        std::vector<ManagedFloat3> piece(l.centerline.begin(), l.centerline.end());
        if (!joinAtA) std::reverse(piece.begin(), piece.end());
        float start = 0;
        std::size_t first = 0;
        if (!course.points.empty()) {
            const auto back = course.points.back();
            start = builder::lane_merge::CourseLengthMeters(course.points) +
                std::hypot(piece.front().x - back.x, piece.front().z - back.z);
            while (first < piece.size() && std::hypot(piece[first].x - back.x, piece[first].z - back.z) <= .01f)
                ++first;
            if (first >= piece.size()) return false;
        }
        course.points.insert(course.points.end(), piece.begin() + static_cast<std::ptrdiff_t>(first), piece.end());
        course.pieces.push_back({&s, &l, joinAtA, start});
        return true;
    };
    if ((a.segmentSide != ManagedEndpointSide::A && a.segmentSide != ManagedEndpointSide::B) ||
        !append(segment, lane, a.segmentSide == ManagedEndpointSide::A))
        return course;
    WorldSegmentId previous = segment.id;
    auto previousSide = a.segmentSide == ManagedEndpointSide::A ? ManagedEndpointSide::B : ManagedEndpointSide::A;
    std::uint32_t index = lane.definitionLaneIndex;
    for (const auto& piece : a.laneMergeChain) {
        const auto* s = lookup.Segment(piece.segmentId);
        const auto* l = s && (piece.joiningSide == ManagedEndpointSide::A || piece.joiningSide == ManagedEndpointSide::B)
            ? Lane(*s, LaneMergeChainLane(lookup, previous, previousSide, index, piece)) : nullptr;
        if (!l || !builder::lane_policy::Vehicle(*l) || !append(*s, *l, piece.joiningSide == ManagedEndpointSide::A)) {
            course.truncated = true;
            break;
        }
        previous = piece.segmentId;
        previousSide = piece.joiningSide == ManagedEndpointSide::A ? ManagedEndpointSide::B : ManagedEndpointSide::A;
        index = l->definitionLaneIndex;
    }
    return course;
}
// Course arc distance from the join to the clear point for paint `width`
// wide, searched over [from, to].
std::optional<float> LaneMergeClearDistance(const ManagedJunctionApproach& a,
    const std::vector<ManagedFloat3>& course, const ManagedFloat3& n, float width, float from, float to)
{
    return builder::lane_merge::ClearDistance(course, a.laneMergeHostCentre, n, a.laneMergeHostDrivingEdgeMeters,
        width, from, to);
}
// Course piece holding course arc distance `d`.
std::size_t LaneMergeCoursePieceAt(const LaneMergeCourse& course, float d)
{
    std::size_t k = course.pieces.size() - 1;
    while (k > 0 && course.pieces[k].start > d) --k;
    return k;
}
// Where a ramp lane's paint goes: the course piece and its lane, the lane
// station of the paint's join-side edge (an arrow's tip) and the paint width.
// The paint runs away from the join from there.
struct LaneMergePaint {
    const ManagedSegmentSnapshot* segment{};
    const ManagedLane* lane{};
    bool joinAtA{};   // the piece's join-side end is its A end
    float edge{};
    float width{};
};
// An arrow (ROAD_MARKING_ARROW_LENGTH_FACTOR x w long, w from min(ROAD_MARKING_ARROW_MAX_WIDTH, lane) down to
// ROAD_MARKING_MERGE_ARROW_MIN_WIDTH) or a lane-wide ROAD_MARKING_STOP_LINE_LENGTH band, tip on the clear point, starting
// ROAD_MARKING_ARROW_BOUNDARY_SETBACK past the junction boundary and ending ROAD_MARKING_MERGE_PAINT_END_CLEARANCE before
// the next junction cut or road end. A range that straddles a chain-piece boundary starts again
// ROAD_MARKING_MERGE_PAINT_CHAIN_OFFSET into the next piece (clearance re-checked there). No paint (nullopt) for stubs, an unmeasured
// frame, no room even at 2 m, or when the paint falls on a piece missing from
// this build; ramp paint is never pulled onto the host.
std::optional<LaneMergePaint> LaneMergePaintPlacement(BuildLookup& lookup, const ManagedJunctionApproach& a,
    const ManagedSegmentSnapshot& segment, const ManagedLane& lane, float boundary, bool arrow)
{
    const auto n = LaneMergeHostLateral(a);
    if (!n || a.laneMergeReachesEnd) return std::nullopt;   // M1: stubs get no ramp paint
    const auto course = LaneMergeLaneCourse(lookup, a, segment, lane);
    if (course.pieces.empty()) return std::nullopt;
    const float courseLength = builder::lane_merge::CourseLengthMeters(course.points);
    const float mouth = HorizontalFromJoin(lane.centerline, course.pieces.front().joinAtA, boundary);
    const float widest = arrow ? std::min(T().arrowMaxWidth, lane.widthMeters) : lane.widthMeters;
    const float narrowest = arrow ? std::min(T().mergeArrowMinWidth, widest) : widest;
    for (float w = widest; w >= narrowest - 1e-3f; w -= .25f) {
        const float need = arrow ? T().arrowLengthFactor * w : T().stopLineLength;
        float from = mouth + T().arrowBoundarySetback;
        for (std::size_t attempt = 0; attempt <= course.pieces.size(); ++attempt) {
            const auto d = LaneMergeClearDistance(a, course.points, *n, w, from, courseLength);
            if (!d) {
                if (course.truncated) return std::nullopt;   // it may clear on the missing piece
                break;
            }
            const std::size_t k = LaneMergeCoursePieceAt(course, *d);
            const auto& piece = course.pieces[k];
            const auto& line = piece.lane->centerline;
            const float length = builder::lane_policy::Length(line);
            const auto fromJoin = [&](float station) { return piece.joinAtA ? station : length - station; };
            const float edge = StationFromJoin(line, piece.joinAtA, *d - piece.start);
            // First junction cut past the boundary (k == 0) or the piece start.
            const float lower = k == 0 ? fromJoin(boundary) : 0.f;
            float room = length;
            for (const auto& [lo, hi] : lookup.Cuts(piece.segment->id, *piece.lane))
                if (const float e = std::min(fromJoin(lo), fromJoin(hi)); e > lower + 1e-3f) room = std::min(room, e);
            if (fromJoin(edge) + need <= room - T().mergePaintEndClearance) {
                if (!piece.lane->supportsRoadMarkings) return std::nullopt;
                return LaneMergePaint{piece.segment, piece.lane, piece.joinAtA, edge, w};
            }
            if (room < length - 1e-3f) break;   // a junction cut ends the room: narrower
            if (k + 1 >= course.pieces.size()) {
                if (course.truncated) return std::nullopt;
                break;
            }
            from = course.pieces[k + 1].start + T().mergePaintChainOffset;
        }
    }
    return std::nullopt;   // no room even at 2 m: no ramp paint, never pulled onto the host
}
// Repeat pass: no direction arrow between a lane-merge ramp's join and its
// clear point for repeat paint `width` wide, in either travel direction:
// - on the branch road, from the join to the clear point (all of it when the
//   clear point lies on a chain piece, the course never clears or reachesEnd);
// - on a laneMergeChain piece, [0, min(Lp, clear - start)] from its joining
//   side, or the whole piece when reachesEnd.
// An unmeasured host frame adds nothing. When the branch lane is not in this
// build a chain piece falls back to its stored contact (overlap - startMeters),
// which contains the clear point.
void LaneMergeRampBlocked(BuildLookup& lookup, WorldSegmentId segment, const ManagedLane& lane, float width,
    std::vector<std::pair<float, float>>& out)
{
    const float length = builder::lane_policy::Length(lane.centerline);
    const auto block = [&](bool joinAtA, float at) {
        if (joinAtA) out.emplace_back(-1e30f, at);
        else out.emplace_back(at, 1e30f);
    };
    const auto rampJunction = [](const ManagedJunction& j) {
        return !IsManagedReceivingRoadContinuation(j) && IsManagedLaneMergeJunction(j);
    };
    const auto hasLane = [](const ManagedJunctionApproach& a, std::uint32_t index) {
        return std::any_of(a.ports.begin(), a.ports.end(),
            [&](const auto& p) { return p.definitionLaneIndex == index; });
    };
    if (const auto found = lookup.incident.find(segment); found != lookup.incident.end())
        for (const auto* j : found->second) {
            if (!rampJunction(*j)) continue;
            for (const auto& a : j->approaches) {
                if (a.segmentId != segment || a.kind != ManagedJunctionApproachKind::Branch || !a.laneMerge ||
                    (a.segmentSide != ManagedEndpointSide::A && a.segmentSide != ManagedEndpointSide::B) ||
                    !hasLane(a, lane.definitionLaneIndex))
                    continue;
                const auto n = LaneMergeHostLateral(a);
                if (!n) continue;   // unmeasured: nothing extra
                const bool joinAtA = a.segmentSide == ManagedEndpointSide::A;
                float at = joinAtA ? length : 0.f;   // the whole road
                if (!a.laneMergeReachesEnd)
                    if (const auto* own = lookup.Segment(segment)) {
                        const auto course = LaneMergeLaneCourse(lookup, a, *own, lane);
                        if (!course.pieces.empty())
                            if (const auto d = LaneMergeClearDistance(a, course.points, *n, width, 0.f,
                                    builder::lane_merge::CourseLengthMeters(course.points)))
                                at = StationFromJoin(lane.centerline, joinAtA, *d);
                    }
                block(joinAtA, at);
            }
        }
    const auto chains = lookup.laneMergeChains.find(segment);
    if (chains == lookup.laneMergeChains.end()) return;
    for (const auto& [j, a] : chains->second) {
        if (!rampJunction(*j)) continue;
        const auto n = LaneMergeHostLateral(*a);
        if (!n) continue;
        const auto piece = std::find_if(a->laneMergeChain.begin(), a->laneMergeChain.end(),
            [&](const auto& c) { return c.segmentId == segment; });
        if (piece == a->laneMergeChain.end() ||
            (piece->joiningSide != ManagedEndpointSide::A && piece->joiningSide != ManagedEndpointSide::B))
            continue;
        const bool joinAtA = piece->joiningSide == ManagedEndpointSide::A;
        if (a->laneMergeReachesEnd) {
            block(joinAtA, joinAtA ? length : 0.f);
            continue;
        }
        bool measured{};
        if (const auto* branch = lookup.Segment(a->segmentId))
            for (const auto& p : a->ports) {
                const auto* branchLane = Lane(*branch, p.definitionLaneIndex);
                if (!branchLane || !builder::lane_policy::Vehicle(*branchLane)) continue;
                const auto course = LaneMergeLaneCourse(lookup, *a, *branch, *branchLane);
                const auto k = std::find_if(course.pieces.begin(), course.pieces.end(), [&](const auto& c) {
                    return c.segment->id == segment && c.lane->definitionLaneIndex == lane.definitionLaneIndex;
                });
                if (k == course.pieces.begin() || k == course.pieces.end()) continue;
                measured = true;
                const auto d = LaneMergeClearDistance(*a, course.points, *n, width, 0.f,
                    builder::lane_merge::CourseLengthMeters(course.points));
                const float local = d ? *d - k->start : 1e30f;   // never clears: the whole piece
                if (local > 0) block(joinAtA, StationFromJoin(lane.centerline, joinAtA, local));
            }
        if (!measured && hasLane(*a, lane.definitionLaneIndex)) {
            const float local = std::min(length, a->laneMergeOverlapMeters - piece->startMeters);
            if (std::isfinite(local) && local > 0) block(joinAtA, joinAtA ? local : length - local);
        }
    }
}
// Side of the host carriageway seen along a lane-merge branch lane's travel
// (same convention as MergeSide: true = geometric left).
std::optional<bool> LaneMergeSide(const ManagedJunction& j, const ManagedJunctionApproach& a,
    const ManagedJunctionPort& p, const ManagedLane& lane)
{
    const auto host = std::find_if(j.approaches.begin(), j.approaches.end(), [&](const auto& other) {
        return other.id != a.id && other.kind != ManagedJunctionApproachKind::Branch;
    });
    if (host == j.approaches.end()) return {};
    const auto origin = ManagedJunctionBoundaryPosition(p);
    const float boundary = builder::lane_policy::Station(lane.centerline, origin);
    const bool forward = lane.direction == ManagedLaneDirection::AToB;
    const float length = builder::lane_policy::Length(lane.centerline);
    const float back = std::clamp(boundary + (forward ? -T().crossingSearchDistance : T().crossingSearchDistance), 0.f, length);
    const auto from = Point(lane.centerline, back);
    const auto to = Point(lane.centerline, boundary);
    const float tx = to.x - from.x, tz = to.z - from.z;
    if (std::hypot(tx, tz) < 1e-3f) return {};
    // The host centre lies on the carriageway side of the branch's upstream
    // course (the join itself sits on the host outer lane). Not the host's
    // physicalOrigin: without an explicit origin that is its first usable
    // port, which can be the joined lane itself.
    const auto centre = ManagedJunctionApproachCentre(*host);
    const float dx = centre.x - from.x, dz = centre.z - from.z;
    const float lateral = (tx * dz - tz * dx) / std::hypot(tx, tz);
    if (std::abs(lateral) < 1e-3f) return {};
    return lateral > 0;
}
// Lane station range painted by a decal, for keeping guidance arrows apart.
std::pair<float, float> DecalStations(const Decal& decal, const ManagedLane& lane)
{
    float lo = 1e30f, hi = -1e30f;
    for (const auto& v : decal.vertices) {
        const float station = builder::lane_policy::Station(lane.centerline, {v.position[0], v.position[1], v.position[2]});
        lo = std::min(lo, station);
        hi = std::max(hi, station);
    }
    return {lo, hi};
}
// Junction marker arrows (every Kind::Arrow decal: turn/straight, lane-merge
// and dead-end merge arrows, start arrows) already show a lane's direction. A
// repeated direction arrow is omitted while its footprint lies closer than
// DirectionArrowMarkerClearance() to one along the lane. The distance
// continues across road connections (continuations/transitions) into the
// lanes their vehicle movements continue into, in the current lane
// directions; it stops at every other junction.
using LaneKey = std::pair<WorldSegmentId, std::uint32_t>;
class MarkerClearance {
public:
    MarkerClearance(BuildLookup& source, std::map<LaneKey, std::vector<const Decal*>> arrows, float meters)
        : lookup(source), markers(std::move(arrows)), clearance(meters) {}
    // Station ranges a repeated arrow's footprint must not overlap.
    std::vector<std::pair<float, float>> Blocked(WorldSegmentId segment, const ManagedLane& lane) {
        std::vector<std::pair<float, float>> out;
        for (const auto& [lo, hi] : Stations(segment, lane))
            out.emplace_back(lo - clearance, hi + clearance);
        for (const auto side : {ManagedEndpointSide::A, ManagedEndpointSide::B})
            for (const auto& exit : Exits(segment, side, lane.definitionLaneIndex)) {
                const float beyond = Beyond(exit);
                if (beyond >= clearance) continue;
                const float at = builder::lane_policy::Station(lane.centerline, ManagedJunctionBoundaryPosition(*exit.port));
                if (side == ManagedEndpointSide::A) out.emplace_back(-1e30f, at + (clearance - beyond));
                else out.emplace_back(at - (clearance - beyond), 1e30f);
            }
        return out;
    }
private:
    struct Exit {
        const ManagedJunction* junction;
        const ManagedJunctionApproach* approach;
        const ManagedJunctionPort* port;
    };
    BuildLookup& lookup;
    std::map<LaneKey, std::vector<const Decal*>> markers;
    std::map<LaneKey, std::vector<std::pair<float, float>>> stations;
    std::unordered_map<ManagedJunctionId, bool> connections;
    float clearance;
    const std::vector<std::pair<float, float>>& Stations(WorldSegmentId segment, const ManagedLane& lane) {
        const LaneKey key{segment, lane.definitionLaneIndex};
        const auto [found, inserted] = stations.try_emplace(key);
        if (inserted)
            if (const auto decals = markers.find(key); decals != markers.end())
                for (const auto* decal : decals->second) found->second.push_back(DecalStations(*decal, lane));
        return found->second;
    }
    bool Connection(const ManagedJunction& junction) {
        const auto [found, inserted] = connections.try_emplace(junction.id);
        if (inserted) found->second = IsManagedReceivingRoadContinuation(junction);
        return found->second;
    }
    static bool InteriorApproach(const ManagedJunctionApproach& a) {
        return a.kind == ManagedJunctionApproachKind::InteriorBefore ||
               a.kind == ManagedJunctionApproachKind::InteriorAfter;
    }
    // Road-connection ports of this lane at one end of its segment.
    std::vector<Exit> Exits(WorldSegmentId segment, ManagedEndpointSide side, std::uint32_t lane) {
        std::vector<Exit> out;
        const auto found = lookup.incident.find(segment);
        if (found == lookup.incident.end()) return out;
        for (const auto* junction : found->second) {
            if (!Connection(*junction)) continue;
            for (const auto& a : junction->approaches) {
                if (a.segmentId != segment || a.segmentSide != side || InteriorApproach(a)) continue;
                for (const auto& p : a.ports)
                    if (p.definitionLaneIndex == lane) out.push_back({junction, &a, &p});
            }
        }
        return out;
    }
    const ManagedLane* LaneAt(const ManagedJunctionApproach& a, const ManagedJunctionPort& p) {
        const auto* segment = lookup.Segment(a.segmentId);
        const auto* lane = segment ? Lane(*segment, p.definitionLaneIndex) : nullptr;
        return lane && builder::lane_policy::Vehicle(*lane) && lane->centerline.size() >= 2 && lookup.Valid(*lane)
            ? lane : nullptr;
    }
    static bool Travels(const ManagedJunctionApproach& a, const ManagedLane& lane, bool arriving) {
        return lane.direction == ManagedLaneDirection::Both || (arriving ? Arriving(a, lane) : Departing(a, lane));
    }
    // Shortest distance from the start port's boundary to a marker arrow past
    // it, or `clearance` when none is closer.
    float Beyond(const Exit& start) {
        struct State {
            WorldSegmentId segment;
            std::uint32_t lane;
            ManagedEndpointSide side;
            float station, distance;
        };
        float best = clearance;
        std::map<std::tuple<WorldSegmentId, std::uint32_t, ManagedEndpointSide>, float> reached;
        std::vector<State> pending;
        const auto cross = [&](const Exit& exit, float distance) {
            const auto* own = LaneAt(*exit.approach, *exit.port);
            if (!own) return;
            for (const auto& m : exit.junction->movements) {
                const bool forward = m.from.approachId == exit.approach->id &&
                                     m.from.definitionLaneIndex == exit.port->definitionLaneIndex;
                const bool backward = m.to.approachId == exit.approach->id &&
                                      m.to.definitionLaneIndex == exit.port->definitionLaneIndex;
                if ((!forward && !backward) || !GuidanceVehicle(m.capabilities) || m.laneDrop ||
                    m.movement == ManagedEndpointMovement::UTurn ||
                    m.movement == ManagedEndpointMovement::Crossing ||
                    m.movement == ManagedEndpointMovement::Transfer)
                    continue;
                const auto& other = forward ? m.to : m.from;
                const auto approach = std::find_if(exit.junction->approaches.begin(), exit.junction->approaches.end(),
                    [&](const auto& a) { return a.id == other.approachId; });
                if (approach == exit.junction->approaches.end() || InteriorApproach(*approach) ||
                    (approach->segmentSide != ManagedEndpointSide::A && approach->segmentSide != ManagedEndpointSide::B))
                    continue;
                const auto port = std::find_if(approach->ports.begin(), approach->ports.end(),
                    [&](const auto& p) { return p.definitionLaneIndex == other.definitionLaneIndex; });
                if (port == approach->ports.end()) continue;
                const auto* next = LaneAt(*approach, *port);
                if (!next) continue;
                // Only a movement travelled in the lanes' current directions
                // continues the travel path (a wrong-way continuation does not).
                if (!(forward ? Travels(*exit.approach, *own, true) && Travels(*approach, *next, false)
                              : Travels(*approach, *next, true) && Travels(*exit.approach, *own, false)))
                    continue;
                const float reach = distance + builder::lane_policy::Length(m.centerline);
                if (!(reach < best)) continue;
                const auto key = std::tuple{approach->segmentId, port->definitionLaneIndex, approach->segmentSide};
                if (const auto found = reached.find(key); found != reached.end() && found->second <= reach) continue;
                reached[key] = reach;
                pending.push_back({approach->segmentId, port->definitionLaneIndex, approach->segmentSide,
                    builder::lane_policy::Station(next->centerline, ManagedJunctionBoundaryPosition(*port)), reach});
            }
        };
        cross(start, 0);
        // Distances only grow and every lane end is relaxed at most when it
        // improves; the step cap only bounds degenerate zero-length loops.
        for (std::size_t steps = 0; !pending.empty() && steps < 1024; ++steps) {
            const auto state = pending.back();
            pending.pop_back();
            if (!(state.distance < best)) continue;
            const auto* segment = lookup.Segment(state.segment);
            const auto* lane = segment ? Lane(*segment, state.lane) : nullptr;
            if (!lane) continue;
            const bool fromA = state.side == ManagedEndpointSide::A;
            for (const auto& [lo, hi] : Stations(state.segment, *lane))
                best = std::min(best, state.distance + std::max(0.f, fromA ? lo - state.station : state.station - hi));
            for (const auto& exit : Exits(state.segment, fromA ? ManagedEndpointSide::B : ManagedEndpointSide::A, state.lane)) {
                const float at = builder::lane_policy::Station(lane->centerline, ManagedJunctionBoundaryPosition(*exit.port));
                const float distance = state.distance + std::abs(at - state.station);
                if (distance < best) cross(exit, distance);
            }
        }
        return best;
    }
};
} // namespace
std::optional<float> DirectionArrowMarkerClearance() noexcept
{
    return builder::builder_core::constants::RequireFloat(builder::builder_core::constants::Key::ROAD_MARKING_ARROW_MARKER_CLEARANCE,
                                                 "road_markings");
}
bool PrepareLaneMarking(Decal &output, const ManagedSegmentSnapshot &segment,
                        const ManagedLane &lane, float begin, float end,
                        const ManagedJunctionNetwork &network,
                        std::span<const Decal> obstacles, float width,
                        float vMinimum, float vMaximum) noexcept
{
    try
    {
        if (!segment.content || lane.centerline.size() < 2 || !output.material ||
            !std::isfinite(begin) || !std::isfinite(end) || !std::isfinite(width) || width <= 0 ||
            !std::isfinite(vMinimum) || !std::isfinite(vMaximum) || vMinimum >= vMaximum)
            return false;
        const TuningScope tuning;
        if (!tuning.Loaded()) return false;
        const auto anchor = Point(lane.centerline, begin);
        const double radius = std::abs(end - begin) + std::min(width, lane.widthMeters) * .5 + .001;
        const RectD localBounds{anchor.x - radius, anchor.z - radius, anchor.x + radius, anchor.z + radius};
        ClipPaths occupied;
        for (const auto &decal : obstacles)
            if (decal.segment == segment.id && decal.lane == lane.definitionLaneIndex &&
                decal.kind != Kind::Repeated && Overlap(localBounds, DecalBounds(decal)))
            {
                occupied.Append(DecalPaths(decal));
            }
        auto next = output;
        next.vertices.clear();
        if(!LaneDecal(next, segment, lane, begin, end, Interior(network, segment.id, lane), occupied,
                  std::min(width, lane.widthMeters)))return false;
        for (auto &vertex : next.vertices)
            vertex.surface[1] = vMinimum + vertex.surface[1] * (vMaximum - vMinimum);
        output = std::move(next);
        return true;
    }
    catch (...) { return false; }
}
bool SuppressRepeatedOverlaps(std::vector<Decal> &markings, std::span<const Decal> reserved) noexcept
{
    if (reserved.empty()) return true;
    try
    {
        std::map<std::pair<WorldSegmentId, std::uint32_t>, ClipPaths> occupied;
        for (const auto &decal : reserved)
        {
            auto paths = DecalPaths(decal);
            if (paths.empty()) continue;
            auto &lane = occupied[{decal.segment, decal.lane}];
            lane.Append(std::move(paths));
        }
        if (occupied.empty()) return true;
        std::vector<bool> remove(markings.size());
        for (std::size_t i = 0; i < markings.size(); ++i)
        {
            const auto &decal = markings[i];
            if (decal.kind != Kind::Repeated) continue;
            const auto found = occupied.find({decal.segment, decal.lane});
            if (found == occupied.end() || !Overlap(DecalBounds(decal), found->second.aggregate)) continue;
            const auto overlap = IntersectLocal(DecalPaths(decal), found->second);
            remove[i] = std::abs(Area(overlap)) > 1e-7;
        }
        // Complete all potentially allocating/failing geometry work before
        // modifying the caller's pending publication.
        std::size_t index = 0;
        markings.erase(std::remove_if(markings.begin(), markings.end(),
            [&](const auto &) { return remove[index++]; }), markings.end());
        return true;
    }
    catch (...) { return false; }
}
LaneLookup::LaneLookup(std::span<const ManagedSegmentSnapshot> segments)
{
    roads_.reserve(segments.size());
    for (const auto &s : segments)
    {
        // The first snapshot of a road id wins, as in the graph's road admission.
        if (!s.id || roads_.contains(s.id))
            continue;
        Road road{s.content.get(), s.content != nullptr};
        if (road.content)
            road.admitted = std::all_of(road.content->lanes.begin(), road.content->lanes.end(), [](const auto &lane) {
                return HasFeature(lane.features, ManagedLaneFeature::Divider) || FiniteLine(lane.centerline);
            });
        roads_.emplace(s.id, road);
        if (!road.admitted)
            continue;
        // Duplicate lane identity: the lowest segment id owns it, then the
        // first lane in that segment.
        for (const auto &lane : road.content->lanes)
        {
            if (HasFeature(lane.features, ManagedLaneFeature::Divider) || !lane.id)
                continue;
            const auto [found, inserted] = owners_.try_emplace(lane.id, s.id, &lane);
            if (!inserted && s.id < found->second.first)
                found->second = {s.id, &lane};
        }
    }
}
const ManagedLane *LaneLookup::Find(WorldSegmentId segment, std::uint32_t definitionLaneIndex) const noexcept
{
    const auto found = roads_.find(segment);
    if (found == roads_.end() || !found->second.content)
        return nullptr;
    for (const auto &lane : found->second.content->lanes)
        if (lane.definitionLaneIndex == definitionLaneIndex)
            return &lane;
    return nullptr;
}
const ManagedLane *LaneLookup::Usable(WorldSegmentId segment, std::uint32_t definitionLaneIndex) const noexcept
{
    const auto road = roads_.find(segment);
    if (road == roads_.end() || !road->second.admitted || definitionLaneIndex == NoLaneIndex)
        return nullptr;
    const auto *lane = Find(segment, definitionLaneIndex);
    if (!lane || HasFeature(lane->features, ManagedLaneFeature::Divider) || !lane->id ||
        lane->centerline.size() < 2 || !std::isfinite(lane->widthMeters) || lane->widthMeters <= 0 ||
        !std::isfinite(lane->maximumSpeedKmh) || lane->maximumSpeedKmh < 0 ||
        EffectiveManagedLaneCapabilities(*lane) == ManagedLaneCapability::None)
        return nullptr;
    const auto owner = owners_.find(lane->id);
    return owner != owners_.end() && owner->second.second == lane ? lane : nullptr;
}
ManagedLaneCapability MovementCapabilities(const ManagedJunction &junction, const ManagedJunctionMovement &movement,
                                           const LaneLookup &lanes) noexcept
{
    if (movement.supportedCategories.empty() || movement.allowedCategories.empty())
        return ManagedLaneCapability::None;
    const auto from = FindMovementPort(junction, movement.from);
    const auto to = FindMovementPort(junction, movement.to);
    if (!from.port || !to.port)
        return ManagedLaneCapability::None;
    const auto *fromLane = lanes.Usable(from.approach->segmentId, movement.from.definitionLaneIndex);
    const auto *toLane = lanes.Usable(to.approach->segmentId, movement.to.definitionLaneIndex);
    if (!fromLane || !toLane)
        return ManagedLaneCapability::None;
    // A lane without a direction has no vehicle travel edge to continue from.
    const bool travels = fromLane->direction != ManagedLaneDirection::None &&
                         toLane->direction != ManagedLaneDirection::None &&
                         CanEnter(TravelAtSide(fromLane->direction, from.approach->segmentSide)) &&
                         CanExit(TravelAtSide(toLane->direction, to.approach->segmentSide));
    const auto fromCapabilities = EffectiveManagedLaneCapabilities(*fromLane);
    const auto toCapabilities = EffectiveManagedLaneCapabilities(*toLane);
    ManagedLaneCapability result = ManagedLaneCapability::None;
    for (const auto capability : {ManagedLaneCapability::RoadVehicles, ManagedLaneCapability::Pedestrians,
                                  ManagedLaneCapability::Tram, ManagedLaneCapability::Trolley})
        if (HasCapability(movement.capabilities, capability) && HasCapability(fromCapabilities, capability) &&
            HasCapability(toCapabilities, capability) &&
            (capability == ManagedLaneCapability::Pedestrians || travels))
            result |= capability;
    return result;
}
unsigned ArrowMask(const ManagedJunction &junction, ManagedJunctionApproachId approach,
                   std::uint32_t definitionLaneIndex, const LaneLookup &lanes)
{
    unsigned mask = 0;
    for (const auto &m : junction.movements)
    {
        if (m.from.approachId != approach || m.from.definitionLaneIndex != definitionLaneIndex ||
            !GuidanceVehicle(MovementCapabilities(junction, m, lanes)))
            continue;
        // JUNCTION_ROUND.md C8 (M3): an OD-21 lane drop ends its lane; it adds no straight arrow.
        if (m.laneDrop) continue;
        switch (m.movement)
        {
        case ManagedEndpointMovement::Left:
            mask |= 2;
            break;
        case ManagedEndpointMovement::Right:
            mask |= 4;
            break;
        case ManagedEndpointMovement::Continue:
        case ManagedEndpointMovement::Merge:
        case ManagedEndpointMovement::Diverge:
            mask |= 1;
            break;
        default:
            break;
        }
    }
    return mask;
}
static std::vector<float> RepeatStationsWithLength(const ManagedLane &lane, float interval, float length)
{
    std::vector<float> out;
    if (!std::isfinite(interval) || interval <= 0 || lane.centerline.size() < 2 ||
        !std::isfinite(lane.markingOriginMeters))
        return out;
    const float sign = lane.markingStationSign;
    if (!std::isfinite(length) || (sign != 1 && sign != -1))
        return out;
    const float minimum =
        std::min(lane.markingOriginMeters, lane.markingOriginMeters + sign * length);
    const float maximum =
        std::max(lane.markingOriginMeters, lane.markingOriginMeters + sign * length);
    double q = (std::ceil((minimum - interval * .5) / interval) + .5) * interval;
    for (; q <= maximum + 1e-4 && out.size() < 100000; q += interval)
        out.push_back(float((q - lane.markingOriginMeters) / sign));
    std::sort(out.begin(), out.end());
    return out;
}
std::vector<float> RepeatStations(const ManagedLane &lane, float interval)
{
    return RepeatStationsWithLength(lane, interval, builder::lane_policy::Length(lane.centerline));
}
bool BuildOneWayPreview(WorldSegmentId id, const ManagedSegmentContentPtr& content, void* material,
    float interval, std::vector<Decal>& output, const RepeatedSamplingOptions* sampling,
    bool drawOneWayArrows) noexcept try {
    // Matches the committed road/bridge-deck path: the caller owns the Core
    // setting decision and suppression removes exactly the repeated arrows.
    if(!drawOneWayArrows) {output.clear();return true;}
    if(!id || !content || !material || !std::isfinite(interval) || interval<=0)return false;
    const TuningScope tuning;
    if(!tuning.Loaded())return false;
    ManagedSegmentSnapshot segment;segment.id=id;segment.content=content;
    std::vector<Decal> result;
    for(const auto& lane:content->lanes) {
        if(!AutomaticDirections(*content,lane) || !lane.supportsRoadMarkings || !builder::lane_policy::Vehicle(lane))continue;
        auto* work = sampling ? sampling->work : nullptr;
        std::optional<RepeatedLaneSampling> prepared;
        if (!(sampling && sampling->denseReference) && lane.centerline.size() >= 2) {
            try { prepared.emplace(segment, lane, work); }
            catch (const std::bad_alloc&) {} // Optional index; dense paint remains available.
        }
        const float length=prepared ? prepared->stations.back() : builder::lane_policy::Length(lane.centerline);
        if(!std::isfinite(length)||length<T().previewMinLaneLength)continue;
        const float width=std::min({T().arrowMaxWidth,lane.widthMeters,length*T().previewArrowLengthFraction});
        auto stations=RepeatStationsWithLength(lane,interval,length);
        std::erase_if(stations,[&](float s){return s-width<0 || s+width>length;});
        // A short drag must still communicate direction before it reaches the
        // first authored repeat interval. Placement keeps its normal paint phase.
        if(stations.empty())stations.push_back(length*.5f);
        for(float station:stations) {
            if(!DirectionDecals(result,segment,lane,material,station,width,{},{},
                prepared ? &*prepared : nullptr,work))return false;
        }
    }
    output=std::move(result);return true;
} catch(...) {return false;}

bool BuildLaneSpanPreview(const ManagedSegmentSnapshot& segment, std::span<const std::uint32_t> laneIndices,
    std::uint32_t fromSample, std::uint32_t toSample, ManagedLaneDirection direction,
    void* material, float interval, std::vector<Decal>& output) noexcept try {
    if(!segment.content || !material || !std::isfinite(interval) || interval<=0 ||
        (direction!=ManagedLaneDirection::AToB && direction!=ManagedLaneDirection::BToA)) return false;
    const TuningScope tuning;
    if(!tuning.Loaded())return false;
    const auto low=std::min(fromSample,toSample),high=std::max(fromSample,toSample);
    const ClipPaths none;
    std::vector<Decal> result;
    for(const auto index:laneIndices) {
        const auto* lane=Lane(segment,index);
        if(!lane || lane->centerline.size()<2 || high>=lane->centerline.size() ||
            !std::isfinite(lane->widthMeters) || lane->widthMeters<=0) return false;
        // Lane samples correspond one-to-one with the segment's sample stations.
        float begin=0,end=0;
        for(std::uint32_t i=1;i<=high;++i) {
            const float step=builder::lane_policy::Distance(lane->centerline[i-1],lane->centerline[i]);
            if(i<=low) begin+=step;
            end+=step;
        }
        const float length=end-begin;
        if(!std::isfinite(length) || length<T().spanPreviewMinLaneLength) continue;
        // Same symbol size as the committed one-way repeats; short spans still
        // receive one centred arrow.
        const float width=std::min({T().arrowMaxWidth,lane->widthMeters,length*T().previewArrowLengthFraction});
        const auto count=static_cast<std::size_t>(std::min(4096.,
            std::floor(double(length-2*width)/interval)+1));
        const float first=begin+(length-float(count-1)*interval)*.5f;
        for(std::size_t k=0;k<count;++k) {
            const float station=first+float(k)*interval;
            Decal decal{Kind::Repeated,segment.id,lane->definitionLaneIndex,0,material};
            if(!LaneDecal(decal,segment,*lane,station-width,station+width,{},none,width,direction))return false;
            if(!decal.vertices.empty())result.push_back(std::move(decal));
        }
    }
    output=std::move(result);return true;
} catch(...) {return false;}

bool Build(std::span<const ManagedSegmentSnapshot> segments, const ManagedJunctionNetwork &network,
           const Materials &materials,
           std::vector<Decal> &output, const BuildScope* scope, std::vector<BuildFailure>* failures,
           const RepeatedSamplingOptions* sampling, bool drawOneWayArrows) noexcept
{
    try
    {
        const TuningScope tuning;
        if (!tuning.Loaded()) return false;
        BuildLookup lookup(segments,network);
        std::unordered_set<ManagedJunctionId> selectedJunctions;
        std::unordered_set<WorldSegmentId> selectedSegments;
        if(scope) {
            selectedJunctions.insert(scope->selectedJunctions.begin(),scope->selectedJunctions.end());
            selectedSegments.insert(scope->selectedSegments.begin(),scope->selectedSegments.end());
        }
        std::vector<BuildFailure> rejected;
        std::set<std::tuple<ManagedJunctionId,WorldSegmentId,std::uint32_t,Kind,FailureReason>> reported;
        const auto fail=[&](ManagedJunctionId j,WorldSegmentId s,std::uint32_t lane,Kind kind,FailureReason reason) {
            if(failures&&reported.emplace(j,s,lane,kind,reason).second)rejected.push_back({j,s,lane,kind,reason});
        };
        const auto valid=[&](ManagedJunctionId j,WorldSegmentId s,const ManagedLane& lane,Kind kind) {
            if(lookup.Valid(lane))return true;
            fail(j,s,lane.definitionLaneIndex,kind,FailureReason::InvalidLane);return false;
        };
        std::vector<Decal> next;
        ClipPaths crosswalks;
        if(scope)for(const auto& crossing:scope->retainedCrossings)
            if(crossing.kind==Kind::Crossing)crosswalks.Append(DecalPaths(crossing));
        if (materials.crossing)
            for (const auto &j : network.junctions)
            {
                if ((scope&&!selectedJunctions.contains(j.id))||IsManagedReceivingRoadContinuation(j)||
                    IsManagedTurnaroundJunction(j))
                    continue;
                // Walking permission on vehicle lanes creates pedestrian
                // movements too, including automatic Cross movements. It does
                // not designate a zebra. Paint needs a real sidewalk/footpath
                // corridor at a port lane, independently of network tags.
                const auto walkable=[&](const ManagedJunctionMovement& m) {
                    return HasCapability(MovementCapabilities(j,m,lookup.lanes),ManagedLaneCapability::Pedestrians)&&
                        (lookup.PedestrianCorridor(j,m.from)||lookup.PedestrianCorridor(j,m.to));
                };
                const auto along=[](const ManagedJunctionMovement& m) {
                    return m.movement == ManagedEndpointMovement::Continue ||
                           m.movement == ManagedEndpointMovement::Merge ||
                           m.movement == ManagedEndpointMovement::Diverge;
                };
                // Prefer continuation of existing sidewalk corridors. Mouth-crossing
                // movements are alternative walking paths, not extra parallel paint rows.
                const bool continuations = std::any_of(j.movements.begin(), j.movements.end(),
                    [&](const auto& m) { return along(m) && walkable(m); });
                using PortKey = std::pair<ManagedJunctionApproachId, std::uint32_t>;
                std::set<std::pair<PortKey, PortKey>> visited;
                std::vector<ManagedJunctionApproachSurface> mouthSurfaces;
                bool mouthSurfacesPrepared{};
                for (const auto &mv : j.movements)
                {
                    // A movement the graph cannot publish (missing port) or
                    // paint (non-finite curve) is reported; the rest continues.
                    if(!FindMovementPort(j,mv.from).port||!FindMovementPort(j,mv.to).port||!FiniteLine(mv.centerline)) {
                        fail(j.id,0,NoLaneIndex,Kind::Crossing,FailureReason::InvalidMovement);continue;
                    }
                    // FOOTPATH_ROUND W4.3: a Crossing between two different FOOTPATH arms (manager 4) is kept despite
                    // continuations; the crossedLanes test below drops it unless its centreline crosses a vehicle lane.
                    // Every other Crossing (a vehicle junction's mouth crossing) is skipped as before.
                    if (continuations && mv.movement == ManagedEndpointMovement::Crossing) {
                        const auto* fromArm = FindMovementPort(j, mv.from).approach;
                        const auto* toArm = FindMovementPort(j, mv.to).approach;
                        const bool footpathPair = fromArm && toArm && fromArm != toArm &&
                            fromArm->definitionIdentity.manager == 4 && toArm->definitionIdentity.manager == 4;
                        if (!footpathPair) continue;
                    }
                    if (mv.centerline.size() < 2 ||
                        (mv.movement != ManagedEndpointMovement::Crossing && !along(mv)) || !walkable(mv))
                        continue;
                    const auto receiving=[](const ManagedJunctionApproach* arm) {
                        return arm && (arm->kind==ManagedJunctionApproachKind::InteriorBefore ||
                            arm->kind==ManagedJunctionApproachKind::InteriorAfter ||
                            arm->kind==ManagedJunctionApproachKind::ReceivingRoadEnd);
                    };
                    // The receiving sidewalk continues across the flared mouth at
                    // its own position, not at the branch's upstream paving cut.
                    const bool sidewalkContinuation=along(mv) &&
                        lookup.PedestrianCorridor(j,mv.from) && lookup.PedestrianCorridor(j,mv.to) &&
                        receiving(FindMovementPort(j,mv.from).approach) &&
                        receiving(FindMovementPort(j,mv.to).approach);
                    if(sidewalkContinuation && !mouthSurfacesPrepared) {
                        mouthSurfacesPrepared=true;
                        std::vector<ManagedJunctionPolicySegment> policySegments;
                        for(const auto si:lookup.members[j.id])
                            if(segments[si].content)policySegments.push_back({segments[si].id,segments[si].content});
                        std::vector<ManagedJunctionApproachSkip> skipped;
                        if(!BuildManagedJunctionApproachSurfaces(j,mouthSurfaces,policySegments,&skipped)) {
                            fail(j.id,0,NoLaneIndex,Kind::Crossing,FailureReason::Geometry);
                            mouthSurfaces.clear();
                        }
                    }
                    // One paint row per unordered port pair (both directions).
                    const PortKey from{mv.from.approachId, mv.from.definitionLaneIndex};
                    const PortKey to{mv.to.approachId, mv.to.definitionLaneIndex};
                    if (!visited.emplace(std::min(from, to), std::max(from, to)).second)
                        continue;
                    const auto &centerline = mv.centerline;
                    struct CrossedLane
                    {
                        const ManagedSegmentSnapshot *segment;
                        const ManagedLane *lane;
                        const ManagedJunctionApproach *approach;
                        CrossingRange range;
                    };
                    std::vector<float> stations(centerline.size());
                    for (std::size_t i = 1; i < stations.size(); ++i)
                        stations[i] = stations[i - 1] + builder::lane_policy::Distance(centerline[i - 1], centerline[i]);
                    std::vector<CrossedLane> crossedLanes;
                    for (const auto si:lookup.members[j.id]) {
                        const auto& s=segments[si];
                        if (s.content)
                            for (const auto &lane : s.content->lanes)
                            {
                                if (!builder::lane_policy::Vehicle(lane) || !lane.supportsRoadMarkings ||
                                    !PedestrianAllowed(lane)) continue;
                                if(!valid(j.id,s.id,lane,Kind::Crossing))continue;
                                const auto crossing = LaneCrossing(centerline, stations, lane);
                                if (!crossing) continue;
                                const ManagedJunctionApproach *nearest = nullptr;
                                float best = 1e30f;
                                // InteriorBefore/After may reference the same segment and
                                // lane. The route's actual crossing locates the correct mouth.
                                for (const auto &approach : j.approaches)
                                    if (approach.segmentId == s.id)
                                        for (const auto &port : approach.ports)
                                            if (port.definitionLaneIndex == lane.definitionLaneIndex)
                                            {
                                                const float distance = builder::lane_policy::Distance(
                                                    crossing->point, ManagedJunctionBoundaryPosition(port));
                                                if (distance < best) { best = distance; nearest = &approach; }
                                            }
                                if (nearest) crossedLanes.push_back({&s, &lane, nearest, *crossing});
                            }
                    }
                    if (crossedLanes.empty())
                        continue;
                    for (const auto &approach : j.approaches)
                    {
                        if (std::none_of(crossedLanes.begin(), crossedLanes.end(),
                            [&](const auto &v) { return v.approach == &approach; })) continue;
                        float begin = stations.back(), end = 0;
                        for (const auto &crossed : crossedLanes)
                            if (crossed.approach == &approach) {
                                begin = std::min(begin, crossed.range.begin);
                                end = std::max(end, crossed.range.end);
                            }
                        const auto crossingPath = CrossingPath(centerline, stations, begin, end);
                        const bool mouthCrossing=sidewalkContinuation &&
                            std::any_of(mouthSurfaces.begin(),mouthSurfaces.end(),[&](const auto& surface) {
                                return surface.approachId==approach.id && surface.sourceSegmentId==approach.segmentId;
                            });
                        const auto moved = mouthCrossing ? crossingPath : ApproachCrossing(approach, crossingPath);
                        if (moved.empty()) continue;
                        const ManagedFloat3 shift{moved.front().x - crossingPath.front().x,
                            0, moved.front().z - crossingPath.front().z};
                        for (const auto &crossed : crossedLanes)
                        {
                            if (crossed.approach != &approach) continue;
                            const auto &s = *crossed.segment;
                            const auto &lane = *crossed.lane;
                            const auto maskStart=crosswalks.paths.size();
                            try {
                            // Use the whole sidewalk route: the original lane width
                            // does not include the widened outer edges of the mouth.
                            auto route = mouthCrossing ? centerline :
                                CrossingPath(centerline, stations, crossed.range.begin, crossed.range.end);
                            for (auto &point : route) { point.x += shift.x; point.z += shift.z; }
                            auto surfaces = OutsideSurfaces(lookup.Cuts(s.id,lane),lane);
                            if(mouthCrossing)for(const auto& surface:mouthSurfaces) {
                                if(surface.approachId!=approach.id || surface.sourceSegmentId!=s.id ||
                                    surface.definitionLaneIndex!=lane.definitionLaneIndex)continue;
                                // Match the replacement paving's triangles, including
                                // the sampled receiving edge at a curved mouth.
                                const auto append=[&](auto a,auto b,auto c) {
                                    surfaces.push_back({a,b,c,c});
                                };
                                for(std::size_t i=1;i<surface.left.size() && i<surface.right.size();++i) {
                                    if(i+1==surface.left.size() && surface.mouthBoundary.size()>2) {
                                        auto last=surface.right[i-1];
                                        for(auto p=surface.mouthBoundary.rbegin();p!=surface.mouthBoundary.rend();++p) {
                                            append(surface.left[i-1],last,*p);last=*p;
                                        }
                                    } else {
                                        append(surface.left[i-1],surface.right[i-1],surface.left[i]);
                                        append(surface.right[i-1],surface.right[i],surface.left[i]);
                                    }
                                }
                            }
                            Decal decal{Kind::Crossing, s.id, lane.definitionLaneIndex, j.id,
                                        materials.crossing};
                            decal.approach = approach.id;
                            float distance = mouthCrossing ? 0.f : crossed.range.begin;
                            for (std::size_t pi = 1; pi < route.size(); ++pi)
                            {
                                const auto a = route[pi - 1], b = route[pi];
                                const PathsD subject{Path(Quad(a, b, T().crossingWidth))};
                                for (const auto &q : surfaces)
                                {
                                    auto clipped = IntersectLocal(subject, PathsD{Path(q)});
                                    if (clipped.empty())
                                        continue;
                                    if(scope&&scope->crossingFootprints) {
                                        const auto clipBounds=GetBounds(clipped);
                                        scope->crossingFootprints->push_back({j.id,s.id,clipBounds.left,clipBounds.top,clipBounds.right,clipBounds.bottom});
                                    }
                                    if (!crosswalks.empty())
                                        clipped =
                                            DifferenceLocal(clipped, crosswalks);
                                    if (clipped.empty())
                                        continue;
                                    if(!Emit(decal, clipped, q, a, {b.x - a.x, b.y - a.y, b.z - a.z}, T().crossingWidth,
                                         T().crossingTextureRepeat, distance / T().crossingTextureRepeat, 1,
                                         Height(s, lane.definitionLaneIndex)))
                                        throw std::runtime_error("crossing triangulation failed");
                                    crosswalks.Append(std::move(clipped));
                                }
                                distance += builder::lane_policy::Distance(a, b);
                            }
                            if (!decal.vertices.empty()) next.push_back(std::move(decal));
                            } catch(const std::bad_alloc&) {throw;}
                            catch(...) {crosswalks.Rewind(maskStart);fail(j.id,s.id,lane.definitionLaneIndex,Kind::Crossing,FailureReason::Geometry);}
                        }
                    }
                }
            }
        // NonZero clipping already unites positive clip contours. Keep their
        // individual cached bounds so distant paint never enters a local clip.
        const bool guidance = materials.guidance.enabled;
        for (const auto &j : network.junctions)
        {
            if ((scope&&!selectedJunctions.contains(j.id))||IsManagedTurnaroundJunction(j))
                continue;
            // Continuations/transitions never carry intersection paint. With
            // lane guidance they still close or merge their dead-end lanes.
            // A footpath side join is no vehicle intersection either: the road
            // runs straight through it, so it gets no approach arrows.
            const bool connection = IsManagedReceivingRoadContinuation(j) || IsManagedPedestrianSideJunction(j);
            if (connection && !guidance)
                continue;
            const LaneMovements movements{j, lookup.lanes};
            const bool laneMergeJunction = !connection && IsManagedLaneMergeJunction(j);
            for (const auto &a : j.approaches)
                for (const auto &p : a.ports)
                {
                    const auto *s = lookup.Segment(a.segmentId);
                    const auto *lane = s ? Lane(*s, p.definitionLaneIndex) : nullptr;
                    if (!lane || !lane->supportsRoadMarkings || !builder::lane_policy::Vehicle(*lane) ||
                        lane->centerline.size() < 2)
                        continue;
                    const bool laneMergeBranch = laneMergeJunction &&
                        a.kind == ManagedJunctionApproachKind::Branch && a.laneMerge;
                    if(!connection&&!valid(j.id,s->id,*lane,Kind::Arrow))continue;
                    if (!Arriving(a, *lane))
                        continue;
                    const unsigned mask = connection ? 0u : ArrowMask(j, a.id, p.definitionLaneIndex, lookup.lanes);
                    const bool deadEnd = guidance && !movements.Any(a, p, true);
                    if (connection && !deadEnd)
                        continue;
                    if(connection&&!valid(j.id,s->id,*lane,Kind::Arrow))continue;
                    try {
                    const float boundary =
                        builder::lane_policy::Station(lane->centerline, ManagedJunctionBoundaryPosition(p));
                    bool forward = lane->direction == ManagedLaneDirection::AToB;
                    float limit = boundary + (forward ? -T().arrowBoundarySetback : T().arrowBoundarySetback);
                    // Paint target: this lane, or for a lane-merge ramp the
                    // course piece holding its clear point (a chain piece).
                    const ManagedSegmentSnapshot* ps = s;
                    const ManagedLane* pl = lane;
                    // A lane-merge ramp lane is painted at its clear point: the
                    // arrow tip (or the band's join-side edge) where the paint
                    // first lies wholly beyond the host driving edge.
                    std::optional<LaneMergePaint> rampPaint;
                    if (laneMergeBranch) {
                        rampPaint = LaneMergePaintPlacement(lookup, a, *s, *lane, boundary, mask != 0);
                        if (!rampPaint) continue;
                        ps = rampPaint->segment;
                        pl = rampPaint->lane;
                        // Arriving: the paint runs away from the join, toward A
                        // when the piece joins at B.
                        forward = !rampPaint->joinAtA;
                        limit = mask ? rampPaint->edge :
                            rampPaint->edge + (forward ? -T().stopLineOffset : T().stopLineOffset);
                    }
                    // Retreat upstream of any crossing touching this lane near the mouth.
                    for (std::size_t k = 1; pl == lane && k < lane->centerline.size(); ++k)
                    {
                        const auto overlap =
                            IntersectLocal(PathsD{Path(Quad(lane->centerline[k - 1], lane->centerline[k],
                                                       lane->widthMeters))}, crosswalks);
                        for (const auto &polygon : overlap)
                            for (auto v : polygon)
                            {
                                const float station = builder::lane_policy::Station(
                                    lane->centerline,
                                    {float(v.x), lane->centerline[k - 1].y, float(v.y)});
                                if (std::abs(station - boundary) > T().crossingSearchDistance)
                                    continue;
                                limit = forward ? std::min(limit, station - T().crossingClearance)
                                                : std::max(limit, station + T().crossingClearance);
                            }
                    }
                    unsigned signalGroup{};
                    if (!connection && j.controls.signalsEnabled) {
                        for (const auto& control:j.controls.incoming)
                            if (control.approach==a.id && control.laneIndex==NoLaneIndex)
                                signalGroup=control.signalGroup;
                        for (const auto& control:j.controls.incoming)
                            if (control.approach==a.id && control.laneIndex==p.definitionLaneIndex)
                                signalGroup=control.signalGroup;
                    }
                    if (signalGroup) {
                        const float sign=forward ? -1.f : 1.f;
                        const float stopNear=limit-sign*T().stopLineOffset, stopFar=stopNear+sign*T().stopLineLength;
                        // The stopping zone and arrow position survive a design that omits its stop line.
                        if (materials.stopLine) {
                            Decal line{Kind::StopLine,ps->id,pl->definitionLaneIndex,j.id,materials.stopLine};
                            line.approach=a.id;
                            // Installed atlas: full-width solid band at Y29..122 in
                            // a 512x1024 texture. Crop its blank area, not the lane.
                            if (!PrepareLaneMarking(line,*ps,*pl,std::min(stopNear,stopFar),std::max(stopNear,stopFar),
                                lookup.Network(ps->id),next,pl->widthMeters,29.f/1024.f,123.f/1024.f)) {
                                fail(j.id,ps->id,pl->definitionLaneIndex,Kind::StopLine,FailureReason::Geometry);continue;
                            }
                            if (!line.vertices.empty()) next.push_back(std::move(line));
                        }
                        limit=stopFar+sign*T().stopLineArrowGap; // ROAD_MARKING_STOP_LINE_ARROW_GAP between arrow tip and stop line
                    }
                    void* material = mask ? materials.arrows[mask] : nullptr;
                    if (laneMergeBranch && mask) {
                        // Lane merge: merge arrow toward the host carriageway.
                        // A missing merge texture keeps the movement arrow.
                        if (const auto side = LaneMergeSide(j, a, p, *lane)) {
                            void* merge = *side ? materials.guidance.mergeLeft : materials.guidance.mergeRight;
                            if (merge) material = merge;
                        }
                    }
                    if (!mask && deadEnd) {
                        const auto side = MergeSide(movements, *s, a, p, *lane);
                        if (!side) {
                            // No same-direction neighbour continues: close the
                            // lane with the stop-line band unless a signal stop
                            // line already does. Same placement as that line.
                            if (signalGroup || !materials.guidance.laneEnd) continue;
                            const float sign=forward ? -1.f : 1.f;
                            const float endNear=limit-sign*T().stopLineOffset, endFar=endNear+sign*T().stopLineLength;
                            Decal line{Kind::StopLine,ps->id,pl->definitionLaneIndex,j.id,materials.guidance.laneEnd};
                            line.approach=a.id;
                            line.guidance=true;
                            if (!PrepareLaneMarking(line,*ps,*pl,std::min(endNear,endFar),std::max(endNear,endFar),
                                lookup.Network(ps->id),next,pl->widthMeters,29.f/1024.f,123.f/1024.f)) {
                                fail(j.id,ps->id,pl->definitionLaneIndex,Kind::StopLine,FailureReason::Geometry);continue;
                            }
                            if (!line.vertices.empty()) next.push_back(std::move(line));
                            continue;
                        }
                        // A missing merge texture disables only this arrow.
                        material = *side ? materials.guidance.mergeLeft : materials.guidance.mergeRight;
                    }
                    if (!material) continue;
                    float upstream = forward ? 0 : builder::lane_policy::Length(pl->centerline);
                    for (auto cut : lookup.Cuts(ps->id,*pl))
                    {
                        if (forward && cut.second < limit)
                            upstream = std::max(upstream, cut.second);
                        if (!forward && cut.first > limit)
                            upstream = std::min(upstream, cut.first);
                    }
                    const float available = forward ? limit - upstream : upstream - limit;
                    const float width = std::min({rampPaint && mask ? rampPaint->width : T().arrowMaxWidth, pl->widthMeters, available * .5f});
                    if (width < T().arrowMinWidth)
                        continue;
                    const float begin = forward ? limit - width * T().arrowLengthFactor : limit;
                    Decal d{Kind::Arrow, ps->id, pl->definitionLaneIndex, j.id, material};
                    d.approach=a.id;
                    // Lane-merge junction arrows are guidance (host straight and
                    // split arrows, the ramp merge arrow): they do not wipe the
                    // repeats of a whole (unsplit) host road.
                    d.guidance=!mask || (laneMergeJunction && guidance);
                    if(!LaneDecal(d, *ps, *pl, begin, begin + T().arrowLengthFactor * width, {}, crosswalks, width)) {
                        fail(j.id,ps->id,pl->definitionLaneIndex,Kind::Arrow,FailureReason::Geometry);continue;
                    }
                    if (!d.vertices.empty())
                        next.push_back(std::move(d));
                    } catch(const std::bad_alloc&) {throw;}
                    catch(...) {fail(j.id,s->id,lane->definitionLaneIndex,Kind::Arrow,FailureReason::Geometry);}
                }
        }
        // Unfed departing lanes: a straight arrow just past the junction shows
        // the travel direction. Runs after all end-of-lane paint so a short
        // lane keeps its turn/merge arrow and the start arrow yields instead.
        if (guidance && materials.arrows[1])
            for (const auto &j : network.junctions)
            {
                if ((scope&&!selectedJunctions.contains(j.id))||IsManagedTurnaroundJunction(j))
                    continue;
                const bool connection = IsManagedReceivingRoadContinuation(j);
                const LaneMovements movements{j, lookup.lanes};
                const bool laneMergeJunction = !connection && IsManagedLaneMergeJunction(j);
                for (const auto &a : j.approaches)
                    for (const auto &p : a.ports)
                    {
                        const auto *s = lookup.Segment(a.segmentId);
                        const auto *lane = s ? Lane(*s, p.definitionLaneIndex) : nullptr;
                        if (!lane || !lane->supportsRoadMarkings || !builder::lane_policy::Vehicle(*lane) ||
                            lane->centerline.size() < 2 || !Departing(a, *lane) ||
                            movements.Any(a, p, false))
                            continue;
                        if(!valid(j.id,s->id,*lane,Kind::Arrow))continue;
                        const bool laneMergeBranch = laneMergeJunction &&
                            a.kind == ManagedJunctionApproachKind::Branch && a.laneMerge;
                        try {
                        const float length = builder::lane_policy::Length(lane->centerline);
                        const float boundary =
                            builder::lane_policy::Station(lane->centerline, ManagedJunctionBoundaryPosition(p));
                        const bool forward = lane->direction == ManagedLaneDirection::AToB;
                        float start = boundary + (forward ? T().startArrowOffset : -T().startArrowOffset);
                        if (laneMergeBranch) {
                            // A wrong-way split taper is unfed: close it with the
                            // lane-end band from its clear point (possibly on a
                            // chain piece), 0.5 m away from the join; no start arrow.
                            std::optional<LaneMergePaint> band;
                            if (materials.guidance.laneEnd)
                                band = LaneMergePaintPlacement(lookup, a, *s, *lane, boundary, false);
                            if (!band) continue;
                            const auto& bs = *band->segment;
                            const auto& bl = *band->lane;
                            const float bandNear = band->edge;
                            const float bandFar = bandNear + (band->joinAtA ? T().stopLineLength : -T().stopLineLength);
                            Decal line{Kind::StopLine,bs.id,bl.definitionLaneIndex,j.id,materials.guidance.laneEnd};
                            line.approach=a.id;
                            line.guidance=true;
                            if (!PrepareLaneMarking(line,bs,bl,std::min(bandNear,bandFar),std::max(bandNear,bandFar),
                                lookup.Network(bs.id),next,bl.widthMeters,29.f/1024.f,123.f/1024.f)) {
                                fail(j.id,bs.id,bl.definitionLaneIndex,Kind::StopLine,FailureReason::Geometry);continue;
                            }
                            if (!line.vertices.empty()) next.push_back(std::move(line));
                            continue;
                        }
                        // Advance downstream of any crossing touching the mouth.
                        for (std::size_t k = 1; k < lane->centerline.size(); ++k)
                        {
                            const auto overlap =
                                IntersectLocal(PathsD{Path(Quad(lane->centerline[k - 1], lane->centerline[k],
                                                           lane->widthMeters))}, crosswalks);
                            for (const auto &polygon : overlap)
                                for (auto v : polygon)
                                {
                                    const float station = builder::lane_policy::Station(
                                        lane->centerline,
                                        {float(v.x), lane->centerline[k - 1].y, float(v.y)});
                                    if (std::abs(station - boundary) > T().crossingSearchDistance)
                                        continue;
                                    start = forward ? std::max(start, station + T().crossingClearance)
                                                    : std::min(start, station - T().crossingClearance);
                                }
                        }
                        float end = forward ? length : 0;
                        for (auto cut : lookup.Cuts(s->id,*lane))
                        {
                            if (forward && cut.second > start)
                                end = std::min(end, std::max(start, cut.first));
                            if (!forward && cut.first < start)
                                end = std::max(end, std::min(start, cut.second));
                        }
                        // Stay one metre clear of this lane's other junction paint.
                        const auto avoid = [&](const Decal& other) {
                            if (other.segment != s->id || other.lane != lane->definitionLaneIndex ||
                                (other.kind != Kind::Arrow && other.kind != Kind::StopLine) ||
                                other.vertices.empty())
                                return;
                            const auto [lo, hi] = DecalStations(other, *lane);
                            if (forward && hi > start) end = std::min(end, lo - T().paintClearance);
                            if (!forward && lo < start) end = std::max(end, hi + T().paintClearance);
                        };
                        for (const auto& other : next) avoid(other);
                        if (scope) for (const auto& other : scope->retainedCrossings) avoid(other);
                        const float available = forward ? end - start : start - end;
                        const float width = std::min({T().arrowMaxWidth, lane->widthMeters, available * .5f});
                        if (width < T().arrowMinWidth)
                            continue;
                        const float begin = forward ? start : start - width * T().arrowLengthFactor;
                        Decal d{Kind::Arrow, s->id, lane->definitionLaneIndex, j.id, materials.arrows[1]};
                        d.approach=a.id;
                        d.guidance=true;
                        if(!LaneDecal(d, *s, *lane, begin, begin + T().arrowLengthFactor * width, {}, crosswalks, width)) {
                            fail(j.id,s->id,lane->definitionLaneIndex,Kind::Arrow,FailureReason::Geometry);continue;
                        }
                        if (!d.vertices.empty())
                            next.push_back(std::move(d));
                        } catch(const std::bad_alloc&) {throw;}
                        catch(...) {fail(j.id,s->id,lane->definitionLaneIndex,Kind::Arrow,FailureReason::Geometry);}
                    }
            }
        std::unordered_set<WorldSegmentId> arrowSegments;
        std::map<std::pair<WorldSegmentId,std::uint32_t>,std::vector<const Decal*>> reserved;
        for(const auto& d:next) {
            if(d.kind==Kind::Arrow&&!d.guidance)arrowSegments.insert(d.segment);
            if(d.kind==Kind::Arrow||d.kind==Kind::StopLine)reserved[{d.segment,d.lane}].push_back(&d);
        }
        // Retained paint is needed when a scoped road has unchanged junctions.
        if(scope)for(const auto& d:scope->retainedCrossings) {
            if(d.kind==Kind::Arrow&&!d.guidance)arrowSegments.insert(d.segment);
            if(d.kind==Kind::Arrow||d.kind==Kind::StopLine)reserved[{d.segment,d.lane}].push_back(&d);
        }
        // Appending repeats must not invalidate reserved pointers into next.
        std::map<std::pair<WorldSegmentId,std::uint32_t>,std::vector<Decal>> reservedCopy;
        for(const auto& [key,values]:reserved)for(const auto* d:values)reservedCopy[key].push_back(*d);
        // Repeats are collected apart and appended last, so marker pointers
        // into next stay valid while the clearance reads them.
        std::vector<Decal> repeated;
        std::optional<MarkerClearance> clearance;
        if (drawOneWayArrows && materials.oneWay && materials.interval > 0) {
            // ROAD_MARKING_ARROW_MARKER_CLEARANCE: repeated one-way arrows are left out this close to a junction arrow.
            const auto markerClearance = DirectionArrowMarkerClearance();
            if (!markerClearance) return false;
            std::map<LaneKey,std::vector<const Decal*>> markers;
            for(const auto& d:next)if(d.kind==Kind::Arrow&&!d.vertices.empty())markers[{d.segment,d.lane}].push_back(&d);
            if(scope)for(const auto& d:scope->retainedCrossings)
                if(d.kind==Kind::Arrow&&!d.vertices.empty())markers[{d.segment,d.lane}].push_back(&d);
            clearance.emplace(lookup,std::move(markers),*markerClearance);
        }
        if (clearance)
            for (const auto &s : segments)
            {
                if ((scope&&!selectedSegments.contains(s.id))||!s.content || arrowSegments.contains(s.id))
                    continue;
                for (const auto &lane : s.content->lanes)
                {
                    if ((!lane.oneWayMarkingsEnabled && !AutomaticDirections(*s.content, lane)) || !lane.supportsRoadMarkings ||
                        !builder::lane_policy::Vehicle(lane) || lane.centerline.size() < 2)
                        continue;
                    if(!valid(0,s.id,lane,Kind::Repeated))continue;
                    try {
                    auto* work = sampling ? sampling->work : nullptr;
                    std::optional<RepeatedLaneSampling> prepared;
                    if (!(sampling && sampling->denseReference)) {
                        try { prepared.emplace(s,lane,work); }
                        catch (const std::bad_alloc&) {} // Preserve the previous dense fallback.
                    }
                    auto excluded = lookup.Cuts(s.id,lane);
                    // Reserve junction arrow footprints as well as crossing strips.
                    for (const auto &d : reservedCopy[{s.id,lane.definitionLaneIndex}])
                        {
                            float lo = 1e30f, hi = -1e30f;
                            for (const auto &v : d.vertices)
                            {
                                const float p = builder::lane_policy::Station(
                                    lane.centerline, {v.position[0], v.position[1], v.position[2]});
                                lo = std::min(lo, p);
                                hi = std::max(hi, p);
                            }
                            excluded.emplace_back(lo - T().paintClearance, hi + T().paintClearance);
                        }
                    const float width = std::min(T().arrowMaxWidth, lane.widthMeters),
                                length = prepared ? prepared->stations.back() : builder::lane_policy::Length(lane.centerline);
                    auto blocked = clearance->Blocked(s.id, lane);
                    // A lane-merge taper shows no direction arrow before its clear point.
                    LaneMergeRampBlocked(lookup, s.id, lane, width, blocked);
                    for (float center : RepeatStationsWithLength(lane, materials.interval,length))
                    {
                        if (center - width < 0 || center + width > length)
                            continue;
                        // A marker arrow nearby already shows the direction.
                        if (std::any_of(blocked.begin(), blocked.end(), [&](const auto& range) {
                                return center + width > range.first && center - width < range.second;
                            }))
                            continue;
                        if(!DirectionDecals(repeated,s,lane,materials.oneWay,center,width,excluded,crosswalks,
                            prepared ? &*prepared : nullptr,work))
                            fail(0,s.id,lane.definitionLaneIndex,Kind::Repeated,FailureReason::Geometry);
                    }
                    } catch(const std::bad_alloc&) {throw;}
                    catch(...) {fail(0,s.id,lane.definitionLaneIndex,Kind::Repeated,FailureReason::Geometry);}
                }
            }
        next.insert(next.end(), std::make_move_iterator(repeated.begin()), std::make_move_iterator(repeated.end()));
        output = std::move(next);
        if(failures)*failures=std::move(rejected);
        return true;
    }
    catch (...)
    {
        return false;
    }
}
} // namespace wo_infrastructure::rendering::road_markings
