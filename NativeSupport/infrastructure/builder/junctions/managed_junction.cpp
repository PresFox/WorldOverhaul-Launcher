#include "builder/junctions/managed_junction.h"
#include "builder/core/builder_constants.h"
#include "builder/tools/lane_merge_policy.h"
#include "builder/roads/managed_definition_facts.h"
#include "router/traffic/traffic_control_validation.h"
#include "router/traffic/traffic_category_id.h"

#include <algorithm>
#include <atomic>
#include <cmath>
#include <limits>
#include <numbers>
#include <iterator>
#include <map>
#include <optional>
#include <set>
#include <stdexcept>
#include <tuple>

namespace wo_infrastructure::builder::segment_ownership {
namespace {

namespace bcc = builder_core::constants;
constexpr const char* ConstantsSite = "managed_junction";
// A builder constant (builder_constants.ini). nullopt: the key is missing (reported once by the helper); the caller
// refuses the junction work that needs it.
std::optional<float> Const(const bcc::Key key) noexcept { return bcc::RequireFloat(key, ConstantsSite); }
// An angle constant in degrees as the cosine of that angle, kept a hair inside the limit so a direction exactly on the
// limit still counts as within it (the former literals were the cosine rounded down).
constexpr float AngleTolerance = 1.0e-6f;
std::optional<float> CosineLimit(const bcc::Key key) noexcept {
    const auto degrees = bcc::RequireDouble(key, ConstantsSite);
    if (!degrees) return std::nullopt;
    return static_cast<float>(std::cos(*degrees * std::numbers::pi / 180.0)) - AngleTolerance;
}

bool Finite(const ManagedFloat3& value) noexcept {
    return std::isfinite(value.x) && std::isfinite(value.y) &&
        std::isfinite(value.z);
}

float LengthSquared(const ManagedFloat3& value) noexcept {
    return value.x * value.x + value.y * value.y + value.z * value.z;
}

ManagedFloat3 Normalize(const ManagedFloat3& value) noexcept {
    const float lengthSquared = LengthSquared(value);
    if (!std::isfinite(lengthSquared) || lengthSquared <= 1.0e-8f) return {};
    const float inverse = 1.0f / std::sqrt(lengthSquared);
    return {value.x * inverse, value.y * inverse, value.z * inverse};
}

ManagedFloat3 Add(const ManagedFloat3& left,
    const ManagedFloat3& right) noexcept {
    return {left.x + right.x, left.y + right.y, left.z + right.z};
}

ManagedFloat3 Subtract(const ManagedFloat3& left,
    const ManagedFloat3& right) noexcept {
    return {left.x - right.x, left.y - right.y, left.z - right.z};
}

ManagedFloat3 Scale(const ManagedFloat3& value, const float amount) noexcept {
    return {value.x * amount, value.y * amount, value.z * amount};
}

float Distance(const ManagedFloat3& left,
    const ManagedFloat3& right) noexcept {
    return std::sqrt(LengthSquared(Subtract(right, left)));
}

ManagedFloat3 Bezier(const ManagedFloat3& p0, const ManagedFloat3& p1,
    const ManagedFloat3& p2, const ManagedFloat3& p3,
    const float t) noexcept {
    const float u = 1.0f - t;
    return Add(Add(Scale(p0, u * u * u), Scale(p1, 3.0f * u * u * t)),
        Add(Scale(p2, 3.0f * u * t * t), Scale(p3, t * t * t)));
}

std::vector<ManagedFloat3> BuildMovementCurve(
    const ManagedJunctionPort& from,
    const ManagedJunctionPort& to) {
    // ROAD_JUNCTION_CURVE_*, ROAD_JUNCTION_UTURN_*: a missing key builds no curve (the movement is then dropped by
    // SanitizeMovements / ValidateManagedJunction).
    const auto separationFactor = Const(bcc::Key::ROAD_JUNCTION_CURVE_HANDLE_SEPARATION_FACTOR);
    const auto widthFactor = Const(bcc::Key::ROAD_JUNCTION_CURVE_HANDLE_WIDTH_FACTOR);
    const auto uturnMinimum = Const(bcc::Key::ROAD_JUNCTION_UTURN_MIN_HANDLE);
    const auto uturnLateral = Const(bcc::Key::ROAD_JUNCTION_UTURN_LATERAL_FACTOR);
    const auto segments = bcc::RequireInt(bcc::Key::ROAD_JUNCTION_CURVE_SEGMENTS, ConstantsSite);
    if (!separationFactor || !widthFactor || !uturnMinimum || !uturnLateral || !segments || *segments < 1) return {};
    const auto fromInward = from.boundary ? from.boundary->outwardTangent :
        Normalize(Subtract(from.outwardGuide, from.worldPosition));
    const auto toInward = to.boundary ? to.boundary->outwardTangent :
        Normalize(Subtract(to.outwardGuide, to.worldPosition));
    const auto p0 = ManagedJunctionBoundaryPosition(from);
    const auto p3 = ManagedJunctionBoundaryPosition(to);
    const float separation = Distance(p0, p3);
    float handle = std::min(separation * *separationFactor,
        std::max(from.widthMeters, to.widthMeters) * *widthFactor);
    auto p1 = Add(p0, Scale(fromInward, -handle));
    auto p2 = Add(p3, Scale(toInward, -handle));
    // P10 (OD-8): a U-turn back onto its own two-way lane starts and ends at one
    // point; a teardrop ahead of it (swinging left, then back) keeps a real length.
    // Only a reversal is one: both ends face out the same way. A host lane's through
    // movement at a no-split lane-merge station also starts and ends at one point on
    // one lane, but its ends face opposite ways; it stays the zero-length step
    // (a teardrop there sent every straight-on vehicle round a loop, live 2026-10-28).
    const bool reverses = fromInward.x * toInward.x + fromInward.z * toInward.z > 0.0f;
    if (from.laneId == to.laneId && from.definitionLaneIndex == to.definitionLaneIndex &&
        separation <= 0.01f && reverses) {
        const auto ahead = Normalize(ManagedFloat3{-fromInward.x, 0.0f, -fromInward.z});
        if (LengthSquared(ahead) > 0.5f) {
            const ManagedFloat3 left{-ahead.z, 0.0f, ahead.x};
            handle = std::max(from.widthMeters * *widthFactor, *uturnMinimum);
            p1 = Add(p0, Add(Scale(ahead, handle), Scale(left, -*uturnLateral * handle)));
            p2 = Add(p0, Add(Scale(ahead, handle), Scale(left, *uturnLateral * handle)));
        }
    }
    std::vector<ManagedFloat3> result;
    const auto count = static_cast<std::uint32_t>(*segments);
    result.reserve(count + 1);
    for (std::uint32_t index = 0; index <= count; ++index)
        result.push_back(Bezier(p0, p1, p2, p3,
            static_cast<float>(index) / static_cast<float>(count)));
    return result;
}

ManagedLaneCapability Intersection(const ManagedLaneCapability left,
    const ManagedLaneCapability right) noexcept {
    return static_cast<ManagedLaneCapability>(
        static_cast<std::uint64_t>(left) &
        static_cast<std::uint64_t>(right));
}

bool Any(const ManagedLaneCapability value) noexcept {
    return value != ManagedLaneCapability::None;
}

bool Arriving(const ManagedJunctionPort& port) {
    return port.travel==ManagedEndpointTravel::None || HasTravel(port.travel,ManagedEndpointTravel::Enter);
}
bool Departing(const ManagedJunctionPort& port) {
    return port.travel==ManagedEndpointTravel::None || HasTravel(port.travel,ManagedEndpointTravel::Exit);
}

ManagedLaneCapability LaneCapabilities(const ManagedLane& lane) noexcept {
    return static_cast<ManagedLaneCapability>(lane.capabilityBits);
}

ManagedEndpointTravel TravelAtSide(const ManagedLaneDirection direction,
    const ManagedEndpointSide side) noexcept {
    if (direction == ManagedLaneDirection::Both)
        return ManagedEndpointTravel::Enter | ManagedEndpointTravel::Exit;
    ManagedEndpointTravel result = ManagedEndpointTravel::None;
    if ((side == ManagedEndpointSide::A &&
            direction == ManagedLaneDirection::BToA) ||
        (side == ManagedEndpointSide::B &&
            direction == ManagedLaneDirection::AToB))
        result = result | ManagedEndpointTravel::Enter;
    if ((side == ManagedEndpointSide::A &&
            direction == ManagedLaneDirection::AToB) ||
        (side == ManagedEndpointSide::B &&
            direction == ManagedLaneDirection::BToA))
        result = result | ManagedEndpointTravel::Exit;
    return result;
}

}  // namespace

// JUNCTION_ROUND.md C0.2 (declared in the header): the straight branch of Classify.
ManagedEndpointMovement ManagedJunctionStraightLabel(const ManagedJunctionApproach& source,
    const ManagedJunctionApproach& destination, const ManagedLaneCapability capabilities) noexcept {
    const auto count = [capabilities](const ManagedJunctionApproach& approach) {
        return static_cast<std::size_t>(std::count_if(
            approach.ports.begin(), approach.ports.end(),
            [capabilities](const auto& port) {
                return Any(Intersection(port.capabilities, capabilities));
            }));
    };
    const auto sourceCount = count(source);
    const auto destinationCount = count(destination);
    if (sourceCount > destinationCount)
        return ManagedEndpointMovement::Merge;
    if (sourceCount < destinationCount)
        return ManagedEndpointMovement::Diverge;
    return ManagedEndpointMovement::Continue;
}

namespace {

// `straightCosine`: CosineLimit(ROAD_JUNCTION_STRAIGHT_ANGLE); a movement within that angle is straight on.
ManagedEndpointMovement Classify(const ManagedJunctionApproach& source,
    const ManagedJunctionApproach& destination,
    const ManagedLaneCapability capabilities, const float straightCosine) noexcept {
    const auto from = Normalize(source.outwardTangent);
    const auto to = Normalize(destination.outwardTangent);
    // Vehicles arrive opposite the source's outward tangent and leave along
    // the destination's outward tangent.
    const float dot = -from.x * to.x - from.z * to.z;
    if (dot > straightCosine) return ManagedJunctionStraightLabel(source, destination, capabilities);
    const float cross = (-from.x) * to.z - (-from.z) * to.x;
    return cross >= 0.0f ? ManagedEndpointMovement::Left :
        ManagedEndpointMovement::Right;
}

std::vector<TrafficCategoryId> IntersectCategories(
    const std::vector<TrafficCategoryId>& first,
    const std::vector<TrafficCategoryId>& second) {
    std::vector<TrafficCategoryId> left = first;
    std::vector<TrafficCategoryId> right = second;
    std::sort(left.begin(), left.end());
    std::sort(right.begin(), right.end());
    left.erase(std::unique(left.begin(), left.end()), left.end());
    right.erase(std::unique(right.begin(), right.end()), right.end());
    // ALL imposes no restriction; an empty list still permits nothing.
    // Resolve against concrete lane categories before publishing graph access.
    if (HasAllTrafficCategories(left)) return right;
    if (HasAllTrafficCategories(right)) return left;
    std::vector<TrafficCategoryId> result;
    std::set_intersection(left.begin(), left.end(), right.begin(), right.end(),
        std::back_inserter(result));
    return result;
}

bool Matches(const ManagedJunctionApproach& approach,
    const ManagedJunctionLaneRef& lane) noexcept {
    return approach.segmentId == lane.segmentId &&
        approach.segmentSide == lane.side &&
        std::any_of(approach.ports.begin(), approach.ports.end(),
            [&](const auto& port) {
                return port.definitionLaneIndex == lane.definitionLaneIndex;
            });
}

float OppositeScore(const ManagedJunctionApproach& first,
    const ManagedJunctionApproach& second) noexcept {
    const auto a = Normalize(first.outwardTangent);
    const auto b = Normalize(second.outwardTangent);
    return -(a.x * b.x + a.z * b.z);
}

// A lane merge/split branch (decided and stored at placement, see
// lane_merge_policy.h) is a lane taper on the adjacent same-direction host
// lane, never a crossing junction (user rules 2026-10-07: trucks crossed a
// whole bridge to reach an off-ramp on the far side; the decision is taken
// once and never re-derived from geometry). Returns the host end that pairs
// with the branch: the host approach whose outward tangent is most nearly
// opposite the branch's (upstream end of a split, downstream end of a merge).
// Any other branch is an ordinary junction arm and returns nullptr.
const ManagedJunctionApproach* ParallelBranchHost(const ManagedJunction& junction,
    const ManagedJunctionApproach& branch) noexcept {
    if (branch.kind != ManagedJunctionApproachKind::Branch || !branch.laneMerge) return nullptr;
    const auto b = Normalize(branch.outwardTangent);
    if (LengthSquared(b) < 0.5f) return nullptr;
    const ManagedJunctionApproach* host{};
    float hostScore = 0.0f;
    std::size_t hosts{};
    for (const auto& other : junction.approaches) {
        if (other.id == branch.id || other.kind == ManagedJunctionApproachKind::Branch) continue;
        ++hosts;
        const auto o = Normalize(other.outwardTangent);
        const float dot = b.x * o.x + b.z * o.z;
        if (-dot > hostScore) { hostScore = -dot; host = &other; }
    }
    return hosts >= 2 ? host : nullptr;
}

using PortPair = std::pair<std::size_t, std::size_t>;

// A vehicle movement only exists from an arriving to a departing lane; the
// graph drops every other pairing (CanEnter/CanExit). Allocating such a pair
// spent the destination lane, so on a two-way road the outbound lanes nearest
// a branch took every branch lane and the inbound lanes were left without a
// turn (no turn arrow, and no route into the branch). Direction-free
// pedestrian pairs keep their physical correspondence.
constexpr auto kTrafficCapabilities = ManagedLaneCapability::RoadVehicles |
    ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley;

bool DirectedPair(const ManagedJunctionPort& from, const ManagedJunctionPort& to,
    const ManagedLaneCapability permitted) {
    return !Any(Intersection(permitted, kTrafficCapabilities)) ||
        (Arriving(from) && Departing(to));
}

// Straight correspondence by index shift. It stays purely physical (travel
// policy must not re-pair lanes). Traffic lanes and pedestrian-only strips are
// aligned as separate groups: counted together, sidewalk pairs could outvote
// the lane alignment where the two roads differ in width.
bool TrafficPort(const ManagedJunctionPort& port) noexcept {
    return Any(Intersection(port.capabilities, kTrafficCapabilities));
}

const ManagedJunctionPort* PortOf(const ManagedJunction& junction,
    const ManagedJunctionPortRef& reference) noexcept {
    for (const auto& approach : junction.approaches)
        if (approach.id == reference.approachId)
            for (const auto& port : approach.ports)
                if (port.definitionLaneIndex == reference.definitionLaneIndex) return &port;
    return nullptr;
}

// P10 (OD-8): a U-turn stays on one approach, from an arriving onto a departing
// vehicle lane by the current lane direction (port travel). It may return on its
// own lane only when that lane runs both ways (travel Enter and Exit).
bool ValidUTurn(const ManagedJunction& junction,
    const ManagedJunctionMovement& movement) noexcept {
    if (movement.movement != ManagedEndpointMovement::UTurn ||
        movement.from.approachId != movement.to.approachId) return false;
    const auto* from = PortOf(junction, movement.from);
    const auto* to = PortOf(junction, movement.to);
    return from && to && TrafficPort(*from) && TrafficPort(*to) &&
        HasTravel(from->travel, ManagedEndpointTravel::Enter) &&
        HasTravel(to->travel, ManagedEndpointTravel::Exit);
}

std::vector<std::size_t> PortGroup(const std::vector<const ManagedJunctionPort*>& ports,
    const bool traffic) {
    std::vector<std::size_t> result;
    for (std::size_t i = 0; i < ports.size(); ++i)
        if (TrafficPort(*ports[i]) == traffic) result.push_back(i);
    return result;
}

// Equal-overlap alternatives (the same pair count within this total distance)
// are physically indistinguishable; only then may travel direction decide.
constexpr float kOverlapTieMeters = 0.05f;
std::size_t DirectedCount(const std::vector<const ManagedJunctionPort*>& first,
    const std::vector<const ManagedJunctionPort*>& second,
    const std::vector<PortPair>& pairs) {
    return static_cast<std::size_t>(std::count_if(pairs.begin(), pairs.end(),
        [&](const PortPair& pair) {
            return Arriving(*first[pair.first]) && Departing(*second[pair.second]);
        }));
}

// Best index shift of two ordered groups: most compatible pairs, then the
// shortest total distance. For traffic groups an equal-overlap tie is broken
// by the number of arriving->departing pairs (a one-way road must not keep a
// wrong-way continuation that the graph will drop).
std::vector<PortPair> ShiftAlign(
    const std::vector<const ManagedJunctionPort*>& first,
    const std::vector<const ManagedJunctionPort*>& second,
    const std::vector<std::size_t>& a, const std::vector<std::size_t>& b,
    const bool directed = false) {
        std::vector<PortPair> best;
        float bestDistance = std::numeric_limits<float>::infinity();
        std::size_t bestDirected{};
        const auto firstCount = static_cast<std::ptrdiff_t>(a.size());
        const auto secondCount = static_cast<std::ptrdiff_t>(b.size());
        for (std::ptrdiff_t shift = -secondCount + 1;
             shift < firstCount; ++shift) {
            std::vector<PortPair> candidate;
            float distance{};
            for (std::ptrdiff_t firstIndex = 0;
                 firstIndex < firstCount; ++firstIndex) {
                const auto secondIndex = firstIndex - shift;
                if (secondIndex < 0 || secondIndex >= secondCount) continue;
                const auto from = a[static_cast<std::size_t>(firstIndex)];
                const auto to = b[static_cast<std::size_t>(secondIndex)];
                if (!Any(Intersection(first[from]->capabilities,
                        second[to]->capabilities)))
                    continue;
                candidate.emplace_back(from, to);
                distance += Distance(first[from]->worldPosition,
                    second[to]->worldPosition);
            }
            const std::size_t candidateDirected = directed ?
                DirectedCount(first, second, candidate) : 0;
            bool better = candidate.size() > best.size();
            if (!better && candidate.size() == best.size() && !candidate.empty()) {
                if (directed && std::abs(distance - bestDistance) <= kOverlapTieMeters &&
                    candidateDirected != bestDirected)
                    better = candidateDirected > bestDirected;
                else better = distance < bestDistance;
            }
            if (better) {
                best = std::move(candidate);
                bestDistance = distance;
                bestDirected = candidateDirected;
            }
        }
        return best;
}

std::vector<PortPair> MaximumOverlap(
    const std::vector<const ManagedJunctionPort*>& first,
    const std::vector<const ManagedJunctionPort*>& second) {
    std::vector<PortPair> result;
    for (const bool traffic : {true, false}) {
        const auto best = ShiftAlign(first, second,
            PortGroup(first, traffic), PortGroup(second, traffic), traffic);
        result.insert(result.end(), best.begin(), best.end());
    }
    std::sort(result.begin(), result.end());
    return result;
}

float LateralPosition(const ManagedJunctionApproach& approach,
    const ManagedJunctionPort& port, const bool arriving) noexcept {
    auto travel = Normalize(approach.outwardTangent);
    if (arriving) travel = Scale(travel, -1.0f);
    const ManagedFloat3 left{-travel.z, 0.0f, travel.x};
    return port.worldPosition.x * left.x + port.worldPosition.z * left.z;
}

// A transition joins overlapping physical strips, not two packed arrays of
// vehicle lanes. A missing strip must not shift every following correspondence.
// Pedestrian-only strips are matched as their own ordered group: across a width
// change the sidewalks of both roads no longer overlap, yet still continue.
std::vector<PortPair> TransitionOverlap(
    const std::vector<const ManagedJunctionPort*>& first,
    const std::vector<const ManagedJunctionPort*>& second,
    const ManagedFloat3& lateral) {
    const auto x=PortGroup(first,true), y=PortGroup(second,true);
    struct Match { std::vector<PortPair> pairs; double distance{}; std::size_t directed{}; };
    std::vector<std::vector<Match>> table(x.size()+1,
        std::vector<Match>(y.size()+1));
    // Equal physical overlap: prefer arriving->departing traffic pairs.
    const auto better=[](const Match& a,const Match& b) {
        if(a.pairs.size()!=b.pairs.size())return a.pairs.size()>b.pairs.size();
        if(std::abs(a.distance-b.distance)<=kOverlapTieMeters && a.directed!=b.directed)
            return a.directed>b.directed;
        return a.distance<b.distance;
    };
    for(std::size_t i=1;i<=x.size();++i) for(std::size_t j=1;j<=y.size();++j) {
        auto best=table[i-1][j];
        if(better(table[i][j-1],best)) best=table[i][j-1];
        const auto& a=*first[x[i-1]]; const auto& b=*second[y[j-1]];
        const auto delta=Subtract(a.worldPosition,b.worldPosition);
        const float across=std::abs(delta.x*lateral.x+delta.z*lateral.z);
        if(Any(Intersection(a.capabilities,b.capabilities)) &&
            across < (a.widthMeters+b.widthMeters)*0.5f-0.001f) {
            auto candidate=table[i-1][j-1];
            candidate.pairs.emplace_back(x[i-1],y[j-1]);
            candidate.distance+=Distance(a.worldPosition,b.worldPosition);
            candidate.directed+=Arriving(a)&&Departing(b) ? 1:0;
            if(better(candidate,best)) best=std::move(candidate);
        }
        table[i][j]=std::move(best);
    }
    auto result=std::move(table.back().back().pairs);
    const auto walks=ShiftAlign(first,second,PortGroup(first,false),PortGroup(second,false));
    result.insert(result.end(),walks.begin(),walks.end());
    std::sort(result.begin(),result.end());
    return result;
}

std::vector<std::size_t> TurnPortOrder(
    const ManagedJunctionApproach& approach,
    const std::set<std::uint32_t>& straightUsed,
    const bool arriving, const bool leftTurn) {
    std::vector<std::size_t> result(approach.ports.size());
    for (std::size_t index = 0; index < result.size(); ++index)
        result[index] = index;
    std::stable_sort(result.begin(), result.end(),
        [&](const std::size_t left, const std::size_t right) {
            const bool leftUnused = !straightUsed.contains(
                approach.ports[left].definitionLaneIndex);
            const bool rightUnused = !straightUsed.contains(
                approach.ports[right].definitionLaneIndex);
            if (leftUnused != rightUnused) return leftUnused;
            const float leftPosition = LateralPosition(approach,
                approach.ports[left], arriving);
            const float rightPosition = LateralPosition(approach,
                approach.ports[right], arriving);
            return leftTurn ? leftPosition > rightPosition :
                leftPosition < rightPosition;
        });
    return result;
}

// Keep the physical curves for paving/transit rendering, but restrict the
// actual movement access consumed by routing and arrow generation. Allocation
// is per category so a bus lane cannot take away the only car-accessible turn.
void AssignRoadTurnLanes(ManagedJunction& junction) {
    struct Row {
        ManagedJunctionMovement* movement;
        const ManagedJunctionPort* from;
        bool boundEndpointContinuation{};
    };
    using Target=std::pair<ManagedEndpointMovement,ManagedJunctionApproachId>;
    const auto straight=[](auto m) {return m==ManagedEndpointMovement::Continue ||
        m==ManagedEndpointMovement::Merge || m==ManagedEndpointMovement::Diverge;};
    const auto contains=[](const auto& categories,TrafficCategoryId category) {
        return HasAllTrafficCategories(categories) || std::find(categories.begin(),categories.end(),category)!=categories.end();
    };
    const auto tram=traffic::MakeTrafficCategoryId(L"TRAMS");
    const auto pedestrian=traffic::MakeTrafficCategoryId(L"PEDESTRIAN");
    const auto pedestrians=traffic::MakeTrafficCategoryId(L"PEDESTRIANS");
    const auto trolley=traffic::MakeTrafficCategoryId(L"TROLLEYBUSES");
    for (const auto& approach:junction.approaches) {
        std::vector<const ManagedJunctionPort*> ordered;
        for(const auto& p:approach.ports)ordered.push_back(&p);
        std::sort(ordered.begin(),ordered.end(),[](auto* a,auto* b){return a->definitionLaneIndex<b->definitionLaneIndex;});
        std::vector<std::vector<const ManagedJunctionPort*>> blocks;
        bool connected{};
        for(const auto* p:ordered) {
            if(!HasCapability(p->capabilities,ManagedLaneCapability::RoadVehicles) || !Arriving(*p)) {connected=false;continue;}
            if(!connected || blocks.back().back()->definitionLaneIndex+1!=p->definitionLaneIndex)blocks.emplace_back();
            blocks.back().push_back(p);connected=true;
        }
        for(const auto& block:blocks) {
            if(block.size()<2)continue;
            std::vector<Row> rows;
            std::set<TrafficCategoryId> categories;
            for(auto& m:junction.movements) {
                if(m.from.approachId!=approach.id || !HasCapability(m.capabilities,ManagedLaneCapability::RoadVehicles) ||
                    (!straight(m.movement) && m.movement!=ManagedEndpointMovement::Left && m.movement!=ManagedEndpointMovement::Right))continue;
                const auto from=std::find_if(block.begin(),block.end(),[&](auto* p){return p->definitionLaneIndex==m.from.definitionLaneIndex;});
                const auto destination=std::find_if(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a){return a.id==m.to.approachId;});
                if(from==block.end() || destination==junction.approaches.end())continue;
                const auto to=std::find_if(destination->ports.begin(),destination->ports.end(),[&](const auto& p){return p.definitionLaneIndex==m.to.definitionLaneIndex;});
                if(to==destination->ports.end() || !Departing(*to))continue;
                // ALL is an unbounded shared-mode policy, not a concrete road
                // category. Keep it intact rather than narrowing its meaning.
                if(HasAllTrafficCategories(m.allowedCategories))continue;
                // Two narrower roads can occupy separate groups of one wider
                // terminal. An inferred turn between those branches must not
                // take away their explicitly attached through lanes. Interior
                // junction bindings still follow ordinary turn allocation.
                const auto matchesPort=[](const auto& lane,const auto& end,const auto& port) {
                    return lane.segmentId==end.segmentId && lane.side==end.segmentSide &&
                        lane.definitionLaneIndex==port.definitionLaneIndex;
                };
                const bool boundEndpointContinuation=junction.compatibilityEndpointId &&
                    straight(m.movement) && approach.kind==ManagedJunctionApproachKind::SegmentEnd &&
                    destination->kind==ManagedJunctionApproachKind::SegmentEnd &&
                    std::any_of(junction.bindings.begin(),junction.bindings.end(),[&](const auto& binding) {
                        return (matchesPort(binding.first,approach,**from) && matchesPort(binding.second,*destination,*to)) ||
                            (matchesPort(binding.second,approach,**from) && matchesPort(binding.first,*destination,*to));
                    });
                // A host road running through a side junction keeps every
                // through lane (user decision 2026-10-08): its outer lane
                // becomes straight + turn, never turn-only. That is a split
                // host (receiving/interior arms) or any three-arm T, whose
                // straight movement is the through road (live: a roundabout T
                // of three plain segment ends, J 0xe3).
                const auto hostArm=[](ManagedJunctionApproachKind kind) {
                    return kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
                        kind==ManagedJunctionApproachKind::InteriorBefore ||
                        kind==ManagedJunctionApproachKind::InteriorAfter;
                };
                const bool hostRoadThrough=straight(m.movement) &&
                    ((hostArm(approach.kind) && hostArm(destination->kind)) ||
                     junction.approaches.size()==3);
                rows.push_back({&m,*from,boundEndpointContinuation || hostRoadThrough});
                for(auto category:m.allowedCategories)if(contains(m.supportedCategories,category) &&
                    category!=tram && category!=pedestrian && category!=pedestrians)categories.insert(category);
            }
            for(const auto category:categories) {
                std::map<Target,std::vector<const Row*>> turns;
                std::set<std::uint32_t> through,usable;
                std::map<ManagedJunctionApproachId,std::set<std::uint32_t>> throughTargets;
                bool wired=category==trolley && std::any_of(rows.begin(),rows.end(),[&](const auto& r) {
                    return contains(r.movement->allowedCategories,category) && HasCapability(r.movement->capabilities,ManagedLaneCapability::Trolley);
                });
                if(wired)for(const auto& r:rows)
                    if(!HasCapability(r.movement->capabilities,ManagedLaneCapability::Trolley))std::erase(r.movement->allowedCategories,category);
                for(const auto& r:rows) {
                    const auto& m=*r.movement;
                    if(!contains(m.allowedCategories,category) || !contains(m.supportedCategories,category) ||
                        (wired && !HasCapability(m.capabilities,ManagedLaneCapability::Trolley)))continue;
                    usable.insert(r.from->definitionLaneIndex);
                    if(straight(m.movement)) {
                        through.insert(r.from->definitionLaneIndex);
                        throughTargets[m.to.approachId].insert(r.from->definitionLaneIndex);
                    }
                    else turns[{m.movement,m.to.approachId}].push_back(&r);
                }
                if(turns.empty())continue;
                std::set<ManagedEndpointMovement> directions;
                for(const auto& [target,list]:turns)directions.insert(target.first);
                // A road with only a left (or right) exit can turn in parallel
                // on all lanes. A T stem with both exits divides its lanes.
                if(through.empty() && directions.size()==1)continue;
                std::vector<const ManagedJunctionPort*> physical;
                for(auto* p:block)if(usable.contains(p->definitionLaneIndex))physical.push_back(p);
                std::sort(physical.begin(),physical.end(),[&](auto* a,auto* b) {
                    const auto x=LateralPosition(approach,*a,true),y=LateralPosition(approach,*b,true);
                    return x!=y ? x>y:a->definitionLaneIndex<b->definitionLaneIndex;
                });
                std::map<Target,std::set<std::uint32_t>> selected;
                for(auto& [target,list]:turns) {
                    const bool left=target.first==ManagedEndpointMovement::Left;
                    std::sort(list.begin(),list.end(),[&](auto* a,auto* b) {
                        const auto x=LateralPosition(approach,*a->from,true),y=LateralPosition(approach,*b->from,true);
                        return x!=y ? (left ? x>y:x<y):a->from->definitionLaneIndex<b->from->definitionLaneIndex;
                    });
                    selected[target].insert(list.front()->from->definitionLaneIndex);
                    if(through.empty())for(const auto* row:list) {
                        const auto pos=static_cast<std::size_t>(std::find(physical.begin(),physical.end(),row->from)-physical.begin());
                        if(left ? pos<(physical.size()+1)/2:pos>=physical.size()/2)
                            selected[target].insert(row->from->definitionLaneIndex);
                    }
                }
                // An unmatched merge lane must still have an exit. Keep its
                // nearest available turn in addition to the ordinary outer lane.
                if(!through.empty())for(std::size_t pos=0;pos<physical.size();++pos) {
                    const auto index=physical[pos]->definitionLaneIndex;
                    if(through.contains(index))continue;
                    auto choice=turns.end();
                    for(auto it=turns.begin();it!=turns.end();++it) {
                        if(std::none_of(it->second.begin(),it->second.end(),[&](auto* r){return r->from->definitionLaneIndex==index;}))continue;
                        if(choice==turns.end())choice=it;
                        if((pos*2<physical.size())==(it->first.first==ManagedEndpointMovement::Left)){choice=it;break;}
                    }
                    if(choice!=turns.end())selected[choice->first].insert(index);
                }
                std::set<std::uint32_t> turnLanes;
                for(const auto& [target,lanes]:selected)turnLanes.insert(lanes.begin(),lanes.end());
                for(const auto& r:rows) {
                    auto& m=*r.movement;
                    if(!contains(m.allowedCategories,category))continue;
                    bool keep=true;
                    if(wired && !HasCapability(m.capabilities,ManagedLaneCapability::Trolley))keep=false;
                    else if(straight(m.movement)) {
                        const auto& candidates=throughTargets[m.to.approachId];
                        const bool dedicated=std::any_of(candidates.begin(),candidates.end(),[&](auto index){return !turnLanes.contains(index);});
                        keep=r.boundEndpointContinuation || !dedicated || !turnLanes.contains(r.from->definitionLaneIndex);
                    }
                    else {
                        const auto choice=selected.find({m.movement,m.to.approachId});
                        keep=choice!=selected.end() && choice->second.contains(r.from->definitionLaneIndex);
                    }
                    if(!keep)std::erase(m.allowedCategories,category);
                }
            }
        }
    }
}

}  // namespace

bool IsManagedJunctionEndKind(const ManagedJunctionApproachKind kind) noexcept {
    return kind==ManagedJunctionApproachKind::SegmentEnd ||
        kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
        kind==ManagedJunctionApproachKind::Branch;
}

bool IsManagedParallelBranch(const ManagedJunction& junction,
    const ManagedJunctionApproach& approach) noexcept {
    return ParallelBranchHost(junction, approach) != nullptr;
}

bool IsManagedLaneMergeJunction(const ManagedJunction& junction) noexcept {
    bool merge{};
    for (const auto& approach : junction.approaches) {
        if (approach.kind != ManagedJunctionApproachKind::Branch || IsManagedPedestrianBranch(approach)) continue;
        if (!IsManagedParallelBranch(junction, approach)) return false;
        merge = true;
    }
    return merge;
}

bool IsManagedLaneMergeMovement(const ManagedJunction& junction,
    const ManagedJunctionMovementId movement) noexcept {
    const auto found = std::find_if(junction.movements.begin(), junction.movements.end(),
        [&](const auto& m) { return m.id == movement; });
    if (found == junction.movements.end()) return false;
    const auto source = std::find_if(junction.approaches.begin(), junction.approaches.end(),
        [&](const auto& a) { return a.id == found->from.approachId; });
    return source != junction.approaches.end() && IsManagedParallelBranch(junction, *source);
}

namespace {
ManagedEndpointSide OtherSide(const ManagedEndpointSide side) noexcept {
    return side == ManagedEndpointSide::A ? ManagedEndpointSide::B :
        side == ManagedEndpointSide::B ? ManagedEndpointSide::A : ManagedEndpointSide::External;
}
// Horizontal unit direction; zero when degenerate.
ManagedFloat3 Flat(const ManagedFloat3& value) noexcept {
    return Normalize(ManagedFloat3{value.x, 0.0f, value.z});
}
}  // namespace

ManagedJunctionIncidence BuildManagedJunctionIncidence(const ManagedJunctionNetwork& network) {
    ManagedJunctionIncidence incident;
    for (std::size_t i = 0; i < network.junctions.size(); ++i)
        for (const auto& approach : network.junctions[i].approaches) {
            auto& list = incident[approach.segmentId];
            if (list.empty() || list.back() != i) list.push_back(i);
        }
    return incident;
}

const ManagedJunctionApproach* ManagedThroughNodeContinuation(const ManagedJunction& junction,
    const WorldSegmentId segment, const ManagedEndpointSide side, const bool geometric,
    const ManagedLaneMergeChainSide chainSide) noexcept {
    if (!junction.rejectedArms.empty() || (geometric && junction.runtimeUnavailable)) return nullptr;
    // K12: a branch course continues only through a plain two-road node.
    if (chainSide == ManagedLaneMergeChainSide::Branch && junction.approaches.size() != 2) return nullptr;
    const ManagedJunctionApproach* x{};
    const ManagedJunctionApproach* p{};
    std::size_t arms{};
    for (const auto& approach : junction.approaches) {
        if (approach.kind == ManagedJunctionApproachKind::Branch) {
            if (chainSide == ManagedLaneMergeChainSide::Branch) return nullptr;
            continue;
        }
        if (++arms > 2) return nullptr;
        if ((approach.kind != ManagedJunctionApproachKind::SegmentEnd &&
             approach.kind != ManagedJunctionApproachKind::ReceivingRoadEnd) ||
            (approach.segmentSide != ManagedEndpointSide::A && approach.segmentSide != ManagedEndpointSide::B))
            return nullptr;
        if (!x && approach.segmentId == segment && approach.segmentSide == side) x = &approach;
        else p = &approach;
    }
    if (arms != 2 || !x || !p || p->segmentId == segment) return nullptr;
    if (geometric) {
        // ROAD_MERGE_CHAIN_MAX_KINK: a through node bends the road by at most this angle (the tangents then lie within
        // it of exactly opposite). A missing key is no through node.
        const auto kinkCosine = CosineLimit(bcc::Key::ROAD_MERGE_CHAIN_MAX_KINK);
        if (!kinkCosine) return nullptr;
        const auto a = Flat(x->outwardTangent), b = Flat(p->outwardTangent);
        if (LengthSquared(a) > 0.5f && LengthSquared(b) > 0.5f &&
            a.x * b.x + a.z * b.z > -*kinkCosine) return nullptr;
    }
    return p;
}

bool CollectManagedLaneMergeChains(const ManagedJunctionNetwork& network, const ManagedJunction& merge,
    const bool geometric, std::vector<ManagedLaneMergeChainStep>& steps,
    const ManagedJunctionIncidence* incident) noexcept try {
    steps.clear();
    if (!IsManagedLaneMergeJunction(merge) || (geometric && merge.runtimeUnavailable)) return false;
    // ROAD_MERGE_CHAIN_HOST_MAX_HOPS / _BRANCH_MAX_HOPS / _ALONGSIDE_MIN_COS; a missing key walks no chain.
    const auto hostHops = bcc::RequireInt(bcc::Key::ROAD_MERGE_CHAIN_HOST_MAX_HOPS, ConstantsSite);
    const auto branchHops = bcc::RequireInt(bcc::Key::ROAD_MERGE_CHAIN_BRANCH_MAX_HOPS, ConstantsSite);
    const auto alongsideCosine = Const(bcc::Key::ROAD_MERGE_CHAIN_ALONGSIDE_MIN_COS);
    if (!hostHops || !branchHops || !alongsideCosine || *hostHops < 0 || *branchHops < 0) return false;
    std::unordered_set<WorldSegmentId> seed, branchSegments;
    for (const auto& approach : merge.approaches) {
        seed.insert(approach.segmentId);
        if (approach.kind == ManagedJunctionApproachKind::Branch) branchSegments.insert(approach.segmentId);
    }
    // The through node beyond (segment, side): a junction other than the
    // merge holding that road END (interior arms of the same road do not).
    const auto through = [&](const WorldSegmentId segment, const ManagedEndpointSide side,
        const ManagedLaneMergeChainSide chainSide, const ManagedJunction*& node) -> const ManagedJunctionApproach* {
        const auto consider = [&](const ManagedJunction& candidate) -> const ManagedJunctionApproach* {
            if (candidate.id == merge.id) return nullptr;
            if (std::none_of(candidate.approaches.begin(), candidate.approaches.end(), [&](const auto& a) {
                    return IsManagedJunctionEndKind(a.kind) && a.segmentId == segment && a.segmentSide == side;
                })) return nullptr;
            const auto* p = ManagedThroughNodeContinuation(candidate, segment, side, geometric, chainSide);
            if (p) node = &candidate;
            return p;
        };
        if (incident) {
            const auto found = incident->find(segment);
            if (found == incident->end()) return nullptr;
            for (const auto index : found->second)
                if (index < network.junctions.size())
                    if (const auto* p = consider(network.junctions[index])) return p;
            return nullptr;
        }
        for (const auto& candidate : network.junctions)
            if (const auto* p = consider(candidate)) return p;
        return nullptr;
    };
    const auto walk = [&](const ManagedJunctionApproach& branch, const ManagedJunctionApproach& start,
        const ManagedLaneMergeChainSide chainSide, WorldSegmentId segment, ManagedEndpointSide side,
        const unsigned maxHops) {
        auto visited = seed;
        std::vector<ManagedJunctionId> path;
        for (unsigned hop = 1; hop <= maxHops; ++hop) {
            const ManagedJunction* node{};
            const auto* p = through(segment, side, chainSide, node);
            if (!p || !node || visited.contains(p->segmentId)) break;
            visited.insert(p->segmentId);
            path.push_back(node->id);
            ManagedLaneMergeChainStep step;
            step.mergeId = merge.id;
            step.branchApproachId = branch.id;
            step.startApproachId = start.id;
            step.side = chainSide;
            step.segmentId = p->segmentId;
            step.entrySide = p->segmentSide;
            step.hop = static_cast<std::uint8_t>(hop);
            step.path = path;
            steps.push_back(std::move(step));
            segment = p->segmentId;
            side = OtherSide(p->segmentSide);
        }
    };
    for (const auto& branch : merge.approaches) {
        if (branch.kind != ManagedJunctionApproachKind::Branch || !branch.laneMerge ||
            !IsManagedParallelBranch(merge, branch)) continue;
        const auto bo = Flat(branch.outwardTangent);
        // Host steps: from every receiving arm running alongside the branch.
        for (const auto& start : merge.approaches) {
            const bool receiving = start.kind == ManagedJunctionApproachKind::ReceivingRoadEnd ||
                start.kind == ManagedJunctionApproachKind::InteriorBefore ||
                start.kind == ManagedJunctionApproachKind::InteriorAfter;
            if (!receiving || branchSegments.contains(start.segmentId)) continue;
            const auto so = Flat(start.outwardTangent);
            if (LengthSquared(so) > 0.5f && LengthSquared(bo) > 0.5f && so.x * bo.x + so.z * bo.z <= *alongsideCosine) continue;
            const auto exit = start.kind == ManagedJunctionApproachKind::InteriorAfter ? ManagedEndpointSide::B :
                start.kind == ManagedJunctionApproachKind::InteriorBefore ? ManagedEndpointSide::A :
                OtherSide(start.segmentSide);
            if (exit == ManagedEndpointSide::External) continue;
            walk(branch, start, ManagedLaneMergeChainSide::Host, start.segmentId, exit,
                static_cast<unsigned>(*hostHops));
        }
        // Branch steps: beyond the branch road's far end (K12 rule).
        if (branch.segmentSide == ManagedEndpointSide::A || branch.segmentSide == ManagedEndpointSide::B)
            walk(branch, branch, ManagedLaneMergeChainSide::Branch, branch.segmentId,
                OtherSide(branch.segmentSide), static_cast<unsigned>(*branchHops));
    }
    return true;
} catch (...) { steps.clear(); return false; }

void AppendManagedLaneMergeChainRecuts(const ManagedJunctionNetwork& network,
    const std::unordered_set<ManagedJunctionId>& affected,
    const std::unordered_set<WorldSegmentId>& changedRoads,
    std::unordered_set<WorldSegmentId>& cutRoads) {
    const auto incident = BuildManagedJunctionIncidence(network);
    std::vector<ManagedLaneMergeChainStep> steps;
    for (const auto& merge : network.junctions) {
        if (!CollectManagedLaneMergeChains(network, merge, false, steps, &incident) || steps.empty()) continue;
        bool touched = affected.contains(merge.id) ||
            std::any_of(merge.approaches.begin(), merge.approaches.end(),
                [&](const auto& a) { return changedRoads.contains(a.segmentId); });
        for (const auto& step : steps) {
            if (touched) break;
            touched = changedRoads.contains(step.segmentId) ||
                std::any_of(step.path.begin(), step.path.end(),
                    [&](const ManagedJunctionId id) { return affected.contains(id); });
        }
        if (!touched) continue;
        for (const auto& step : steps) cutRoads.insert(step.segmentId);
    }
}

void AppendManagedLaneMergeRemeasure(const ManagedJunctionNetwork& walked,
    const ManagedJunctionNetwork& next, const std::unordered_set<WorldSegmentId>& changedRoads,
    std::unordered_set<ManagedJunctionId>& affected) {
    const auto incident = BuildManagedJunctionIncidence(walked);
    std::vector<ManagedLaneMergeChainStep> steps;
    for (const auto& merge : walked.junctions) {
        if (affected.contains(merge.id) ||
            !CollectManagedLaneMergeChains(walked, merge, false, steps, &incident)) continue;
        if (std::none_of(steps.begin(), steps.end(), [&](const auto& step) {
                return step.side == ManagedLaneMergeChainSide::Branch && changedRoads.contains(step.segmentId);
            })) continue;
        if (std::any_of(next.junctions.begin(), next.junctions.end(),
                [&](const auto& j) { return j.id == merge.id; }))
            affected.insert(merge.id);
    }
}

ManagedFloat3 ManagedJunctionBoundaryPosition(
    const ManagedJunctionPort& port) noexcept {
    if (port.boundary) return port.boundary->position;
    if (!Finite(port.worldPosition) || !Finite(port.outwardGuide) ||
        !std::isfinite(port.widthMeters) || port.widthMeters <= 0.0f)
        return port.worldPosition;
    const auto delta = Subtract(port.outwardGuide, port.worldPosition);
    const float available = std::sqrt(LengthSquared(delta));
    if (!std::isfinite(available) || available <= 0.0001f)
        return port.worldPosition;
    // A lane without a derived station: ROAD_JUNCTION_FALLBACK_CUTBACK_* and ROAD_JUNCTION_CUTBACK_AVAILABLE_FACTOR.
    const auto widthFactor = Const(bcc::Key::ROAD_JUNCTION_FALLBACK_CUTBACK_WIDTH_FACTOR);
    const auto minimum = Const(bcc::Key::ROAD_JUNCTION_FALLBACK_CUTBACK_MIN);
    const auto maximum = Const(bcc::Key::ROAD_JUNCTION_FALLBACK_CUTBACK_MAX);
    const auto availableFactor = Const(bcc::Key::ROAD_JUNCTION_CUTBACK_AVAILABLE_FACTOR);
    if (!widthFactor || !minimum || !maximum || !availableFactor || *minimum > *maximum) return port.worldPosition;
    const float desired = std::clamp(port.widthMeters * *widthFactor, *minimum, *maximum);
    const float cutback = std::min(desired, available * *availableFactor);
    return Add(port.worldPosition, Scale(delta, cutback / available));
}

// Width-weighted centroid of the approach's ports and dividers (the same
// profile centre BuildManagedRoadSeams and IsManagedRoadContinuation use).
ManagedFloat3 ManagedJunctionApproachCentre(const ManagedJunctionApproach& approach) noexcept {
    if (approach.ports.empty()) return approach.physicalOrigin;
    const auto origin = approach.ports.front().worldPosition;
    double x{}, y{}, z{}, width{};
    const auto include = [&](const auto& lane) {
        if (!Finite(lane.worldPosition) || !std::isfinite(lane.widthMeters) || lane.widthMeters <= 0) return;
        x += (double(lane.worldPosition.x) - origin.x) * lane.widthMeters;
        y += (double(lane.worldPosition.y) - origin.y) * lane.widthMeters;
        z += (double(lane.worldPosition.z) - origin.z) * lane.widthMeters;
        width += lane.widthMeters;
    };
    for (const auto& port : approach.ports) include(port);
    for (const auto& divider : approach.dividers) include(divider);
    if (!(width > 0) || !Finite(origin)) return approach.physicalOrigin;
    const ManagedFloat3 centre{float(origin.x + x / width), float(origin.y + y / width),
        float(origin.z + z / width)};
    return Finite(centre) ? centre : approach.physicalOrigin;
}

namespace {
bool DrivingLane(const ManagedLane& lane) noexcept {
    return (lane.capabilityBits & static_cast<std::uint64_t>(kTrafficCapabilities)) != 0;
}

using lane_merge::AuthoredLateral;

// An arm off the receiving road's side: a Branch, or a road end grown into the junction with a vehicle lane, which is
// what the second T of a cross is (user 2026-10-27; ManagedJunctionDividerOpening has the same rule since live J6).
bool RoadsideMouth(const ManagedJunctionApproach& a, const ManagedJunctionApproach& receiving) noexcept {
    if (a.kind == ManagedJunctionApproachKind::Branch) return true;
    return a.kind == ManagedJunctionApproachKind::SegmentEnd && a.segmentId != receiving.segmentId &&
        std::any_of(a.ports.begin(), a.ports.end(), TrafficPort);
}

// Centreline point and sample of a host approach's station.
bool HostStation(const ManagedSegmentContent& content, const ManagedJunctionApproach& host,
    ManagedFloat3& point, std::size_t& sample) {
    const auto& c = content.centerline;
    if (c.size() < 2) return false;
    if (host.kind == ManagedJunctionApproachKind::InteriorBefore ||
        host.kind == ManagedJunctionApproachKind::InteriorAfter) {
        if (host.sampleInterval >= c.size() || !std::isfinite(host.intervalFraction)) return false;
        const auto lower = static_cast<std::size_t>(host.sampleInterval);
        const auto upper = std::min(lower + 1, c.size() - 1);
        const float t = std::clamp(host.intervalFraction, 0.0f, 1.0f);
        point = Add(Scale(c[lower], 1.0f - t), Scale(c[upper], t));
        sample = t < 0.5f ? lower : upper;
        return Finite(point);
    }
    if (host.segmentSide != ManagedEndpointSide::A && host.segmentSide != ManagedEndpointSide::B) return false;
    sample = host.segmentSide == ManagedEndpointSide::A ? 0 : c.size() - 1;
    point = c[sample];
    return Finite(point);
}
} // namespace

// Contact zone of a lane taper (lane_merge::MeasureTaperContact): from the
// join along the branch until the branch pavement clears the host pavement,
// plus the along-host range where the lanes run side by side. Measured in the
// physical frame of the host centreline at the join and the authored lane
// offsets. The branch side is that of the consumed host lane (the socket
// lane); physicalOrigin is never used as a centre (for a road end without an
// explicit origin it is the first usable port, live round 3 2026-10-07).
// The course is the branch road followed by the geometric Branch chain steps
// of this branch (bridge_B section 6): appended in hop order, each reversed
// when entered at B, stopping at the first missing or degenerate piece, after
// ROAD_MERGE_CHAIN_BRANCH_MAX_HOPS pieces or once the appended pieces reach
// ROAD_MERGE_CHAIN_BRANCH_MAX_LENGTH metres. The appended pieces in contact (all
// of them when the course never leaves the host) become laneMergeChain.
static void AssignLaneMergeOverlaps(ManagedJunction& junction,
    const std::span<const ManagedJunctionPolicySegment> segments,
    const std::span<const ManagedLaneMergeChainStep> courses) {
    const auto find=[&](WorldSegmentId id) {
        const auto found=std::find_if(segments.begin(),segments.end(),
            [&](const auto& item){return item.id==id;});
        return found==segments.end() ? ManagedSegmentContentPtr{} : found->content;
    };
    const auto branchHops = bcc::RequireInt(bcc::Key::ROAD_MERGE_CHAIN_BRANCH_MAX_HOPS, ConstantsSite);
    const auto branchLength = Const(bcc::Key::ROAD_MERGE_CHAIN_BRANCH_MAX_LENGTH);
    const auto centralOffset = Const(bcc::Key::TOOL_SNAP_BRANCH_SIDE_THRESHOLD);
    for (auto& branch : junction.approaches) {
        branch.laneMergeOverlapMeters = 0;
        branch.laneMergeHostOverlapMeters = 0;
        branch.laneMergeDashBeginMeters = branch.laneMergeDashEndMeters = 0;
        branch.laneMergeReachesEnd = false;
        branch.laneMergeHostCentre = branch.laneMergeTowardBranch = {};
        branch.laneMergeHostPavementEdgeMeters = branch.laneMergeHostDrivingEdgeMeters = 0;
        branch.laneMergeRailingBeginMeters = 0;
        branch.laneMergeChain.clear();
        const auto* host = ParallelBranchHost(junction, branch);
        // A missing limit leaves the branch without a measured contact (no zone, no taper).
        if (!host || !branchHops || !branchLength || !centralOffset || *branchHops < 0) continue;
        const auto own=find(branch.segmentId), receiving=find(host->segmentId);
        if (!own || !receiving || own->centerline.size()<2) continue;
        std::vector<ManagedFloat3> course(own->centerline.begin(),own->centerline.end());
        if (branch.segmentSide==ManagedEndpointSide::B) std::reverse(course.begin(),course.end());
        std::vector<ManagedLaneMergeChainPiece> pieces;
        {
            std::vector<const ManagedLaneMergeChainStep*> steps;
            for (const auto& step : courses)
                if (step.mergeId==junction.id && step.branchApproachId==branch.id &&
                    step.side==ManagedLaneMergeChainSide::Branch) steps.push_back(&step);
            std::stable_sort(steps.begin(), steps.end(),
                [](const auto* a, const auto* b) { return a->hop < b->hop; });
            float appended{};
            for (const auto* step : steps) {
                if (pieces.size() >= static_cast<std::size_t>(*branchHops) ||
                    appended >= *branchLength) break;
                const auto content=find(step->segmentId);
                if (!content || content->centerline.size()<2 ||
                    (step->entrySide!=ManagedEndpointSide::A && step->entrySide!=ManagedEndpointSide::B)) break;
                std::vector<ManagedFloat3> piece(content->centerline.begin(),content->centerline.end());
                if (step->entrySide==ManagedEndpointSide::B) std::reverse(piece.begin(),piece.end());
                if (std::any_of(piece.begin(),piece.end(),[](const auto& p){return !Finite(p);})) break;
                const float start=lane_merge::CourseLengthMeters(course);
                const float length=lane_merge::CourseLengthMeters(piece);
                std::size_t first{};
                while (first<piece.size() && Distance(piece[first],course.back())<=0.01f) ++first;
                if (first>=piece.size()) break;
                course.insert(course.end(),piece.begin()+static_cast<std::ptrdiff_t>(first),piece.end());
                pieces.push_back({step->segmentId,step->entrySide,start,length});
                appended+=length;
            }
        }
        ManagedFloat3 centre{};
        std::size_t sample{};
        if (!HostStation(*receiving, *host, centre, sample)) continue;
        const auto lateral = AuthoredLateral(*receiving, sample);
        if (!lateral) continue;
        // Branch side in the authored frame: the socket (the branch's join
        // point on the host lane it consumed) against the host centreline;
        // the course's far end when the socket is central (a one-lane host).
        // Physical, so it does not depend on which host end's lane numbering
        // attachedSourceLaneIndex refers to.
        float drivingLow = std::numeric_limits<float>::infinity(), drivingHigh = -drivingLow;
        float pavementLow = drivingLow, pavementHigh = -drivingLow;
        for (const auto& lane : receiving->lanes) {
            if (!std::isfinite(lane.centerOffsetMeters) || !std::isfinite(lane.widthMeters)) continue;
            pavementLow = std::min(pavementLow, lane.centerOffsetMeters - lane.widthMeters * 0.5f);
            pavementHigh = std::max(pavementHigh, lane.centerOffsetMeters + lane.widthMeters * 0.5f);
            if (!DrivingLane(lane)) continue;
            drivingLow = std::min(drivingLow, lane.centerOffsetMeters - lane.widthMeters * 0.5f);
            drivingHigh = std::max(drivingHigh, lane.centerOffsetMeters + lane.widthMeters * 0.5f);
        }
        if (!std::isfinite(drivingLow) || !std::isfinite(pavementLow)) continue;
        float side{};
        {
            const auto delta = Subtract(Finite(branch.physicalOrigin) ? branch.physicalOrigin : course.front(), centre);
            const float socket = delta.x * lateral->x + delta.z * lateral->z;
            if (std::abs(socket) >= *centralOffset) side = socket > 0 ? 1.0f : -1.0f;
        }
        if (side == 0) {
            const auto delta = Subtract(course.back(), centre);
            const float far = delta.x * lateral->x + delta.z * lateral->z;
            if (std::abs(far) >= *centralOffset) side = far > 0 ? 1.0f : -1.0f;
        }
        if (side == 0) continue;
        const auto toward = Scale(*lateral, side);
        const float hostPavement = side > 0 ? pavementHigh : -pavementLow;
        const float hostDriving = side > 0 ? drivingHigh : -drivingLow;
        // Branch inner extents (toward the host), from its own authored frame
        // at the join; symmetric when that frame cannot be oriented.
        const std::size_t joinSample = branch.segmentSide == ManagedEndpointSide::A ? 0 : own->centerline.size() - 1;
        const auto ownLateral = AuthoredLateral(*own, joinSample);
        float inner{};
        if (ownLateral) {
            const float d = -(ownLateral->x * toward.x + ownLateral->z * toward.z);
            if (std::abs(d) >= *centralOffset) inner = d > 0 ? 1.0f : -1.0f;
        }
        float branchPavement{}, branchDriving{};
        for (const auto& lane : own->lanes) {
            if (!std::isfinite(lane.centerOffsetMeters) || !std::isfinite(lane.widthMeters)) continue;
            const float extent = (inner != 0 ? lane.centerOffsetMeters * inner :
                std::abs(lane.centerOffsetMeters)) + lane.widthMeters * 0.5f;
            branchPavement = std::max(branchPavement, extent);
            if (DrivingLane(lane)) branchDriving = std::max(branchDriving, extent);
        }
        // The host frame is published even without contact (merge_arrows M2:
        // the clear point of a ramp that is clear at the join needs it).
        branch.laneMergeHostCentre = centre;
        branch.laneMergeTowardBranch = toward;
        branch.laneMergeHostPavementEdgeMeters = hostPavement;
        branch.laneMergeHostDrivingEdgeMeters = hostDriving;
        const auto contact = lane_merge::MeasureTaperContact(course, centre, toward, hostPavement,
            hostDriving, branchPavement, branchDriving);
        if (!std::isfinite(contact.overlapMeters) || contact.overlapMeters <= 0) continue;
        branch.laneMergeOverlapMeters = contact.overlapMeters;
        branch.laneMergeHostOverlapMeters = contact.hostOverlapMeters;
        branch.laneMergeDashBeginMeters = contact.dashBeginMeters;
        branch.laneMergeDashEndMeters = contact.dashEndMeters;
        branch.laneMergeReachesEnd = contact.reachesEnd;
        branch.laneMergeRailingBeginMeters = contact.railingBeginMeters;
        for (const auto& piece : pieces)
            if (contact.reachesEnd || piece.startMeters < contact.overlapMeters)
                branch.laneMergeChain.push_back(piece);
    }
}

bool BuildManagedJunctionBoundaries(ManagedJunctionNetwork& network,
    const std::span<const ManagedJunctionPolicySegment> segments,
    const std::span<const ManagedJunctionId> selected,
    const std::span<const ManagedLaneMergeChainStep> laneMergeCourses) noexcept {
    try {
        // ROAD_JUNCTION_CUTBACK_* and the corner / mouth keys: a missing key builds no boundary (the helper reports it).
        const auto cutbackWidthFactor = Const(bcc::Key::ROAD_JUNCTION_CUTBACK_WIDTH_FACTOR);
        const auto cutbackMinimum = Const(bcc::Key::ROAD_JUNCTION_CUTBACK_MIN);
        const auto cutbackMaximum = Const(bcc::Key::ROAD_JUNCTION_CUTBACK_MAX);
        const auto availableFactor = Const(bcc::Key::ROAD_JUNCTION_CUTBACK_AVAILABLE_FACTOR);
        const auto sharedFraction = Const(bcc::Key::ROAD_JUNCTION_SHARED_ROAD_FRACTION);
        const auto cornerDepthMinimum = Const(bcc::Key::ROAD_JUNCTION_BRANCH_CORNER_DEPTH_MIN);
        const auto flareFactor = Const(bcc::Key::ROAD_JUNCTION_MOUTH_FLARE_FACTOR);
        const auto acuteRetreatFactor = Const(bcc::Key::ROAD_JUNCTION_ACUTE_RETREAT_MAX_WIDTH_FACTOR);
        if (!cutbackWidthFactor || !cutbackMinimum || !cutbackMaximum || !availableFactor || !sharedFraction ||
            !cornerDepthMinimum || !flareFactor || !acuteRetreatFactor || *cutbackMinimum > *cutbackMaximum)
            return false;
        auto next = network;
        for (auto& junction : next.junctions) {
            if (junction.runtimeUnavailable || (!selected.empty() &&
                std::find(selected.begin(), selected.end(), junction.id) == selected.end())) continue;
            // P10 (OD-8): a turnaround has no boundary; its U-turns are derived.
            if (IsManagedTurnaroundJunction(junction)) continue;
            // A lane taper keeps every arm whole up to the join, like a
            // pedestrian side join: no cutback, so the branch lane surface (a
            // bridge deck's asphalt included) runs on until it overlaps the
            // host lane. An interior-station host (no-split lane merge) is
            // bounded at its station sample: no paved mouth, no dot.
            const bool laneMerge=IsManagedLaneMergeJunction(junction);
            if (IsManagedRoadConnection(junction) || IsManagedPedestrianSideJunction(junction) || laneMerge) {
                for (auto& approach : junction.approaches) {
                    const auto segment=std::find_if(segments.begin(),segments.end(),
                        [&](const auto& item) { return item.id==approach.segmentId; });
                    if (segment==segments.end() || !segment->content ||
                        approach.segmentSide==ManagedEndpointSide::External) return false;
                    const bool interior=approach.kind==ManagedJunctionApproachKind::InteriorBefore ||
                        approach.kind==ManagedJunctionApproachKind::InteriorAfter;
                    const auto assign=[&](auto& port) {
                        const auto& lanes=segment->content->lanes;
                        const auto lane=std::find_if(lanes.begin(),lanes.end(),[&](const auto& item) {
                            return item.definitionLaneIndex==port.definitionLaneIndex;
                        });
                        if (lane==lanes.end() || lane->centerline.size()<2) return false;
                        if (interior && (approach.intervalFraction!=0.0f || approach.sampleInterval==0 ||
                            static_cast<std::size_t>(approach.sampleInterval)+1>=lane->centerline.size()))
                            return false;
                        const std::size_t sample=interior ? static_cast<std::size_t>(approach.sampleInterval) :
                            approach.segmentSide==ManagedEndpointSide::A ? 0u :
                            lane->centerline.size()-1;
                        const auto tangent=Normalize(approach.outwardTangent);
                        port.boundary=ManagedJunctionBoundary{static_cast<float>(sample),
                            lane->centerline[sample],tangent};
                        return Finite(port.boundary->position) && LengthSquared(tangent)>0.5f;
                    };
                    for (auto& port : approach.ports) if (!assign(port)) return false;
                    for (auto& divider : approach.dividers) if (!assign(divider)) return false;
                }
                if (!BuildManagedJunctionMovements(junction)) return false;
                continue;
            }
            float widest{};
            for (const auto& approach : junction.approaches) {
                float width{};
                for (const auto& port : approach.ports) width += port.widthMeters;
                for (const auto& divider : approach.dividers) width += divider.widthMeters;
                widest = std::max(widest, width);
            }
            for (auto& approach : junction.approaches) {
                const auto segment = std::find_if(segments.begin(), segments.end(),
                    [&](const auto& item) { return item.id == approach.segmentId; });
                if (segment == segments.end() || !segment->content) return false;
                const auto& road = *segment->content;
                if (road.centerline.size() < 2) return false;
                std::vector<float> distances(road.centerline.size());
                for (std::size_t i = 1; i < distances.size(); ++i) {
                    const auto delta = Subtract(road.centerline[i], road.centerline[i-1]);
                    const float length = std::hypot(delta.x, delta.z);
                    if (!std::isfinite(length)) return false;
                    // Native merges retain both samples at the old join. Keep
                    // their stations; repeated distance is valid at that seam.
                    distances[i] = distances[i-1] + length;
                }
                if (!std::isfinite(distances.back()) || distances.back() <= 0.00001f) return false;
                const auto stationOf = [&](const ManagedJunctionApproach& item) {
                    if (item.kind == ManagedJunctionApproachKind::SegmentEnd ||
                        item.kind == ManagedJunctionApproachKind::Branch ||
                        item.kind == ManagedJunctionApproachKind::ReceivingRoadEnd)
                        return item.segmentSide == ManagedEndpointSide::A ? 0.0f :
                            static_cast<float>(distances.size()-1);
                    return static_cast<float>(item.sampleInterval) + item.intervalFraction;
                };
                const auto distanceAt = [&](const float station) {
                    if (!std::isfinite(station) || station < 0 ||
                        station > static_cast<float>(distances.size()-1)) return -1.0f;
                    const auto lower = static_cast<std::size_t>(station);
                    return lower+1 == distances.size() ? distances.back() :
                        std::lerp(distances[lower], distances[lower+1], station-lower);
                };
                const float origin = distanceAt(stationOf(approach));
                if (origin < 0 || approach.segmentSide == ManagedEndpointSide::External)
                    return false;
                const bool forward = approach.segmentSide == ManagedEndpointSide::A;
                float available = forward ? distances.back()-origin : origin;
                // Leave a non-junction range even when two nearby junctions
                // would otherwise demand overlapping corner cutbacks.
                for (const auto& otherJunction : next.junctions)
                    if (!otherJunction.runtimeUnavailable) for (const auto& other : otherJunction.approaches) {
                        if (other.segmentId != approach.segmentId) continue;
                        const float otherDistance = distanceAt(stationOf(other));
                        // A stale arm of another junction on this road (its
                        // station out of range) must not fail this one; an
                        // invalid arm of this junction still does.
                        if (otherDistance < 0) {
                            if (otherJunction.id != junction.id) continue;
                            return false;
                        }
                        const float separation = forward ? otherDistance-origin : origin-otherDistance;
                        if (separation > 0.0001f)
                            available = std::min(available, separation * *sharedFraction);
                    }
                float desired=widest* *cutbackWidthFactor;
                if (const auto* receiving=ManagedJunctionReceivingRoad(junction)) {
                    if (approach.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
                        approach.kind==ManagedJunctionApproachKind::InteriorBefore ||
                        approach.kind==ManagedJunctionApproachKind::InteriorAfter) {
                        desired=0;
                        for (const auto& branch:junction.approaches)
                            if (RoadsideMouth(branch,*receiving))
                                desired=std::max(desired,ManagedJunctionOpeningHalfWidth(branch,*receiving));
                        if (desired<=0) desired=widest* *cutbackWidthFactor;
                    } else {
                        float ownWidth{};
                        for (const auto& p:approach.ports) ownWidth+=p.widthMeters;
                        for (const auto& d:approach.dividers) ownWidth+=d.widthMeters;
                        // The branch begins at its selected receiving-lane socket.
                        // Retreat only far enough to clear the receiving profile
                        // and form the mouth flare (one eighth of the width), not
                        // another three quarters of the complete branch width.
                        const float cornerDepth=std::max(*cornerDepthMinimum,ownWidth* *flareFactor);
                        desired=cornerDepth;
                        // On an acute approach the outside sidewalk reaches
                        // the receiving road before the branch centre does.
                        // Keep the original/generated seam beyond that edge.
                        const auto receivingDirection=Normalize(receiving->outwardTangent);
                        const auto branchDirection=Normalize(approach.outwardTangent);
                        ManagedFloat3 normal{-receivingDirection.z,0,receivingDirection.x};
                        float cosine=normal.x*branchDirection.x+normal.z*branchDirection.z;
                        if (cosine<0) {normal=Scale(normal,-1);cosine=-cosine;}
                        if (cosine>0.0001f) {
                            const auto lateralCoordinate=[&](const ManagedFloat3& point) {
                                const auto delta=Subtract(point,receiving->physicalOrigin);
                                return delta.x*normal.x+delta.z*normal.z;
                            };
                            float outside=-std::numeric_limits<float>::infinity();
                            for (const auto& p:receiving->ports)
                                outside=std::max(outside,lateralCoordinate(p.worldPosition)+p.widthMeters*0.5f);
                            float nearest=std::numeric_limits<float>::infinity();
                            const float lateralProjection=std::abs(-branchDirection.z*normal.x+branchDirection.x*normal.z);
                            for (const auto& p:approach.ports)
                                nearest=std::min(nearest,lateralCoordinate(p.worldPosition)-p.widthMeters*0.5f*lateralProjection);
                            // /cosine diverges for a near-parallel branch.
                            // Bound the retreat by the branch's own width.
                            desired=std::max(desired,std::min((outside-nearest)/cosine,*acuteRetreatFactor*ownWidth)+cornerDepth);
                        }
                    }
                }
                const float cutback = std::min(std::clamp(desired, *cutbackMinimum, *cutbackMaximum),
                    available * *availableFactor);
                if (cutback <= 0.00001f) return false;
                const float cutDistance = origin + (forward ? cutback : -cutback);
                auto upper = std::upper_bound(distances.begin(), distances.end(), cutDistance);
                // upper_bound skips a run of coincident samples, so the
                // interpolation interval has positive length even at a seam.
                if (upper == distances.begin() || upper == distances.end()) return false;
                const auto lower = static_cast<std::size_t>(upper-distances.begin()-1);
                const float fraction = (cutDistance-distances[lower]) /
                    (distances[lower+1]-distances[lower]);
                const auto assign = [&](auto& port) {
                    const auto lane = std::find_if(road.lanes.begin(), road.lanes.end(),
                        [&](const auto& item) { return item.definitionLaneIndex == port.definitionLaneIndex; });
                    if (lane == road.lanes.end() || lane->centerline.size() != distances.size()) return false;
                    const auto& a = lane->centerline[lower];
                    const auto& b = lane->centerline[lower+1];
                    const auto tangent = Normalize(forward ? Subtract(b,a) : Subtract(a,b));
                    port.boundary = ManagedJunctionBoundary{static_cast<float>(lower)+fraction,
                        Add(Scale(a,1.0f-fraction),Scale(b,fraction)), tangent};
                    return Finite(port.boundary->position) && LengthSquared(tangent) > 0.5f;
                };
                for (auto& port : approach.ports) if (!assign(port)) return false;
                for (auto& divider : approach.dividers) if (!assign(divider)) return false;
            }
            if (!BuildManagedJunctionMovements(junction)) return false;
        }
        // Overlap zone of every lane taper (endpoint- or interior-hosted).
        for (auto& junction : next.junctions) {
            if (junction.runtimeUnavailable || (!selected.empty() &&
                std::find(selected.begin(), selected.end(), junction.id) == selected.end())) continue;
            if (IsManagedLaneMergeJunction(junction))
                AssignLaneMergeOverlaps(junction, segments, laneMergeCourses);
        }
        network = std::move(next);
        return true;
    } catch (...) { return false; }
}

std::vector<ManagedFloat3> BuildManagedJunctionCurve(
    const ManagedJunctionPort& from, const ManagedJunctionPort& to) {
    return BuildMovementCurve(from, to);
}

bool ValidateManagedJunction(const ManagedJunction& junction) noexcept {
    try {
        const auto validBoundary = [](const auto& boundary) {
            return !boundary || (std::isfinite(boundary->sampleStation) &&
                boundary->sampleStation >= 0 && Finite(boundary->position) &&
                Finite(boundary->outwardTangent) &&
                LengthSquared(boundary->outwardTangent) > 0.5f);
        };
        if (!junction.id || junction.approaches.empty()) return false;
        // P10 (OD-8): one approach only for a turnaround whose movements are U-turns.
        const bool turnaround = junction.approaches.size() < 2;
        if (turnaround && (!IsManagedTurnaroundJunction(junction) || junction.movements.empty()))
            return false;
        std::set<ManagedJunctionApproachId> approachIds;
        for (const auto& approach : junction.approaches) {
            if (!approach.id || !approach.segmentId ||
                !approachIds.insert(approach.id).second ||
                !Finite(approach.physicalOrigin) ||
                !Finite(approach.outwardTangent) ||
                LengthSquared(approach.outwardTangent) <= 1.0e-8f ||
                approach.ports.empty()) return false;
            std::set<std::uint32_t> lanes;
            for (const auto& port : approach.ports) {
                if (!port.laneId || port.definitionLaneIndex == NoLaneIndex ||
                    !lanes.insert(port.definitionLaneIndex).second ||
                    !Finite(port.worldPosition) || !Finite(port.outwardGuide) ||
                    !std::isfinite(port.widthMeters) || port.widthMeters <= 0.0f ||
                    !Any(port.capabilities) || !validBoundary(port.boundary)) return false;
            }
            std::set<std::uint32_t> dividerLanes;
            for (const auto& divider : approach.dividers) {
                if (!divider.laneId ||
                    divider.definitionLaneIndex == NoLaneIndex ||
                    lanes.contains(divider.definitionLaneIndex) ||
                    !dividerLanes.insert(divider.definitionLaneIndex).second ||
                    !Finite(divider.worldPosition) ||
                    !Finite(divider.outwardGuide) ||
                    !std::isfinite(divider.widthMeters) ||
                    divider.widthMeters <= 0.0f ||
                    !HasFeature(divider.laneFeatures,
                        ManagedLaneFeature::Divider) || !validBoundary(divider.boundary)) return false;
            }
        }
        for (const auto& binding : junction.bindings) {
            const auto valid = [&](const ManagedJunctionLaneRef& lane) {
                return std::any_of(junction.approaches.begin(),
                    junction.approaches.end(), [&](const auto& approach) {
                        return Matches(approach, lane);
                    });
            };
            if (!valid(binding.first) || !valid(binding.second) ||
                (binding.first.segmentId == binding.second.segmentId &&
                 binding.first.side == binding.second.side)) return false;
        }
        std::set<ManagedJunctionMovementId> movementIds;
        for (const auto& movement : junction.movements) {
            const bool uturn = movement.movement == ManagedEndpointMovement::UTurn;
            if (!movement.id || !movementIds.insert(movement.id).second ||
                (junction.nextMovementId && movement.id >= junction.nextMovementId) ||
                (uturn ? !ValidUTurn(junction, movement) : (turnaround ||
                    (movement.from.approachId == movement.to.approachId &&
                     (movement.movement != ManagedEndpointMovement::Crossing ||
                      movement.from.definitionLaneIndex ==
                        movement.to.definitionLaneIndex)))) ||
                !Any(movement.capabilities) || movement.centerline.size() < 2)
                return false;
            for (const auto& point : movement.centerline)
                if (!Finite(point)) return false;
            const auto validRef = [&](const ManagedJunctionPortRef& reference) {
                const auto approach = std::find_if(junction.approaches.begin(),
                    junction.approaches.end(), [&](const auto& candidate) {
                        return candidate.id == reference.approachId;
                    });
                return approach != junction.approaches.end() &&
                    std::any_of(approach->ports.begin(), approach->ports.end(),
                        [&](const auto& port) {
                            return port.definitionLaneIndex ==
                                reference.definitionLaneIndex;
                        });
            };
            if (!validRef(movement.from) || !validRef(movement.to)) return false;
        }
        std::set<std::tuple<ManagedJunctionApproachId, std::uint32_t,
            ManagedLaneCapability>> terminals;
        for (const auto& terminal : junction.terminalPorts) {
            const auto approach = std::find_if(junction.approaches.begin(),
                junction.approaches.end(), [&](const auto& candidate) {
                    return candidate.id == terminal.port.approachId;
                });
            if (approach == junction.approaches.end() ||
                !Any(terminal.capability) ||
                !std::any_of(approach->ports.begin(), approach->ports.end(),
                    [&](const auto& port) {
                        return port.definitionLaneIndex ==
                                terminal.port.definitionLaneIndex &&
                            HasCapability(port.capabilities,
                                terminal.capability);
                    }) || !terminals.insert({terminal.port.approachId,
                        terminal.port.definitionLaneIndex,
                        terminal.capability}).second ||
                std::any_of(junction.movements.begin(),
                    junction.movements.end(), [&](const auto& movement) {
                        return HasCapability(movement.capabilities,
                                terminal.capability) &&
                            ((movement.from.approachId ==
                                    terminal.port.approachId &&
                                movement.from.definitionLaneIndex ==
                                    terminal.port.definitionLaneIndex) ||
                            (movement.to.approachId ==
                                    terminal.port.approachId &&
                                movement.to.definitionLaneIndex ==
                                    terminal.port.definitionLaneIndex));
                    })) return false;
        }
        return true;
    } catch (...) {
        return false;
    }
}

const ManagedJunctionApproach* ManagedJunctionReceivingRoad(const ManagedJunction& junction) noexcept {
    const ManagedJunctionApproach* result{};
    for (const auto& a:junction.approaches)
        if ((a.kind==ManagedJunctionApproachKind::ReceivingRoadEnd ||
            a.kind==ManagedJunctionApproachKind::InteriorBefore ||
            a.kind==ManagedJunctionApproachKind::InteriorAfter) && (!result || a.id<result->id)) result=&a;
    return result;
}

float ManagedJunctionOpeningHalfWidth(const ManagedJunctionApproach& branch,
    const ManagedJunctionApproach& receiving) noexcept {
    float width{};
    for (const auto& p:branch.ports)
        if (HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles) ||
            HasCapability(p.capabilities,ManagedLaneCapability::Tram) ||
            HasCapability(p.capabilities,ManagedLaneCapability::Trolley)) width+=p.widthMeters;
    if (width<=0) for (const auto& p:branch.ports) width+=p.widthMeters;
    for (const auto& d:branch.dividers) width+=d.widthMeters;
    const auto a=branch.outwardTangent, b=receiving.outwardTangent;
    const float length=std::hypot(a.x,a.z)*std::hypot(b.x,b.z);
    const float sine=length>0 ? std::abs(a.x*b.z-a.z*b.x)/length : 0;
    // 1/sin diverges for near-parallel side attaches; cap the projected mouth. The mouth is ROAD_JUNCTION_MOUTH_WIDTH_FACTOR
    // x the driving width (a full width); this is its half, capped at ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR x the width.
    // A missing key opens no mouth.
    const auto mouthFactor=Const(bcc::Key::ROAD_JUNCTION_MOUTH_WIDTH_FACTOR);
    const auto maximumFactor=Const(bcc::Key::ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR);
    if (!mouthFactor || !maximumFactor) return 0.0f;
    return std::min(0.5f* *mouthFactor*width/std::max(0.0001f,sine),*maximumFactor*width);
}

namespace {
constexpr auto VehicleCapabilities=ManagedLaneCapability::RoadVehicles |
    ManagedLaneCapability::Tram | ManagedLaneCapability::Trolley;
ManagedLaneCapability DividerCapabilities(const ManagedJunctionDivider& divider) {
    ManagedEndpointPort policy;
    policy.supports=IntersectCategories(divider.crossing,divider.allowedCrossing);
    return Intersection(DeriveManagedLaneCapabilities(policy),VehicleCapabilities);
}
float Across(const ManagedJunctionApproach& receiving, const ManagedFloat3& point,
    const ManagedFloat3& origin) {
    const auto t=Normalize(receiving.outwardTangent);
    return -(point.x-origin.x)*t.z+(point.z-origin.z)*t.x;
}
// Opposing-carriageway crossing (user rule 2026-10-07; live bug: trucks
// crossed a whole bridge to reach an off-ramp on the far side). A movement at
// a side join crosses the receiving road's traffic lanes that lie laterally
// between its two ends: for a road lane end P, those travelling opposite to
// P (a left turn into or out of the far carriageway, a U-turn onto the
// opposite lanes, P included then); between two branches, every lane. Each
// crossed lane's own crossing permission (crossing x allowedCrossing, as for
// dividers) then limits the vehicle capabilities. Road-bridge lanes author
// CROSSING NONE (infrastructure registry), so a bridge junction connects a
// branch only with its own carriageway; ground lanes (CROSSING ALL) are
// unaffected. Same-direction lane changes and pedestrian ports are not judged.
ManagedLaneCapability OpposingCrossingCapabilities(const ManagedJunctionApproach& receiving,
    const ManagedJunctionApproach* fromApproach, const ManagedJunctionPort& from,
    const ManagedJunctionApproach* toApproach, const ManagedJunctionPort& to) {
    constexpr auto all=static_cast<ManagedLaneCapability>(~std::uint64_t{});
    if (!fromApproach || !toApproach) return all;
    const auto travel=[](const ManagedJunctionApproach& a,const ManagedJunctionPort& p) -> std::optional<ManagedFloat3> {
        const bool in=HasTravel(p.travel,ManagedEndpointTravel::Enter);
        const bool out=HasTravel(p.travel,ManagedEndpointTravel::Exit);
        if (in==out) return std::nullopt;
        const auto t=Normalize(a.outwardTangent);
        if (LengthSquared(t)<0.5f) return std::nullopt;
        return in ? Scale(t,-1.0f) : t;
    };
    const auto lateral=[&](const ManagedJunctionPort& p) {
        return Across(receiving,p.worldPosition,receiving.physicalOrigin);
    };
    const auto dot=[](const ManagedFloat3& l,const ManagedFloat3& r) { return l.x*r.x+l.z*r.z; };
    const bool fromRoad=!RoadsideMouth(*fromApproach,receiving);
    const bool toRoad=!RoadsideMouth(*toApproach,receiving);
    // The road-lane end whose direction defines "own carriageway".
    const ManagedJunctionApproach* ownApproach{};
    const ManagedJunctionPort* own{};
    float low{},high{};
    bool includeHigh{};
    const float a=lateral(from),b=lateral(to);
    if (fromRoad && toRoad) {
        const auto tf=travel(*fromApproach,from),tt=travel(*toApproach,to);
        if (!tf || !tt || dot(*tf,*tt)>=0) return all; // same direction: a lane change at most
        ownApproach=fromApproach; own=&from;
        low=std::min(a,b); high=std::max(a,b); includeHigh=true;
    } else if (fromRoad!=toRoad) {
        ownApproach=fromRoad ? fromApproach:toApproach;
        own=fromRoad ? &from:&to;
        low=std::min(a,b); high=std::max(a,b);
    } else {
        low=std::min(a,b); high=std::max(a,b);
    }
    std::optional<ManagedFloat3> ownTravel;
    if (own) {
        ownTravel=travel(*ownApproach,*own);
        if (!ownTravel) return all;
    }
    const float ownLateral=own ? lateral(*own) : 0.0f;
    constexpr float Tolerance=0.05f;
    auto result=all;
    for (const auto& q:receiving.ports) {
        // No authored crossing value at all (synthetic content): no rule to
        // read. Real lanes always carry one (ALL by default, NONE on bridges).
        if (!TrafficPort(q) || q.crossing.empty()) continue;
        const float x=lateral(q);
        if (!std::isfinite(x)) continue;
        const bool atOwnEnd=own && std::abs(x-ownLateral)<=Tolerance;
        const bool between=x>low+Tolerance && x<high-Tolerance;
        // A U-turn ends in the opposite lane itself: that lane is crossed into.
        const bool end=includeHigh && !atOwnEnd &&
            (std::abs(x-a)<=Tolerance || std::abs(x-b)<=Tolerance);
        if (!between && !end) continue;
        if (own) {
            const auto tq=travel(receiving,q);
            if (!tq || dot(*tq,*ownTravel)>=0) continue;
        }
        // The movement's categories against the lane's crossing permission
        // (ALL = unrestricted; NONE matches no category). Only when none of
        // them may cross is the movement's vehicle capability withdrawn, and
        // only for the vehicle kinds the crossed lane itself carries.
        const auto movementCategories=IntersectCategories(from.supports,to.supports);
        if (!IntersectCategories(movementCategories,
                IntersectCategories(q.crossing,q.allowedCrossing)).empty()) continue;
        const auto blocked=static_cast<std::uint64_t>(VehicleCapabilities) &
            static_cast<std::uint64_t>(q.capabilities);
        result=static_cast<ManagedLaneCapability>(static_cast<std::uint64_t>(result) & ~blocked);
    }
    return result;
}
ManagedLaneCapability PermittedMovement(const ManagedJunction& junction,
    const ManagedJunctionPort& from, const ManagedJunctionPort& to) {
    auto caps=Intersection(from.capabilities,to.capabilities);
    const auto* receiving=ManagedJunctionReceivingRoad(junction);
    const auto owner=[&](const ManagedJunctionPort& port) -> const ManagedJunctionApproach* {
        for(const auto& a:junction.approaches)for(const auto& p:a.ports)if(&p==&port)return &a;
        return nullptr;
    };
    const auto* fromApproach=owner(from);const auto* toApproach=owner(to);
    const auto admitted=[&](const ManagedJunctionApproach* branch,const ManagedJunctionApproach* road,
        const ManagedJunctionPort& port) {
        if(!branch || !IsManagedPedestrianBranch(*branch))return true;
        if(!receiving || !road || road->kind!=ManagedJunctionApproachKind::ReceivingRoadEnd)return false;
        const auto selected=std::find_if(receiving->ports.begin(),receiving->ports.end(),[&](const auto& p){
            return p.definitionLaneIndex==branch->attachedSourceLaneIndex;
        });
        // Only the same physical roadside on the receiving halves. A diagonal
        // turn to another sidewalk must never bypass crosswalk permissions.
        return selected!=receiving->ports.end() && HasCapability(port.capabilities,ManagedLaneCapability::Pedestrians) &&
            std::hypot(port.worldPosition.x-selected->worldPosition.x,port.worldPosition.z-selected->worldPosition.z)<=.25f &&
            std::abs(port.worldPosition.y-selected->worldPosition.y)<=.5f;
    };
    if(!admitted(fromApproach,toApproach,to) || !admitted(toApproach,fromApproach,from))return ManagedLaneCapability::None;
    if (!receiving) return caps;
    for (const auto& divider:receiving->dividers) {
        if (Across(*receiving,from.worldPosition,divider.worldPosition)*
            Across(*receiving,to.worldPosition,divider.worldPosition)>=-0.0001f) continue;
        // Crossing permissions apply to pedestrians as well as vehicles.
        // Reject incompatible ports before matching/emission, so forbidden
        // pedestrian pairs cannot become empty-permission graph edges.
        ManagedEndpointPort policy;
        policy.supports=IntersectCategories(divider.crossing,divider.allowedCrossing);
        auto allowed=DeriveManagedLaneCapabilities(policy);
        if (!IsManagedJunctionDividerOpen(junction,*receiving,divider))
            allowed=static_cast<ManagedLaneCapability>(static_cast<std::uint64_t>(allowed) &
                ~static_cast<std::uint64_t>(VehicleCapabilities));
        caps=Intersection(caps,allowed);
    }
    return Intersection(caps,OpposingCrossingCapabilities(*receiving,fromApproach,from,toApproach,to));
}
const ManagedJunctionPort* FindPort(const ManagedJunction& junction,const ManagedJunctionPortRef& ref) {
    for(const auto& a:junction.approaches)if(a.id==ref.approachId)
        for(const auto& p:a.ports)if(p.definitionLaneIndex==ref.definitionLaneIndex)return &p;
    return nullptr;
}
// Per-movement validity, matching ValidateManagedJunction's movement rules.
void SanitizeMovements(ManagedJunction& junction) {
    std::set<ManagedJunctionMovementId> ids;
    std::erase_if(junction.movements,[&](const ManagedJunctionMovement& m) {
        if(!m.id || ids.contains(m.id) ||
            (m.movement==ManagedEndpointMovement::UTurn ? !ValidUTurn(junction,m) :
                (m.from.approachId==m.to.approachId && (m.movement!=ManagedEndpointMovement::Crossing ||
                    m.from.definitionLaneIndex==m.to.definitionLaneIndex))) ||
            !Any(m.capabilities) || m.centerline.size()<2 ||
            !FindPort(junction,m.from) || !FindPort(junction,m.to) ||
            std::any_of(m.centerline.begin(),m.centerline.end(),[](const auto& p){return !Finite(p);}))
            return true;
        ids.insert(m.id);
        return false;
    });
}
void ComputeTerminals(ManagedJunction& junction) {
    junction.terminalPorts.clear();
    for (const auto& approach : junction.approaches) {
        for (const auto& port : approach.ports) {
            for (const auto capability : {
                ManagedLaneCapability::RoadVehicles,
                ManagedLaneCapability::Pedestrians,
                ManagedLaneCapability::Tram,
                ManagedLaneCapability::Trolley}) {
                if (!HasCapability(port.capabilities, capability)) continue;
                const bool connected = std::any_of(
                    junction.movements.begin(), junction.movements.end(),
                    [&](const auto& movement) {
                        return HasCapability(movement.capabilities, capability) &&
                            ((movement.from.approachId == approach.id &&
                              movement.from.definitionLaneIndex == port.definitionLaneIndex) ||
                             (movement.to.approachId == approach.id &&
                              movement.to.definitionLaneIndex == port.definitionLaneIndex));
                    });
                if (!connected) junction.terminalPorts.push_back({
                    {approach.id, port.definitionLaneIndex}, capability});
            }
        }
    }
}
}

bool IsManagedJunctionDividerOpen(const ManagedJunction& junction,
    const ManagedJunctionApproach& receiving, const ManagedJunctionDivider& divider) noexcept {
    return ManagedJunctionDividerOpening(junction,receiving,divider).has_value();
}

std::optional<std::pair<float,float>> ManagedJunctionDividerOpening(const ManagedJunction& junction,
    const ManagedJunctionApproach& receiving, const ManagedJunctionDivider& divider) noexcept {
    try {
        const auto permitted=DividerCapabilities(divider);
        if (!Any(permitted)) return {};
        struct Mouth { float side, begin, end; ManagedLaneCapability capabilities; };
        std::vector<Mouth> mouths;
        const auto through=Normalize(receiving.outwardTangent);
        // Every arm off the receiving road is a mouth: the second T of a cross
        // is a road end grown into the junction (SegmentEnd), not a Branch
        // (live J6, 2026-10-20: the median never opened).
        for (const auto& branch:junction.approaches) {
            if ((branch.kind!=ManagedJunctionApproachKind::Branch &&
                 branch.kind!=ManagedJunctionApproachKind::SegmentEnd) ||
                !std::any_of(branch.ports.begin(),branch.ports.end(),[&](const auto& p) {
                    return Any(Intersection(p.capabilities,permitted));
                })) continue;
            const auto tangent=Normalize(branch.outwardTangent);
            const float side=-tangent.x*through.z+tangent.z*through.x;
            const float position=Across(receiving,ManagedJunctionApproachCentre(branch),divider.worldPosition);
            if (std::abs(side)<0.0001f || side*position<=0) continue;
            // physicalOrigin can be the first sidewalk lane. Opposite arms
            // then shift their openings in opposite directions and their
            // intersection leaves only a displaced sliver through the divider.
            // Use the same projected driving edges as the receiving road cut.
            const float slope=(tangent.x*through.x+tangent.z*through.z)/side;
            float low=std::numeric_limits<float>::infinity(),high=-low;
            for(const auto& port:branch.ports) {
                if(!HasCapability(port.capabilities,ManagedLaneCapability::RoadVehicles) &&
                    !HasCapability(port.capabilities,ManagedLaneCapability::Tram) &&
                    !HasCapability(port.capabilities,ManagedLaneCapability::Trolley))continue;
                const auto point=ManagedJunctionBoundaryPosition(port);
                const auto delta=Subtract(point,divider.worldPosition);
                const float station=delta.x*through.x+delta.z*through.z-
                    Across(receiving,point,divider.worldPosition)*slope;
                const float halfLane=port.widthMeters*.5f/std::abs(side);
                low=std::min(low,station-halfLane);
                high=std::max(high,station+halfLane);
            }
            if(!std::isfinite(low) || !std::isfinite(high))continue;
            const float center=(low+high)*.5f;
            const float half=ManagedJunctionOpeningHalfWidth(branch,receiving);
            auto capabilities=ManagedLaneCapability::None;
            for (const auto& p:branch.ports) capabilities|=Intersection(p.capabilities,permitted);
            mouths.push_back({side,center-half,center+half,capabilities});
        }
        std::optional<std::pair<float,float>> result;
        for (const auto& a:mouths) for (const auto& b:mouths) {
            if (a.side*b.side>=0 || !Any(Intersection(a.capabilities,b.capabilities))) continue;
            const float begin=std::max(a.begin,b.begin), end=std::min(a.end,b.end);
            if (end-begin>0.01f && (!result || end-begin>result->second-result->first))
                result=std::pair{begin,end};
        }
        return result;
    } catch (...) { return {}; }
}

bool BuildManagedJunctionMovements(ManagedJunction& junction) noexcept {
    try {
        using MovementKey=std::tuple<ManagedJunctionApproachId, std::uint32_t,
            ManagedJunctionApproachId, std::uint32_t>;
        // Movement IDs are held by controller grants, routing restrictions and
        // graph arcs. Keep each port pair's ID; never reuse a retired one.
        std::map<MovementKey, ManagedJunctionMovementId> previousIds;
        ManagedJunctionMovementId nextId = std::max<ManagedJunctionMovementId>(junction.nextMovementId, 1);
        for (const auto& m : junction.movements) {
            if (!m.id) continue;
            previousIds.emplace(MovementKey{m.from.approachId, m.from.definitionLaneIndex,
                m.to.approachId, m.to.definitionLaneIndex}, m.id);
            if (m.id == std::numeric_limits<ManagedJunctionMovementId>::max()) return false;
            nextId = std::max(nextId, m.id + 1);
        }
        junction.nextMovementId = nextId;
        const auto movementId = [&](const MovementKey& key) -> ManagedJunctionMovementId {
            const auto found = previousIds.find(key);
            if (found != previousIds.end()) return found->second;
            if (nextId == std::numeric_limits<ManagedJunctionMovementId>::max()) throw std::overflow_error("movement ids");
            return nextId++;
        };
        junction.movements.clear();
        junction.terminalPorts.clear();
        std::set<MovementKey> emitted;
        std::map<ManagedJunctionApproachId, std::set<std::uint32_t>> straightUsed;
        std::map<ManagedJunctionApproachId, ManagedJunctionApproachId> opposite;
        const bool continuation=IsManagedRoadContinuation(junction);
        const bool connection=IsManagedRoadConnection(junction);
        const bool partition=connection && junction.approaches.size()>2;
        // ROAD_JUNCTION_STRAIGHT_ANGLE / _OPPOSITE_ANGLE (as cosines); a missing key derives no movements.
        const auto straightCosine=CosineLimit(bcc::Key::ROAD_JUNCTION_STRAIGHT_ANGLE);
        const auto oppositeCosine=CosineLimit(bcc::Key::ROAD_JUNCTION_OPPOSITE_ANGLE);
        if (!straightCosine || !oppositeCosine) return false;
        // A native footpath attached at a road seam promotes it to an
        // independent pedestrian side junction, but the two receiving roads
        // still join lane for lane: keep the seam's physical pairing and do
        // not let a partial (clicked-lane) binding replace it.
        const ManagedJunctionApproach* seamRoads[2]{};
        if (IsManagedPedestrianSideJunction(junction)) {
            std::size_t count{};
            for (const auto& approach:junction.approaches)
                if (approach.kind==ManagedJunctionApproachKind::ReceivingRoadEnd && count<2) seamRoads[count++]=&approach;
        }
        const auto seam=[&](const ManagedJunctionApproach& source,const ManagedJunctionApproach& destination) {
            return connection || (seamRoads[1] && ((&source==seamRoads[0] && &destination==seamRoads[1]) ||
                (&source==seamRoads[1] && &destination==seamRoads[0])));
        };
        if (continuation && junction.approaches[0].kind==ManagedJunctionApproachKind::SegmentEnd) {
            const auto& a=junction.approaches[0];
            const auto& b=junction.approaches[1];
            std::uint32_t last{};
            for (const auto& p:a.ports) last=std::max(last,p.definitionLaneIndex);
            for (const auto& d:a.dividers) last=std::max(last,d.definitionLaneIndex);
            // Old finish-placement bindings used the new road's A-end order
            // even at B. Once coincident complete profiles establish a real
            // continuation, repair those saved correspondences before emission.
            for (auto& binding:junction.bindings) {
                const auto index=binding.first.definitionLaneIndex;
                binding.second.definitionLaneIndex=a.segmentSide==b.segmentSide ? last-index : index;
            }
        }
        // A binding naming a lane or road end this junction no longer has can
        // never be satisfied; drop it rather than failing every arm.
        std::erase_if(junction.bindings,[&](const auto& binding) {
            const auto resolved=[&](const ManagedJunctionLaneRef& lane) {
                return std::any_of(junction.approaches.begin(),junction.approaches.end(),
                    [&](const auto& approach){return Matches(approach,lane);});
            };
            return !resolved(binding.first) || !resolved(binding.second) ||
                (binding.first.segmentId==binding.second.segmentId && binding.first.side==binding.second.side);
        });
        if (connection && !partition && !continuation && !junction.bindings.empty()) {
            const auto& a=junction.approaches[0];const auto& b=junction.approaches[1];
            auto direction=Normalize(Subtract(a.outwardTangent,b.outwardTangent));
            if(LengthSquared(direction)<0.5f)direction=Normalize(a.outwardTangent);
            const ManagedFloat3 lateral{-direction.z,0,direction.x};
            std::vector<const ManagedJunctionPort*> first,second;
            for(const auto& p:a.ports)first.push_back(&p);
            for(const auto& p:b.ports)second.push_back(&p);
            const auto order=[&](const auto* p,const auto* q) {
                const auto delta=Subtract(p->worldPosition,q->worldPosition);
                const auto offset=delta.x*lateral.x+delta.z*lateral.z;
                return offset!=0 ? offset<0 : p->definitionLaneIndex<q->definitionLaneIndex;
            };
            std::sort(first.begin(),first.end(),order);std::sort(second.begin(),second.end(),order);
            const auto pairs=TransitionOverlap(first,second,lateral);
            // A two-road transition derives every lane pair physically; a
            // binding only overrides. One stale binding that resolves to no
            // lane or no physical counterpart is dropped rather than failing
            // (and quarantining) the whole junction.
            std::erase_if(junction.bindings,[&](auto& binding) {
                auto* from=&binding.first;auto* to=&binding.second;
                if(Matches(b,*from) && Matches(a,*to))std::swap(from,to);
                if(!Matches(a,*from) || !Matches(b,*to))return true;
                const auto p=std::find_if(first.begin(),first.end(),[&](auto* v){return v->definitionLaneIndex==from->definitionLaneIndex;});
                const auto q=std::find_if(second.begin(),second.end(),[&](auto* v){return v->definitionLaneIndex==to->definitionLaneIndex;});
                const auto delta=Subtract((*p)->worldPosition,(*q)->worldPosition);
                const float across=std::abs(delta.x*lateral.x+delta.z*lateral.z);
                if(across < ((*p)->widthMeters+(*q)->widthMeters)*0.5f-0.001f)return false;
                // Older finish-placement bindings could retain A-end indices
                // at B. Repair only a non-overlapping binding with a proved
                // physical counterpart; never reverse arbitrary lane numbers.
                const auto match=std::find_if(pairs.begin(),pairs.end(),[&](const auto& pair) {
                    return first[pair.first]==*p;
                });
                if(match==pairs.end())return true;
                to->definitionLaneIndex=second[match->second]->definitionLaneIndex;
                return false;
            });
            // Without native incidence the bindings are what make this a
            // transition; dropping all of them would silently reclassify it.
            if(junction.bindings.empty() && !junction.compatibilityEndpointId)return false;
        }

        // Lane merge/split branches (stored at placement) only split from /
        // merge into the adjacent host lane (emitted after pass two). They take
        // no part in opposite pairing, bindings or the general turn pass.
        const bool laneMergeJunction = !connection && IsManagedLaneMergeJunction(junction);
        std::map<ManagedJunctionApproachId, const ManagedJunctionApproach*> parallelHost;
        if (!connection && !partition)
            for (const auto& approach : junction.approaches)
                if (const auto* host = ParallelBranchHost(junction, approach))
                    parallelHost.emplace(approach.id, host);
        const auto parallelPair = [&](const ManagedJunctionApproach& a,
            const ManagedJunctionApproach& b) {
            return parallelHost.contains(a.id) || parallelHost.contains(b.id);
        };

        // Opposite approaches are a global property of the junction. Require
        // mutual best alignment so a T branch cannot steal one half of the
        // through road merely because it is the branch's least-bad option.
        for (const auto& source : junction.approaches) {
            if (partition) break;
            float bestScore = *oppositeCosine;
            ManagedJunctionApproachId best{};
            for (const auto& destination : junction.approaches) {
                if (source.id == destination.id || parallelPair(source, destination)) continue;
                const float score = OppositeScore(source, destination);
                if (score > bestScore) {
                    bestScore = score;
                    best = destination.id;
                }
            }
            if (best) opposite[source.id] = best;
        }
        for (auto iterator = opposite.begin(); iterator != opposite.end();) {
            const auto reverse = opposite.find(iterator->second);
            if (reverse == opposite.end() || reverse->second != iterator->first)
                iterator = opposite.erase(iterator);
            else
                ++iterator;
        }
        if (connection && !partition) {
            opposite[junction.approaches[0].id]=junction.approaches[1].id;
            opposite[junction.approaches[1].id]=junction.approaches[0].id;
        }
        if (seamRoads[1]) {
            opposite[seamRoads[0]->id]=seamRoads[1]->id;
            opposite[seamRoads[1]->id]=seamRoads[0]->id;
        }

        const auto emit = [&](const ManagedJunctionApproach& source,
            const ManagedJunctionPort& from,
            const ManagedJunctionApproach& destination,
            const ManagedJunctionPort& to) {
            const auto capabilities = PermittedMovement(junction,from,to);
            if (!Any(capabilities)) return true;
            const auto key = std::make_tuple(source.id,
                from.definitionLaneIndex, destination.id,
                to.definitionLaneIndex);
            if (!emitted.insert(key).second) return true;
            ManagedJunctionMovement movement;
            movement.id = movementId(key);
            movement.from = {source.id, from.definitionLaneIndex};
            movement.to = {destination.id, to.definitionLaneIndex};
            movement.movement = connection ? ManagedEndpointMovement::Continue :
                Classify(source, destination, capabilities, *straightCosine);
            movement.capabilities = capabilities;
            movement.supportedCategories = IntersectCategories(
                from.supports, to.supports);
            movement.allowedCategories = IntersectCategories(
                from.allowedLongitudinal, to.allowedLongitudinal);
            if (const auto* receiving=ManagedJunctionReceivingRoad(junction))
                for (const auto& divider:receiving->dividers) {
                    if (Across(*receiving,from.worldPosition,divider.worldPosition)*
                        Across(*receiving,to.worldPosition,divider.worldPosition)>=-0.0001f) continue;
                    // Preserve the registry's category restrictions as well as
                    // the broad vehicle capability used for physical matching.
                    movement.supportedCategories=IntersectCategories(movement.supportedCategories,divider.crossing);
                    movement.allowedCategories=IntersectCategories(movement.allowedCategories,divider.allowedCrossing);
                }
            movement.centerline = BuildManagedJunctionCurve(from, to);
            junction.movements.push_back(std::move(movement));
            return true;
        };

        // Pass one: preserve placement bindings, then derive only the best
        // maximum-overlap straight correspondence for unbound opposite pairs.
        for (const auto& source : junction.approaches) {
            for (const auto& destination : junction.approaches) {
                if (source.id == destination.id || parallelPair(source, destination)) continue;
                bool hasBinding{};
                for (const auto& binding : junction.bindings) {
                    const ManagedJunctionLaneRef* fromRef{};
                    const ManagedJunctionLaneRef* toRef{};
                    if (Matches(source, binding.first) &&
                        Matches(destination, binding.second)) {
                        fromRef = &binding.first;
                        toRef = &binding.second;
                    } else if (Matches(source, binding.second) &&
                        Matches(destination, binding.first)) {
                        fromRef = &binding.second;
                        toRef = &binding.first;
                    } else continue;
                    const auto from = std::find_if(source.ports.begin(),
                        source.ports.end(), [&](const auto& port) {
                            return port.definitionLaneIndex ==
                                fromRef->definitionLaneIndex;
                        });
                    const auto to = std::find_if(destination.ports.begin(),
                        destination.ports.end(), [&](const auto& port) {
                            return port.definitionLaneIndex ==
                                toRef->definitionLaneIndex;
                        });
                    // A binding to a lane that no longer has a port is stale:
                    // skip it (physical pairing still applies) instead of
                    // failing the whole junction.
                    if (from == source.ports.end() ||
                        to == destination.ports.end()) continue;
                    hasBinding = true;
                    if (!emit(source, *from, destination, *to)) return false;
                    straightUsed[source.id].insert(from->definitionLaneIndex);
                    straightUsed[destination.id].insert(to->definitionLaneIndex);
                }
                // Separate terminal roads may occupy different groups of one
                // profile. Their explicit pairs are the complete connection;
                // a sibling road is not another turn or an inferred lane match.
                if (partition) continue;
                const auto paired = opposite.find(source.id);
                const bool seamPair=seam(source,destination);
                if ((hasBinding && !seamPair) || paired == opposite.end() ||
                    paired->second != destination.id) continue;
                std::vector<const ManagedJunctionPort*> from;
                std::vector<const ManagedJunctionPort*> to;
                for (const auto& port : source.ports) from.push_back(&port);
                for (const auto& port : destination.ports) to.push_back(&port);
                if (continuation && source.kind==ManagedJunctionApproachKind::SegmentEnd) {
                    const auto byIndex=[](const auto* a,const auto* b) {
                        return a->definitionLaneIndex<b->definitionLaneIndex;
                    };
                    std::sort(from.begin(),from.end(),byIndex);
                    std::sort(to.begin(),to.end(),byIndex);
                    if (source.segmentSide==destination.segmentSide) std::reverse(to.begin(),to.end());
                    for (std::size_t i=0;i<from.size();++i)
                        if (!emit(source,*from[i],destination,*to[i])) return false;
                    continue;
                }
                // Definition order follows native A-to-B orientation. Two
                // facing A ends therefore have opposite lane-index order.
                // Compare both profiles in one physical coordinate frame;
                // travel policy must not choose the physical correspondence.
                const auto common=Normalize(Subtract(source.outwardTangent,destination.outwardTangent));
                const auto direction = seamPair && LengthSquared(common)>0.5f ? common :
                    Normalize(source.outwardTangent);
                const auto lateral = [&](const auto* port) {
                    return (static_cast<double>(port->worldPosition.x)-source.physicalOrigin.x) *
                            -direction.z +
                        (static_cast<double>(port->worldPosition.z)-source.physicalOrigin.z) * direction.x;
                };
                const auto physicalOrder = [&](const auto* first, const auto* second) {
                    const auto a = lateral(first), b = lateral(second);
                    return a != b ? a < b : first->definitionLaneIndex < second->definitionLaneIndex;
                };
                std::sort(from.begin(),from.end(),physicalOrder);
                std::sort(to.begin(),to.end(),physicalOrder);
                const auto pairs=seamPair ? TransitionOverlap(from,to,{-direction.z,0,direction.x}) :
                    MaximumOverlap(from,to);
                for (const auto [fromIndex, toIndex] : pairs) {
                    if (seamPair && !continuation && std::any_of(emitted.begin(),emitted.end(),
                        [&](const auto& key) {
                            const auto& [sourceId,sourceLane,destinationId,destinationLane]=key;
                            return sourceId==source.id && destinationId==destination.id &&
                                ((sourceLane==from[fromIndex]->definitionLaneIndex &&
                                  destinationLane!=to[toIndex]->definitionLaneIndex) ||
                                 (destinationLane==to[toIndex]->definitionLaneIndex &&
                                  sourceLane!=from[fromIndex]->definitionLaneIndex));
                        })) continue;
                    if (!emit(source, *from[fromIndex], destination,
                            *to[toIndex])) return false;
                    straightUsed[source.id].insert(
                        from[fromIndex]->definitionLaneIndex);
                    straightUsed[destination.id].insert(
                        to[toIndex]->definitionLaneIndex);
                }
                // Straight candidates (J3b live 2026-10-20; the derivation's
                // OppositeStraight does the same): an arriving traffic lane the
                // overlap left without a directed straight movement gets one
                // onto the nearest permitted departing lane. Either of two
                // equally near lanes can win the overlap, so the turn-lane
                // allocation must be able to choose; it keeps a candidate only
                // where the arm has no dedicated straight lane.
                if (seamPair || connection || laneMergeJunction) continue;
                for (const auto& p : source.ports) {
                    if (!TrafficPort(p) || !Arriving(p)) continue;
                    const bool served = std::any_of(junction.movements.begin(), junction.movements.end(),
                        [&](const auto& m) {
                            const auto* to = PortOf(junction, m.to);
                            return m.from.approachId == source.id && m.from.definitionLaneIndex == p.definitionLaneIndex &&
                                m.to.approachId == destination.id && to && Departing(*to) &&
                                Any(Intersection(m.capabilities, kTrafficCapabilities));
                        });
                    if (served) continue;
                    const ManagedJunctionPort* nearest{};
                    float nearestDistance{};
                    for (const auto& q : destination.ports) {
                        if (!TrafficPort(q) || !Departing(q) ||
                            !Any(Intersection(PermittedMovement(junction, p, q), kTrafficCapabilities))) continue;
                        const float d = Distance(p.worldPosition, q.worldPosition);
                        if (!nearest || d < nearestDistance) {nearest = &q; nearestDistance = d;}
                    }
                    if (nearest && !emit(source, p, destination, *nearest)) return false;
                }
            }
        }

        // Pass two: connect crossing approaches. Ports are taken from the turn
        // side first (preferring ports unused by a straight correspondence sent
        // a turn across the straight lanes, J3b live 2026-10-20); destination
        // ports unused by a straight correspondence are considered first, then
        // lanes are reused inward so ordinary multi-lane turns remain possible.
        for (const auto& source : junction.approaches) {
            if (partition) break;
            for (const auto& destination : junction.approaches) {
                if (source.id == destination.id || parallelPair(source, destination)) continue;
                const auto paired = opposite.find(source.id);
                if (paired != opposite.end() && paired->second == destination.id)
                    continue;
                const auto fromDirection = Normalize(source.outwardTangent);
                const auto toDirection = Normalize(destination.outwardTangent);
                const float cross = (-fromDirection.x) * toDirection.z -
                    (-fromDirection.z) * toDirection.x;
                const bool leftTurn = cross >= 0.0f;
                const auto fromOrder = TurnPortOrder(source, {}, true, leftTurn);
                const auto toOrder = TurnPortOrder(destination,
                    straightUsed[destination.id], false, leftTurn);
                std::set<std::size_t> usedDestination;
                for (const auto fromIndex : fromOrder) {
                    const auto match = std::find_if(toOrder.begin(), toOrder.end(),
                        [&](const std::size_t toIndex) {
                            if (usedDestination.contains(toIndex)) return false;
                            const auto& from = source.ports[fromIndex];
                            const auto& to = destination.ports[toIndex];
                            const auto permitted = PermittedMovement(junction, from, to);
                            return Any(permitted) && DirectedPair(from, to, permitted);
                        });
                    if (match == toOrder.end()) continue;
                    if (!emit(source, source.ports[fromIndex], destination,
                            destination.ports[*match])) return false;
                    usedDestination.insert(*match);
                }
            }
        }

        // Parallel branches: only the host lane physically next to the branch
        // splits into it (straight + turn arrow on that lane) or receives it.
        // That lane must be the nearest host traffic lane of all, so a split
        // or merge never crosses the carriageway or the opposite direction.
        for (const auto& [branchId, host] : parallelHost) {
            const auto branch = std::find_if(junction.approaches.begin(), junction.approaches.end(),
                [&](const auto& a) {return a.id == branchId;});
            if (branch == junction.approaches.end()) continue;
            const ManagedJunctionPort* adjacent{};
            // The branch traffic lane nearest the host. Only this lane takes
            // part in the taper; further branch lanes (a ramp converted to a
            // wider type keeps laneMerge) get no lane-merge movement.
            const ManagedJunctionPort* joining{};
            float nearest{};
            for (const auto& p : host->ports) {
                if (!TrafficPort(p)) continue;
                for (const auto& q : branch->ports) {
                    if (!TrafficPort(q)) continue;
                    const float d = Distance(p.worldPosition, q.worldPosition);
                    if (!adjacent || d < nearest) {adjacent = &p; joining = &q; nearest = d;}
                }
            }
            if (!adjacent || !joining) continue;
            const auto travel = Normalize(Scale(host->outwardTangent, -1.0f));
            // Side of the branch seen from the host's cross-section centre.
            // Not host->physicalOrigin: for a road end without an explicit
            // origin that is the first usable port, which is the socket lane
            // itself when the branch joins lane 0 (live 2026-10-07: the split
            // arrow on a bridge curved away from the ramp). The adjacent lane
            // lies on the branch side; when it is central (one-lane host) the
            // branch lane's guide (its next sample away from the join) decides.
            const auto centre = ManagedJunctionApproachCentre(*host);
            const auto sideOf = [&](const ManagedFloat3& point) {
                const auto offset = Subtract(point, centre);
                return travel.x * offset.z - travel.z * offset.x;
            };
            float side = sideOf(adjacent->worldPosition);
            if (std::abs(side) < 0.25f)
                for (const auto& q : branch->ports)
                    if (TrafficPort(q) && std::abs(sideOf(q.outwardGuide)) > std::abs(side))
                        side = sideOf(q.outwardGuide);
            const auto turn = side >= 0.0f ?
                ManagedEndpointMovement::Left : ManagedEndpointMovement::Right;
            const auto add = [&](const ManagedJunctionApproach& source, const ManagedJunctionPort& from,
                const ManagedJunctionApproach& destination, const ManagedJunctionPort& to,
                const ManagedEndpointMovement kind) {
                const auto before = junction.movements.size();
                if (!emit(source, from, destination, to)) return false;
                if (junction.movements.size() != before) junction.movements.back().movement = kind;
                return true;
            };
            {
                const auto& q = *joining;
                if (Arriving(*adjacent) && Departing(q) &&
                    !add(*host, *adjacent, *branch, q, turn)) return false;
                if (Arriving(q) && Departing(*adjacent) &&
                    !add(*branch, q, *host, *adjacent, ManagedEndpointMovement::Merge)) return false;
            }
        }

        // A 2-arm connection has no crossing pass. Where the physical pairing
        // left a traffic port without any arriving->departing movement, add the
        // nearest compatible directed pair so a one-way road cannot dead-end.
        if (connection && !partition) {
            const auto departing=[&](const ManagedJunctionPortRef& ref) {
                for(const auto& a:junction.approaches)if(a.id==ref.approachId)
                    for(const auto& p:a.ports)if(p.definitionLaneIndex==ref.definitionLaneIndex)return Departing(p);
                return false;
            };
            const auto directedFrom=[&](const ManagedJunctionApproach& a,const ManagedJunctionPort& p,bool) {
                return std::any_of(junction.movements.begin(),junction.movements.end(),[&](const auto& m) {
                    return Any(Intersection(m.capabilities,kTrafficCapabilities)) &&
                        m.from.approachId==a.id && m.from.definitionLaneIndex==p.definitionLaneIndex &&
                        departing(m.to);
                });
            };
            // Only a lane that was paired, but solely against the traffic
            // direction, is repaired. A lane left unpaired by a width change
            // stays a terminal (it must not cut across other strips).
            const auto paired=[&](const ManagedJunctionApproach& a,const ManagedJunctionPort& p) {
                return std::any_of(junction.movements.begin(),junction.movements.end(),[&](const auto& m) {
                    return Any(Intersection(m.capabilities,kTrafficCapabilities)) &&
                        m.from.approachId==a.id && m.from.definitionLaneIndex==p.definitionLaneIndex;
                });
            };
            for (int pass=0;pass<2;++pass) {
                const auto& source=junction.approaches[pass];
                const auto& destination=junction.approaches[1-pass];
                for (const auto& from:source.ports) {
                    if(!TrafficPort(from) || !Arriving(from) || !paired(source,from) ||
                        directedFrom(source,from,true))continue;
                    const ManagedJunctionPort* best{};float bestDistance{};
                    for (const auto& to:destination.ports) {
                        if(!TrafficPort(to) || !Departing(to))continue;
                        const auto permitted=PermittedMovement(junction,from,to);
                        if(!Any(Intersection(permitted,kTrafficCapabilities)))continue;
                        const float d=Distance(from.worldPosition,to.worldPosition);
                        if(!best || d<bestDistance){best=&to;bestDistance=d;}
                    }
                    if(best && !emit(source,from,destination,*best))return false;
                }
            }
        }

        // A lane merge/split keeps straight on its split lane (user 2026-10-08:
        // the outer lane carries both the through traffic and the off-ramp);
        // turn-lane allocation would make that lane exit-only.
        if (!connection && !laneMergeJunction) AssignRoadTurnLanes(junction);

        // Pass three: crosswalks connect the outer pedestrian-capable ports of
        // one approach across its own profile. Every intervening lane/divider
        // must explicitly permit the crossing category. This is distinct from
        // turning between approaches and therefore keeps its own graph class.
        for (const auto& approach : junction.approaches) {
            // A lane taper has no mouth to cross: no zebra across the host.
            if (connection || laneMergeJunction) break;
            std::vector<const ManagedJunctionPort*> pedestrianPorts;
            for (const auto& port : approach.ports)
                if (HasCapability(port.capabilities,
                        ManagedLaneCapability::Pedestrians))
                    pedestrianPorts.push_back(&port);
            if (pedestrianPorts.size() < 2) continue;
            std::sort(pedestrianPorts.begin(), pedestrianPorts.end(),
                [](const auto* first, const auto* second) {
                    return first->definitionLaneIndex < second->definitionLaneIndex;
                });
            const auto* first = pedestrianPorts.front();
            const auto* second = pedestrianPorts.back();
            if (first->definitionLaneIndex + 1 >=
                    second->definitionLaneIndex) continue;
            auto supported = IntersectCategories(first->supports, second->supports);
            auto allowed = IntersectCategories(first->allowedLongitudinal,
                second->allowedLongitudinal);
            const auto constrain = [&](const std::uint32_t index,
                const std::vector<TrafficCategoryId>& crossing,
                const std::vector<TrafficCategoryId>& allowedCrossing) {
                if (index <= first->definitionLaneIndex ||
                    index >= second->definitionLaneIndex) return;
                supported = IntersectCategories(supported, crossing);
                allowed = IntersectCategories(allowed, allowedCrossing);
            };
            for (const auto& port : approach.ports)
                constrain(port.definitionLaneIndex, port.crossing,
                    port.allowedCrossing);
            for (const auto& divider : approach.dividers)
                constrain(divider.definitionLaneIndex, divider.crossing,
                    divider.allowedCrossing);
            if (supported.empty()) continue;
            const auto append = [&](const ManagedJunctionPort& from,
                const ManagedJunctionPort& to) {
                const auto key = std::make_tuple(approach.id,
                    from.definitionLaneIndex, approach.id,
                    to.definitionLaneIndex);
                if (!emitted.insert(key).second) return;
                ManagedJunctionMovement movement;
                movement.id = movementId(key);
                movement.from = {approach.id, from.definitionLaneIndex};
                movement.to = {approach.id, to.definitionLaneIndex};
                movement.movement = ManagedEndpointMovement::Crossing;
                movement.capabilities = ManagedLaneCapability::Pedestrians;
                movement.supportedCategories = supported;
                movement.allowedCategories = allowed;
                const auto start = ManagedJunctionBoundaryPosition(from);
                const auto finish = ManagedJunctionBoundaryPosition(to);
                movement.centerline.reserve(13);
                for (std::uint32_t sample = 0; sample <= 12; ++sample) {
                    const float t = static_cast<float>(sample) / 12.0f;
                    movement.centerline.push_back(Add(Scale(start, 1.0f - t),
                        Scale(finish, t)));
                }
                junction.movements.push_back(std::move(movement));
            };
            append(*first, *second);
            append(*second, *first);
        }
        // One malformed movement (non-finite curve, unresolved port) is
        // dropped on its own; the remaining arms stay connected.
        SanitizeMovements(junction);
        ComputeTerminals(junction);
        junction.nextMovementId = nextId;
        return ValidateManagedJunction(junction);
    } catch (...) {
        junction.movements.clear();
        junction.terminalPorts.clear();
        return false;
    }
}

bool IsManagedJunctionInteriorLaneOccupied(
    const ManagedJunctionNetwork& network, const WorldSegmentId segmentId,
    const std::uint32_t sampleInterval,
    const std::uint32_t definitionLaneIndex) noexcept {
    if (!segmentId || sampleInterval == NoNativeSampleIndex ||
        definitionLaneIndex == NoLaneIndex) return false;
    try {
        for (const auto& junction : network.junctions) {
            const bool station = std::any_of(junction.approaches.begin(),
                junction.approaches.end(), [&](const auto& approach) {
                    return approach.segmentId == segmentId &&
                        approach.sampleInterval == sampleInterval &&
                        (approach.kind == ManagedJunctionApproachKind::InteriorBefore ||
                         approach.kind == ManagedJunctionApproachKind::InteriorAfter);
                });
            if (!station) continue;
            if (std::any_of(junction.approaches.begin(), junction.approaches.end(),
                [&](const auto& approach) {
                    return approach.kind == ManagedJunctionApproachKind::Branch &&
                        approach.attachedSourceLaneIndex == definitionLaneIndex;
                })) return true;
        }
    } catch (...) {
    }
    return false;
}

bool IsManagedJunctionSegmentEndConnected(
    const ManagedJunctionNetwork& network, const WorldSegmentId segmentId,
    const ManagedEndpointSide side) noexcept {
    if (!segmentId || side == ManagedEndpointSide::External) return false;
    try {
        for (const auto& junction : network.junctions)
            if (std::any_of(junction.approaches.begin(), junction.approaches.end(),
                [&](const auto& approach) {
                    return approach.segmentId == segmentId &&
                        approach.segmentSide == side &&
                        (approach.kind == ManagedJunctionApproachKind::SegmentEnd ||
                         approach.kind == ManagedJunctionApproachKind::Branch ||
                         approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd);
                })) return true;
    } catch (...) {
    }
    return false;
}

bool IsManagedJunctionMergeJoinProtected(const ManagedJunctionNetwork& network,
    WorldSegmentId first, ManagedEndpointSide firstSide,
    WorldSegmentId second, ManagedEndpointSide secondSide) noexcept {
    for (const auto& junction : network.junctions) {
        for (const auto& approach : junction.approaches) {
            // Interior arms sit at an interior station, not at the road end.
            if (!IsManagedJunctionEndKind(approach.kind)) continue;
            if (!((approach.segmentId == first && approach.segmentSide == firstSide) ||
                  (approach.segmentId == second && approach.segmentSide == secondSide))) continue;
            // Ordinary two-road end connections are also represented in the
            // graph; they may collapse when native merging removes that join.
            if (junction.approaches.size() > 2 ||
                approach.kind == ManagedJunctionApproachKind::ReceivingRoadEnd ||
                approach.kind == ManagedJunctionApproachKind::Branch) return true;
        }
    }
    return false;
}

bool ReconcileManagedJunctionControls(ManagedJunction& junction,bool& changed) noexcept {
    changed=false;
    try {
        auto controls=junction.controls;
        const auto previousSize=controls.incoming.size();
        std::erase_if(controls.incoming,[&](const auto& control) {
            const auto approach=std::find_if(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a) {
                return a.id==control.approach;
            });
            return approach==junction.approaches.end() || (control.laneIndex!=NoLaneIndex &&
                std::none_of(approach->ports.begin(),approach->ports.end(),[&](const auto& p) {
                    return p.definitionLaneIndex==control.laneIndex;
                }));
        });
        bool modified=controls.incoming.size()!=previousSize;
        for (auto& phase:controls.phases) {
            const auto size=phase.greenGroups.size();
            std::erase_if(phase.greenGroups,[&](std::uint32_t group) {
                return std::none_of(controls.incoming.begin(),controls.incoming.end(),[&](const auto& control) {
                    return control.signalGroup && control.signalGroup==group;
                });
            });
            modified|=size!=phase.greenGroups.size();
        }
        if (modified) {
            if (controls.revision==std::numeric_limits<std::uint64_t>::max()) return false;
            ++controls.revision;
        }
        auto validated=junction;validated.controls=controls;
        if (!traffic::ValidControls(validated)) return false;
        if (modified) junction.controls=std::move(controls);
        changed=modified;
        return true;
    } catch (...) { return false; }
}

struct ManagedJunctionNetworkSlot::State final {
    std::atomic<ManagedJunctionNetworkPtr> active;
};

ManagedJunctionNetworkSlot::ManagedJunctionNetworkSlot() noexcept = default;
ManagedJunctionNetworkSlot::~ManagedJunctionNetworkSlot() noexcept = default;

bool ManagedJunctionNetworkSlot::Initialize() noexcept {
    if (state_) return true;
    try {
        state_ = std::make_unique<State>();
        return true;
    } catch (...) {
        return false;
    }
}

ManagedJunctionNetworkPtr ManagedJunctionNetworkSlot::Snapshot() const noexcept {
    return state_ ? state_->active.load(std::memory_order_acquire) : nullptr;
}

bool ManagedJunctionNetworkSlot::Publish(
    ManagedJunctionNetworkPtr network) noexcept {
    if (!state_) return false;
    state_->active.store(std::move(network), std::memory_order_release);
    return true;
}

void ManagedJunctionNetworkSlot::Clear() noexcept {
    if (state_) state_->active.store({}, std::memory_order_release);
}

bool IsManagedPedestrianBranch(const ManagedJunctionApproach& approach) noexcept {
    return approach.kind==ManagedJunctionApproachKind::Branch &&
        approach.definitionIdentity.manager==4 && approach.attachedSourceLaneIndex!=NoLaneIndex &&
        !approach.ports.empty() && std::all_of(approach.ports.begin(),approach.ports.end(),[](const auto& port){
            return HasCapability(port.capabilities,ManagedLaneCapability::Pedestrians) &&
                !HasCapability(port.capabilities,ManagedLaneCapability::RoadVehicles|ManagedLaneCapability::Tram|ManagedLaneCapability::Trolley);
        });
}
// A vanilla footpath link at a split road is a plain SegmentEnd arm with no attached source lane (imported links
// carry no builder branch); same pedestrian-only capability test as the Branch form.
bool IsManagedPedestrianSegmentEnd(const ManagedJunctionApproach& approach) noexcept {
    return approach.kind==ManagedJunctionApproachKind::SegmentEnd &&
        approach.definitionIdentity.manager==4 &&
        !approach.ports.empty() && std::all_of(approach.ports.begin(),approach.ports.end(),[](const auto& port){
            return HasCapability(port.capabilities,ManagedLaneCapability::Pedestrians) &&
                !HasCapability(port.capabilities,ManagedLaneCapability::RoadVehicles|ManagedLaneCapability::Tram|ManagedLaneCapability::Trolley);
        });
}
bool IsManagedPedestrianSideJunction(const ManagedJunction& junction) noexcept {
    std::size_t roads{},footpaths{};
    // FOOTPATH_SIDE_JOIN_ON_BRIDGES: 1 lets a footpath side-join a road bridge hub too. The bridge is the definition's
    // registry form (never its main type). A missing switch joins nothing.
    const auto onBridges=bcc::RequireSwitch(bcc::Key::FOOTPATH_SIDE_JOIN_ON_BRIDGES,ConstantsSite);
    if(!onBridges)return false;
    for(const auto& approach:junction.approaches) {
        if(approach.kind==ManagedJunctionApproachKind::ReceivingRoadEnd &&
            approach.definitionIdentity.manager==0 &&
            (*onBridges || !IsManagedBridgeDefinition(approach.definitionIdentity)))++roads;
        else if(IsManagedPedestrianBranch(approach) || IsManagedPedestrianSegmentEnd(approach))++footpaths;
        else return false;
    }
    return roads==2 && footpaths>0;
}

bool IsManagedReceivingRoadContinuation(const ManagedJunction& junction) noexcept {
    return IsManagedRoadConnection(junction);
}

const char* ManagedEndpointPartitionReasonName(const ManagedEndpointPartitionReason reason) noexcept {
    using R=ManagedEndpointPartitionReason;
    switch (reason) {
    case R::Partition: return "partition";
    case R::TooFewApproaches: return "too_few_approaches";
    case R::NoCompatibilityEndpoint: return "no_compatibility_endpoint";
    case R::NoBindings: return "no_bindings";
    case R::InvalidProfile: return "invalid_profile";
    case R::NotSegmentEnd: return "not_segment_end";
    case R::DuplicateApproach: return "duplicate_approach";
    case R::UnboundApproach: return "unbound_approach";
    case R::UnresolvedBinding: return "unresolved_binding";
    case R::DuplicateBinding: return "duplicate_binding";
    }
    return "unknown";
}

ManagedEndpointPartitionReason ManagedEndpointPartitionStatus(const ManagedJunction& junction) noexcept try {
    using R=ManagedEndpointPartitionReason;
    if (junction.approaches.size()<3) return R::TooFewApproaches;
    if (!junction.compatibilityEndpointId) return R::NoCompatibilityEndpoint;
    if (junction.bindings.empty()) return R::NoBindings;
    // User rule (2026-10-06): road ends joined end to end are never an
    // intersection. Geometry (facing, lane alignment, widths, overlapping
    // mouths) no longer demotes a bound end to a paved junction; the bent last
    // chord and native snap offsets made that fail silently. Only structural
    // faults remain: an approach without any recorded lane binding would get
    // no transition movement at all, so it keeps the intersection model.
    const auto sameRef=[](const ManagedJunctionLaneRef& a,const ManagedJunctionLaneRef& b) {
        return a.segmentId==b.segmentId && a.side==b.side &&
            a.definitionLaneIndex==b.definitionLaneIndex;
    };
    const auto findApproach=[&](const ManagedJunctionLaneRef& ref) {
        return std::find_if(junction.approaches.begin(),junction.approaches.end(),
            [&](const auto& approach) { return Matches(approach,ref); });
    };
    const auto validStrip=[](const auto& strip) {
        return strip.definitionLaneIndex!=NoLaneIndex && Finite(strip.worldPosition) &&
            std::isfinite(strip.widthMeters) && strip.widthMeters>0;
    };
    for (std::size_t i=0;i<junction.approaches.size();++i) {
        const auto& approach=junction.approaches[i];
        if (!approach.id || !approach.segmentId ||
            approach.kind!=ManagedJunctionApproachKind::SegmentEnd ||
            (approach.segmentSide!=ManagedEndpointSide::A && approach.segmentSide!=ManagedEndpointSide::B) ||
            approach.definitionIdentity.manager!=0 || approach.ports.empty()) return R::NotSegmentEnd;
        if (!std::all_of(approach.ports.begin(),approach.ports.end(),validStrip) ||
            !std::all_of(approach.dividers.begin(),approach.dividers.end(),validStrip)) return R::InvalidProfile;
        for (std::size_t j=0;j<i;++j)
            if (junction.approaches[j].id==approach.id ||
                junction.approaches[j].segmentId==approach.segmentId) return R::DuplicateApproach;
        // Unbound lanes remain terminal, but an entirely unrecorded approach
        // cannot turn an actual intersection into an invisible connection.
        if (std::none_of(junction.bindings.begin(),junction.bindings.end(),[&](const auto& binding) {
            return Matches(approach,binding.first) || Matches(approach,binding.second);
        })) return R::UnboundApproach;
    }
    for (std::size_t i=0;i<junction.bindings.size();++i) {
        const auto& binding=junction.bindings[i];
        const auto first=findApproach(binding.first),second=findApproach(binding.second);
        if (first==junction.approaches.end() || second==junction.approaches.end() || first==second)
            return R::UnresolvedBinding;
        const auto hasPort=[](const ManagedJunctionApproach& approach,const ManagedJunctionLaneRef& ref) {
            return std::any_of(approach.ports.begin(),approach.ports.end(),[&](const auto& port) {
                return port.definitionLaneIndex==ref.definitionLaneIndex;
            });
        };
        if (!hasPort(*first,binding.first) || !hasPort(*second,binding.second)) return R::UnresolvedBinding;
        for (std::size_t j=0;j<i;++j) {
            const auto& previous=junction.bindings[j];
            if (sameRef(binding.first,previous.first) || sameRef(binding.first,previous.second) ||
                sameRef(binding.second,previous.first) || sameRef(binding.second,previous.second)) return R::DuplicateBinding;
        }
    }
    return R::Partition;
} catch (...) { return ManagedEndpointPartitionReason::InvalidProfile; }

bool IsManagedRoadTransition(const ManagedJunction& junction) noexcept {
    // SEAM_ROUND D5: a derived Through/ThroughPartition (lane-count seam) is a road transition whenever
    // every approach is a manager-0 road SegmentEnd with ports, even with an unbound approach (F19) or a
    // skipped pairing; it never paves or paints as an intersection.
    if (junction.seam && junction.approaches.size()>=2) {
        const bool allRoadEnds=std::all_of(junction.approaches.begin(),junction.approaches.end(),
            [](const ManagedJunctionApproach& approach) {
                return approach.kind==ManagedJunctionApproachKind::SegmentEnd &&
                    approach.segmentSide!=ManagedEndpointSide::External &&
                    approach.definitionIdentity.manager==0 && !approach.ports.empty();
            });
        const bool selfJoin=junction.approaches.size()==2 &&
            (junction.approaches[0].segmentId==junction.approaches[1].segmentId ||
             IsManagedRoadContinuation(junction));
        if (allRoadEnds && !selfJoin) return true;
    }
    if (junction.approaches.size()>2)
        return ManagedEndpointPartitionStatus(junction)==ManagedEndpointPartitionReason::Partition;
    if (junction.approaches.size() != 2 || IsManagedRoadContinuation(junction)) return false;
    // Only native endpoint incidence is a transition. Interior side branches
    // remain intersections even when only two approaches have been published.
    const auto& a = junction.approaches[0];
    const auto& b = junction.approaches[1];
    if (a.segmentId == b.segmentId) return false;
    for (const auto& approach : junction.approaches)
        if (approach.kind != ManagedJunctionApproachKind::SegmentEnd ||
            approach.segmentSide == ManagedEndpointSide::External ||
            approach.definitionIdentity.manager != 0 || approach.ports.empty()) return false;
    return junction.compatibilityEndpointId != 0 || !junction.bindings.empty();
}

bool IsManagedRoadConnection(const ManagedJunction& junction) noexcept {
    return IsManagedRoadContinuation(junction) || IsManagedRoadTransition(junction);
}

bool IsManagedTurnaroundJunction(const ManagedJunction& junction) noexcept {
    return junction.approaches.size() == 1 &&
        junction.approaches.front().kind == ManagedJunctionApproachKind::SegmentEnd;
}

bool IsManagedRoadContinuation(const ManagedJunction& junction) noexcept {
    if (junction.approaches.size() != 2) return false;
    const auto& a = junction.approaches[0];
    const auto& b = junction.approaches[1];
    if (a.kind == ManagedJunctionApproachKind::ReceivingRoadEnd &&
        b.kind == ManagedJunctionApproachKind::ReceivingRoadEnd) return true;
    if (a.kind != ManagedJunctionApproachKind::SegmentEnd ||
        b.kind != ManagedJunctionApproachKind::SegmentEnd ||
        a.segmentSide == ManagedEndpointSide::External ||
        b.segmentSide == ManagedEndpointSide::External ||
        a.definitionIdentity.manager < 0 ||
        IsManagedMudDefinition(a.definitionIdentity) ||
        a.definitionIdentity.manager != b.definitionIdentity.manager ||
        a.definitionIdentity.mainType != b.definitionIdentity.mainType ||
        a.definitionIdentity.subType != b.definitionIdentity.subType ||
        a.ports.empty() || a.ports.size() != b.ports.size() ||
        a.dividers.size() != b.dividers.size()) return false;
    // physicalOrigin may be an explicit road anchor or the first traversable
    // lane. Those are different references, especially for facing B/B ends.
    // Compare the same physical cross-section reference on both approaches.
    const auto profileCenter = [](const auto& approach) {
        const auto origin=approach.ports.front().worldPosition;
        double x{}, y{}, z{}, width{};
        const auto include=[&](const auto& lane) {
            const double w=lane.widthMeters;
            x+=(double(lane.worldPosition.x)-origin.x)*w;
            y+=(double(lane.worldPosition.y)-origin.y)*w;
            z+=(double(lane.worldPosition.z)-origin.z)*w;
            width+=w;
        };
        for (const auto& port : approach.ports) include(port);
        for (const auto& divider : approach.dividers) include(divider);
        return width>0 ? ManagedFloat3{float(origin.x+x/width),float(origin.y+y/width),
            float(origin.z+z/width)} : origin;
    };
    const auto centerA=profileCenter(a), centerB=profileCenter(b);
    if (!Finite(centerA) || !Finite(centerB) || Distance(centerA,centerB)>0.05f) return false;
    // Match the complete authored profile in physical order. Opposite A/B
    // ends preserve indices; facing A/A or B/B ends reverse them. Do not use
    // travel direction: a tool policy change must not create an intersection.
    const auto lastIndex = [](const auto& approach) {
        std::uint32_t result{};
        for (const auto& p : approach.ports) result=std::max(result,p.definitionLaneIndex);
        for (const auto& d : approach.dividers) result=std::max(result,d.definitionLaneIndex);
        return result;
    };
    const auto last = lastIndex(a);
    if (last != lastIndex(b)) return false;
    const auto counterpart = [&](std::uint32_t index) {
        return a.segmentSide == b.segmentSide ? last-index : index;
    };
    for (const auto& p : a.ports) {
        const auto q=std::find_if(b.ports.begin(),b.ports.end(),[&](const auto& candidate) {
            return candidate.definitionLaneIndex == counterpart(p.definitionLaneIndex);
        });
        if (q == b.ports.end() || p.kind != q->kind || p.capabilities != q->capabilities ||
            p.laneFeatures != q->laneFeatures || std::abs(p.widthMeters-q->widthMeters)>0.001f)
            return false;
    }
    for (const auto& d : a.dividers) {
        const auto e=std::find_if(b.dividers.begin(),b.dividers.end(),[&](const auto& candidate) {
            return candidate.definitionLaneIndex == counterpart(d.definitionLaneIndex);
        });
        if (e == b.dividers.end() || d.laneFeatures != e->laneFeatures ||
            std::abs(d.widthMeters-e->widthMeters)>0.001f) return false;
    }
    for (const auto& binding : junction.bindings) {
        const auto* first=&binding.first;
        const auto* second=&binding.second;
        if (Matches(b,*first) && Matches(a,*second)) std::swap(first,second);
        if (!Matches(a,*first) || !Matches(b,*second)) return false;
        const auto contains=[](const auto& ports, auto index) {
            return std::any_of(ports.begin(),ports.end(),[&](const auto& p) {
                return p.definitionLaneIndex==index;
            });
        };
        if (!contains(a.ports,first->definitionLaneIndex) ||
            !contains(b.ports,second->definitionLaneIndex)) return false;
    }
    return true;
}

bool RefreshManagedJunctionPolicies(ManagedJunctionNetwork& network,
    const std::span<const ManagedJunctionPolicySegment> segments,
    bool& changed) noexcept {
    ManagedJunctionRefreshFailure failure{};
    return RefreshManagedJunctionPoliciesReported(network, segments, changed, failure);
}

const char* ManagedJunctionRefreshFailureName(const ManagedJunctionRefreshFailure value) noexcept {
    switch (value) {
    case ManagedJunctionRefreshFailure::None: return "none";
    case ManagedJunctionRefreshFailure::MissingContent: return "approach road content missing";
    case ManagedJunctionRefreshFailure::LaneMissing: return "approach lane missing from road content";
    case ManagedJunctionRefreshFailure::DividerChanged: return "lane divider status changed";
    case ManagedJunctionRefreshFailure::CapabilityChanged: return "lane capabilities changed";
    case ManagedJunctionRefreshFailure::MovementRebuild: return "movement rebuild failed";
    }
    return "unknown";
}

bool RefreshManagedJunctionPoliciesReported(ManagedJunctionNetwork& network,
    const std::span<const ManagedJunctionPolicySegment> segments,
    bool& changed, ManagedJunctionRefreshFailure& failure,
    ManagedJunctionId* failedJunction) noexcept {
    changed = false;
    failure = ManagedJunctionRefreshFailure::None;
    try {
        for (auto& junction : network.junctions) {
            if (junction.runtimeUnavailable) continue;
            const auto fail = [&](const ManagedJunctionRefreshFailure reason) {
                failure = reason;
                if (failedJunction) *failedJunction = junction.id;
                return false;
            };
            bool junctionChanged{};
            for (auto& approach : junction.approaches) {
                const auto segment = std::find_if(segments.begin(),
                    segments.end(), [&](const auto& value) {
                        return value.id == approach.segmentId;
                    });
                if (segment == segments.end() || !segment->content)
                    return fail(ManagedJunctionRefreshFailure::MissingContent);
                for (auto& port : approach.ports) {
                    const auto lane = std::find_if(
                        segment->content->lanes.begin(),
                        segment->content->lanes.end(), [&](const auto& value) {
                            return value.definitionLaneIndex ==
                                port.definitionLaneIndex;
                        });
                    if (lane == segment->content->lanes.end())
                        return fail(ManagedJunctionRefreshFailure::LaneMissing);
                    if (HasFeature(lane->features, ManagedLaneFeature::Divider))
                        return fail(ManagedJunctionRefreshFailure::DividerChanged);
                    if (LaneCapabilities(*lane) != port.capabilities)
                        return fail(ManagedJunctionRefreshFailure::CapabilityChanged);
                    const auto travel = TravelAtSide(lane->direction,
                        approach.segmentSide);
                    if (port.travel == travel &&
                        port.laneDirection == lane->direction &&
                        port.laneFeatures == lane->features &&
                        port.supports == lane->supports &&
                        port.allowedLongitudinal == lane->allowedLongitudinal &&
                        port.crossing == lane->crossing &&
                        port.allowedCrossing == lane->allowedCrossing) continue;
                    port.travel = travel;
                    port.laneDirection = lane->direction;
                    port.laneFeatures = lane->features;
                    port.supports = lane->supports;
                    port.allowedLongitudinal = lane->allowedLongitudinal;
                    port.crossing = lane->crossing;
                    port.allowedCrossing = lane->allowedCrossing;
                    junctionChanged = true;
                }
                for (auto& divider : approach.dividers) {
                    const auto lane = std::find_if(
                        segment->content->lanes.begin(),
                        segment->content->lanes.end(), [&](const auto& value) {
                            return value.definitionLaneIndex ==
                                divider.definitionLaneIndex;
                        });
                    if (lane == segment->content->lanes.end())
                        return fail(ManagedJunctionRefreshFailure::LaneMissing);
                    if (!HasFeature(lane->features, ManagedLaneFeature::Divider))
                        return fail(ManagedJunctionRefreshFailure::DividerChanged);
                    if (divider.laneFeatures == lane->features &&
                        divider.crossing == lane->crossing &&
                        divider.allowedCrossing == lane->allowedCrossing) continue;
                    divider.laneFeatures = lane->features;
                    divider.crossing = lane->crossing;
                    divider.allowedCrossing = lane->allowedCrossing;
                    junctionChanged = true;
                }
            }
            if (!junctionChanged) continue;
            if (IsManagedTurnaroundJunction(junction)) {
                // P10 (OD-8): no physical set; keep the U-turns the new travel
                // still admits (the derived set is applied after the refresh).
                SanitizeMovements(junction);
                ComputeTerminals(junction);
            } else if (!BuildManagedJunctionMovements(junction))
                return fail(ManagedJunctionRefreshFailure::MovementRebuild);
            ++junction.revision;
            changed = true;
        }
        if (changed) ++network.revision;
        return true;
    } catch (...) {
        changed = false;
        failure = ManagedJunctionRefreshFailure::MovementRebuild;
        return false;
    }
}

bool BuildManagedEndpointApproach(const ManagedEndpointAttachment& attachment,
    const ManagedJunctionApproachId id,
    ManagedJunctionApproach& output) {
    return BuildManagedEndpointApproachReason(attachment, id, output) == nullptr;
}

const char* BuildManagedEndpointApproachReason(const ManagedEndpointAttachment& attachment,
    const ManagedJunctionApproachId id,
    ManagedJunctionApproach& output) {
    if (!attachment.segmentId || attachment.side == ManagedEndpointSide::External)
        return "attachment has no segment or an external side";
    output.id = id;
    output.segmentId = attachment.segmentId;
    output.segmentSide = attachment.side;
    output.kind = ManagedJunctionApproachKind::SegmentEnd;
    output.definitionIdentity = attachment.definitionIdentity;
    const auto usable = [](const auto& port) {
        return !HasFeature(port.laneFeatures, ManagedLaneFeature::Divider) &&
            port.capabilities != ManagedLaneCapability::None;
    };
    const auto reference = std::find_if(attachment.ports.begin(),
        attachment.ports.end(), usable);
    output.physicalOrigin = attachment.hasExplicitOrigin ?
        attachment.approachOrigin :
        (reference == attachment.ports.end() ? attachment.inwardGuide :
            reference->worldPosition);
    if (reference == attachment.ports.end()) return "arm has no traversable non-divider port";
    // The guide is the lane's adjacent sample; it coincides with the end at a
    // native merge seam or on a very short piece. Use the first port whose
    // guide is more than 1 cm away, then the attachment's own approach frame.
    const auto direction = [](const ManagedFloat3& from, const ManagedFloat3& to) {
        const auto delta = Subtract(to, from);
        const float length = std::sqrt(LengthSquared(delta));
        return Finite(from) && Finite(to) && std::isfinite(length) && length > 0.01f ?
            ManagedFloat3{delta.x/length, delta.y/length, delta.z/length} : ManagedFloat3{};
    };
    output.outwardTangent = direction(reference->worldPosition, reference->guidePoint);
    for (auto port = attachment.ports.begin(); port != attachment.ports.end() &&
        LengthSquared(output.outwardTangent) < 0.5f; ++port)
        if (usable(*port)) output.outwardTangent = direction(port->worldPosition, port->guidePoint);
    if (LengthSquared(output.outwardTangent) < 0.5f)
        output.outwardTangent = direction(attachment.approachOrigin, attachment.inwardGuide);
    if (LengthSquared(output.outwardTangent) < 0.5f)
        return "arm has no usable outward tangent (end samples coincide)";
    for (const auto& source : attachment.ports) {
        if (HasFeature(source.laneFeatures, ManagedLaneFeature::Divider)) {
            output.dividers.push_back({source.laneId,
                source.definitionLaneIndex, source.worldPosition,
                source.guidePoint, source.widthMeters,
                source.laneFeatures, source.crossing,
                source.allowedCrossing});
            continue;
        }
        if (!source.laneId || source.definitionLaneIndex == NoLaneIndex ||
            source.widthMeters <= 0.0f ||
            source.capabilities == ManagedLaneCapability::None) continue;
        ManagedJunctionPort port;
        port.laneId = source.laneId;
        port.definitionLaneIndex = source.definitionLaneIndex;
        port.worldPosition = source.worldPosition;
        port.outwardGuide = source.guidePoint;
        port.widthMeters = source.widthMeters;
        port.kind = source.kind;
        port.travel = source.travel;
        port.laneDirection = source.laneDirection;
        port.laneFeatures = source.laneFeatures;
        port.capabilities = source.capabilities;
        port.supports = source.supports;
        port.allowedLongitudinal = source.allowedLongitudinal;
        port.crossing = source.crossing;
        port.allowedCrossing = source.allowedCrossing;
        // A non-finite lane end is skipped alone; its neighbours stay usable.
        if (!Finite(port.worldPosition) || !Finite(port.outwardGuide) ||
            !std::isfinite(port.widthMeters) ||
            std::any_of(output.ports.begin(), output.ports.end(), [&](const auto& p) {
                return p.definitionLaneIndex == port.definitionLaneIndex;
            })) continue;
        output.ports.push_back(std::move(port));
    }
    return output.ports.empty() ? "arm has no valid lane port" : nullptr;
}

// ---------------------------------------------------------------------------
// Graph-integrity helpers.
// ---------------------------------------------------------------------------
namespace {
const ManagedJunctionPolicySegment* FindSegment(std::span<const ManagedJunctionPolicySegment> segments,
    const WorldSegmentId id) noexcept {
    for (const auto& s:segments) if (s.id==id && s.content) return &s;
    return nullptr;
}
// First centreline point more than 1 cm from line[from], walking by step.
std::optional<ManagedFloat3> InwardPoint(const std::vector<ManagedFloat3>& line,
    const ManagedFloat3& origin, std::size_t from, const int step) {
    if (line.empty() || from>=line.size() || !Finite(origin)) return {};
    for (auto i=static_cast<std::ptrdiff_t>(from)+step;
         i>=0 && i<static_cast<std::ptrdiff_t>(line.size()); i+=step)
        if (Finite(line[static_cast<std::size_t>(i)]) && Distance(origin,line[static_cast<std::size_t>(i)])>0.01f)
            return line[static_cast<std::size_t>(i)];
    return {};
}
ManagedLaneCapability ContentCapabilities(const ManagedLane& lane) {
    if (lane.capabilityBits) return static_cast<ManagedLaneCapability>(lane.capabilityBits);
    ManagedEndpointPort temporary;
    temporary.laneFeatures=lane.features;
    temporary.supports=lane.supports;
    return DeriveManagedLaneCapabilities(temporary);
}
bool LacksVehiclePair(const ManagedJunction& junction) {
    if (IsManagedPedestrianSideJunction(junction)) return false;
    std::size_t approaches{};
    for (const auto& a:junction.approaches)
        if (std::any_of(a.ports.begin(),a.ports.end(),[](const auto& p){
            return HasCapability(p.capabilities,ManagedLaneCapability::RoadVehicles);})) ++approaches;
    return approaches>=2 && std::none_of(junction.movements.begin(),junction.movements.end(),[](const auto& m){
        return HasCapability(m.capabilities,ManagedLaneCapability::RoadVehicles);});
}
}  // namespace

void ResetManagedJunctionControls(ManagedJunction& junction) noexcept {
    const auto revision=junction.controls.revision;
    junction.controls.incoming.clear();
    junction.controls.phases.clear();
    junction.controls.signalsEnabled=false;
    junction.controls.revision=revision==std::numeric_limits<std::uint64_t>::max() ? revision:revision+1;
}

bool BuildManagedJunctionDegradedMovements(ManagedJunction& junction) noexcept try {
    auto next=junction;
    next.runtimeUnavailable=false;
    // Ports and dividers are validated one by one; an arm left without a
    // port becomes a recorded dead end instead of failing the junction.
    for (auto& approach:next.approaches) {
        std::set<std::uint32_t> lanes;
        std::erase_if(approach.ports,[&](ManagedJunctionPort& port) {
            if (port.boundary && (!std::isfinite(port.boundary->sampleStation) || port.boundary->sampleStation<0 ||
                !Finite(port.boundary->position) || !Finite(port.boundary->outwardTangent) ||
                LengthSquared(port.boundary->outwardTangent)<=0.5f)) port.boundary.reset();
            return !port.laneId || port.definitionLaneIndex==NoLaneIndex || !Finite(port.worldPosition) ||
                !Finite(port.outwardGuide) || !std::isfinite(port.widthMeters) || port.widthMeters<=0 ||
                !Any(port.capabilities) || !lanes.insert(port.definitionLaneIndex).second;
        });
        std::set<std::uint32_t> dividers;
        std::erase_if(approach.dividers,[&](ManagedJunctionDivider& divider) {
            if (divider.boundary && (!Finite(divider.boundary->position) || !Finite(divider.boundary->outwardTangent) ||
                LengthSquared(divider.boundary->outwardTangent)<=0.5f || !std::isfinite(divider.boundary->sampleStation) ||
                divider.boundary->sampleStation<0)) divider.boundary.reset();
            return !divider.laneId || divider.definitionLaneIndex==NoLaneIndex || lanes.contains(divider.definitionLaneIndex) ||
                !Finite(divider.worldPosition) || !Finite(divider.outwardGuide) || !std::isfinite(divider.widthMeters) ||
                divider.widthMeters<=0 || !HasFeature(divider.laneFeatures,ManagedLaneFeature::Divider) ||
                !dividers.insert(divider.definitionLaneIndex).second;
        });
        if (!approach.ports.empty() && !Finite(approach.physicalOrigin))
            approach.physicalOrigin=approach.ports.front().worldPosition;
        if (!approach.ports.empty() && (!Finite(approach.outwardTangent) || LengthSquared(approach.outwardTangent)<=1.0e-8f)) {
            for (const auto& port:approach.ports) {
                const auto direction=Normalize(Subtract(port.outwardGuide,port.worldPosition));
                if (LengthSquared(direction)>0.5f) { approach.outwardTangent=direction; break; }
            }
        }
    }
    std::set<ManagedJunctionApproachId> approachIds;
    std::erase_if(next.approaches,[&](const ManagedJunctionApproach& approach) {
        const char* reason=nullptr;
        if (!approach.id || !approach.segmentId || !approachIds.insert(approach.id).second)
            reason="arm identity invalid";
        else if (approach.ports.empty()) reason="arm has no valid lane port";
        else if (!Finite(approach.outwardTangent) || LengthSquared(approach.outwardTangent)<=1.0e-8f)
            reason="arm has no usable outward tangent (end samples coincide)";
        if (!reason) return false;
        if (approach.segmentId && std::none_of(next.rejectedArms.begin(),next.rejectedArms.end(),[&](const auto& r){
            return r.segmentId==approach.segmentId && r.side==approach.segmentSide;}))
            next.rejectedArms.push_back({approach.segmentId,approach.segmentSide,reason});
        return true;
    });
    if (next.approaches.size()<2) return false;
    // A degraded junction carries no signal or priority control.
    ResetManagedJunctionControls(next);
    std::erase_if(next.bindings,[&](const auto& binding) {
        const auto resolved=[&](const ManagedJunctionLaneRef& lane) {
            return std::any_of(next.approaches.begin(),next.approaches.end(),
                [&](const auto& approach){return Matches(approach,lane);});
        };
        return !resolved(binding.first) || !resolved(binding.second) ||
            (binding.first.segmentId==binding.second.segmentId && binding.first.side==binding.second.side);
    });
    const auto straightCosine=CosineLimit(bcc::Key::ROAD_JUNCTION_STRAIGHT_ANGLE);
    if (!straightCosine) return false;
    auto attempt=next;
    if (BuildManagedJunctionMovements(attempt) && !LacksVehiclePair(attempt)) {
        attempt.runtimeDegraded=true;
        junction=std::move(attempt);
        return true;
    }
    using Key=std::tuple<ManagedJunctionApproachId,std::uint32_t,ManagedJunctionApproachId,std::uint32_t>;
    std::map<Key,ManagedJunctionMovementId> previous;
    ManagedJunctionMovementId nextId=std::max<ManagedJunctionMovementId>({next.nextMovementId,attempt.nextMovementId,1});
    for (const auto* source:{&junction.movements,&attempt.movements})
        for (const auto& m:*source) if (m.id) {
            previous.emplace(Key{m.from.approachId,m.from.definitionLaneIndex,m.to.approachId,m.to.definitionLaneIndex},m.id);
            if (m.id==std::numeric_limits<ManagedJunctionMovementId>::max()) return false;
            nextId=std::max(nextId,m.id+1);
        }
    // Keep the pedestrian and crossing movements the regular derivation made.
    SanitizeMovements(attempt);
    next.movements.clear();
    for (const auto& m:attempt.movements)
        if (!Any(Intersection(m.capabilities,kTrafficCapabilities)) && FindPort(next,m.from) && FindPort(next,m.to))
            next.movements.push_back(m);
    std::set<Key> emitted;
    for (const auto& m:next.movements)
        emitted.insert(Key{m.from.approachId,m.from.definitionLaneIndex,m.to.approachId,m.to.definitionLaneIndex});
    const auto emit=[&](const ManagedJunctionApproach& source,const ManagedJunctionPort& from,
        const ManagedJunctionApproach& destination,const ManagedJunctionPort& to,const ManagedLaneCapability permitted) {
        const Key key{source.id,from.definitionLaneIndex,destination.id,to.definitionLaneIndex};
        if (!emitted.insert(key).second) return;
        ManagedJunctionMovement movement;
        const auto found=previous.find(key);
        if (found!=previous.end()) movement.id=found->second;
        else {
            if (nextId==std::numeric_limits<ManagedJunctionMovementId>::max()) throw std::overflow_error("movement ids");
            movement.id=nextId++;
        }
        movement.from={source.id,from.definitionLaneIndex};
        movement.to={destination.id,to.definitionLaneIndex};
        movement.movement=Classify(source,destination,permitted,*straightCosine);
        movement.capabilities=permitted;
        movement.supportedCategories=IntersectCategories(from.supports,to.supports);
        movement.allowedCategories=IntersectCategories(from.allowedLongitudinal,to.allowedLongitudinal);
        movement.centerline=BuildManagedJunctionCurve(from,to);
        next.movements.push_back(std::move(movement));
    };
    // Vehicles: every arriving lane to the nearest compatible departing lane of
    // every other arm. Without any directed pair, the nearest physical pair.
    for (const bool directed:{true,false}) {
        if (!directed && std::any_of(next.movements.begin(),next.movements.end(),[](const auto& m){
            return Any(Intersection(m.capabilities,kTrafficCapabilities));})) break;
        for (const auto& source:next.approaches) for (const auto& destination:next.approaches) {
            if (source.id==destination.id) continue;
            for (const auto& from:source.ports) {
                if (!TrafficPort(from) || (directed && !Arriving(from))) continue;
                const ManagedJunctionPort* best{};float bestDistance{};ManagedLaneCapability bestCaps{};
                for (const auto& to:destination.ports) {
                    if (!TrafficPort(to) || (directed && !Departing(to))) continue;
                    const auto permitted=PermittedMovement(next,from,to);
                    if (!Any(Intersection(permitted,kTrafficCapabilities))) continue;
                    const float d=Distance(from.worldPosition,to.worldPosition);
                    if (!best || d<bestDistance) {best=&to;bestDistance=d;bestCaps=permitted;}
                }
                if (best) emit(source,from,destination,*best,bestCaps);
            }
        }
    }
    // Pedestrians, only when the regular derivation produced none.
    if (std::none_of(next.movements.begin(),next.movements.end(),[](const auto& m){
        return HasCapability(m.capabilities,ManagedLaneCapability::Pedestrians);}))
        for (const auto& source:next.approaches) for (const auto& destination:next.approaches) {
            if (source.id==destination.id) continue;
            for (const auto& from:source.ports) {
                if (!HasCapability(from.capabilities,ManagedLaneCapability::Pedestrians)) continue;
                const ManagedJunctionPort* best{};float bestDistance{};
                for (const auto& to:destination.ports) {
                    if (!HasCapability(PermittedMovement(next,from,to),ManagedLaneCapability::Pedestrians)) continue;
                    const float d=Distance(from.worldPosition,to.worldPosition);
                    if (!best || d<bestDistance) {best=&to;bestDistance=d;}
                }
                if (best) emit(source,from,destination,*best,ManagedLaneCapability::Pedestrians);
            }
        }
    SanitizeMovements(next);
    ComputeTerminals(next);
    next.nextMovementId=nextId;
    next.runtimeDegraded=true;
    if (next.movements.empty() || !ValidateManagedJunction(next)) return false;
    junction=std::move(next);
    return true;
} catch (...) { return false; }

std::size_t RepairManagedEndpointGuides(ManagedEndpointContent& endpoint,
    const std::span<const ManagedJunctionPolicySegment> segments) noexcept try {
    std::size_t repaired{};
    for (auto& attachment:endpoint.attachments) {
        if (attachment.side!=ManagedEndpointSide::A && attachment.side!=ManagedEndpointSide::B) continue;
        const auto* segment=FindSegment(segments,attachment.segmentId);
        if (!segment) continue;
        const bool a=attachment.side==ManagedEndpointSide::A;
        const int step=a ? 1:-1;
        for (auto& port:attachment.ports) {
            if (Finite(port.worldPosition) && Finite(port.guidePoint) &&
                Distance(port.worldPosition,port.guidePoint)>0.01f) continue;
            const auto lane=std::find_if(segment->content->lanes.begin(),segment->content->lanes.end(),
                [&](const auto& l){return l.definitionLaneIndex==port.definitionLaneIndex;});
            if (lane==segment->content->lanes.end() || lane->centerline.size()<2) continue;
            const std::size_t end=a ? 0:lane->centerline.size()-1;
            const auto origin=Finite(port.worldPosition) ? port.worldPosition:lane->centerline[end];
            if (const auto guide=InwardPoint(lane->centerline,origin,end,step)) {
                port.guidePoint=*guide;++repaired;
            }
        }
        const auto& line=segment->content->centerline;
        if (line.size()>=2 && (!Finite(attachment.inwardGuide) || !Finite(attachment.approachOrigin) ||
            Distance(attachment.approachOrigin,attachment.inwardGuide)<=0.01f)) {
            const std::size_t end=a ? 0:line.size()-1;
            const auto origin=Finite(attachment.approachOrigin) ? attachment.approachOrigin:line[end];
            if (const auto guide=InwardPoint(line,origin,end,step)) {
                attachment.inwardGuide=*guide;++repaired;
            }
        }
    }
    return repaired;
} catch (...) { return 0; }

namespace {
// Ports, dividers and outward tangent of one arm derived from current content:
// every lane at its end sample (side A: 0, side B: last), or at `interior`
// for an interior station; guides walk inward (A/After: +1, B/Before: -1).
// Markings are kept from `previous` by lane index. False when no port or no
// usable tangent results.
bool ContentArmProfile(const ManagedSegmentContent& content, const ManagedEndpointSide side,
    const std::optional<std::size_t> interior, const std::vector<ManagedJunctionPort>& previous,
    std::vector<ManagedJunctionPort>& ports, std::vector<ManagedJunctionDivider>& dividers,
    ManagedFloat3& tangent) {
    const bool forward=side==ManagedEndpointSide::A;
    ports.clear();dividers.clear();tangent={};
    for (const auto& lane:content.lanes) {
        if (lane.centerline.size()<2) continue;
        const std::size_t sample=interior ? *interior :
            (forward ? 0:lane.centerline.size()-1);
        if (sample>=lane.centerline.size() || !Finite(lane.centerline[sample])) continue;
        const auto guide=InwardPoint(lane.centerline,lane.centerline[sample],sample,forward ? 1:-1);
        if (!guide) continue;
        if (HasFeature(lane.features,ManagedLaneFeature::Divider)) {
            dividers.push_back({lane.id,lane.definitionLaneIndex,lane.centerline[sample],*guide,
                lane.widthMeters,lane.features,lane.crossing,lane.allowedCrossing});
            continue;
        }
        const auto capabilities=ContentCapabilities(lane);
        if (!Any(capabilities) || !lane.id || lane.widthMeters<=0) continue;
        ManagedJunctionPort port;
        port.laneId=lane.id;
        port.definitionLaneIndex=lane.definitionLaneIndex;
        port.worldPosition=lane.centerline[sample];
        port.outwardGuide=*guide;
        port.widthMeters=lane.widthMeters;
        port.kind=content.definitionIdentity.manager==4 ||
            (HasCapability(capabilities,ManagedLaneCapability::Pedestrians) &&
             !HasCapability(capabilities,ManagedLaneCapability::RoadVehicles)) ?
            ManagedEndpointPortKind::FootpathLane:ManagedEndpointPortKind::RoadLane;
        port.travel=TravelAtSide(lane.direction,side);
        port.laneDirection=lane.direction;
        port.laneFeatures=lane.features;
        port.capabilities=capabilities;
        port.supports=lane.supports;
        port.allowedLongitudinal=lane.allowedLongitudinal;
        port.crossing=lane.crossing;
        port.allowedCrossing=lane.allowedCrossing;
        const auto old=std::find_if(previous.begin(),previous.end(),
            [&](const auto& p){return p.definitionLaneIndex==port.definitionLaneIndex;});
        if (old!=previous.end()) port.roadmarking=old->roadmarking;
        ports.push_back(std::move(port));
    }
    if (ports.empty()) return false;
    for (const auto& port:ports) {
        tangent=Normalize(Subtract(port.outwardGuide,port.worldPosition));
        if (LengthSquared(tangent)>0.5f) break;
    }
    return LengthSquared(tangent)>0.5f;
}

bool InteriorKind(const ManagedJunctionApproachKind kind) noexcept {
    return kind==ManagedJunctionApproachKind::InteriorBefore || kind==ManagedJunctionApproachKind::InteriorAfter;
}

constexpr float kInteriorAnchorMeters=0.01f;      // XZ match of a native sample
constexpr float kInteriorOriginMeters=0.05f;      // legacy anchor derivation

// TOOL_SNAP_SPLIT_HEIGHT_TOLERANCE: |dY| below this matches a native sample (a missing key matches nothing).
bool AnchorMatches(const ManagedFloat3& sample, const ManagedFloat3& anchor) noexcept {
    const auto heightTolerance=Const(bcc::Key::TOOL_SNAP_SPLIT_HEIGHT_TOLERANCE);
    return heightTolerance && Finite(sample) && Finite(anchor) &&
        std::hypot(sample.x-anchor.x,sample.z-anchor.z)<=kInteriorAnchorMeters &&
        std::abs(sample.y-anchor.y)<*heightTolerance;
}

// A7: a loaded or legacy interior arm without an anchor takes the host sample
// at its station when the first lane's sample there is its physical origin.
bool DeriveInteriorAnchor(const ManagedSegmentContent& content, ManagedJunctionApproach& approach) noexcept {
    const auto m=static_cast<std::size_t>(approach.sampleInterval);
    if (!InteriorKind(approach.kind) || approach.intervalFraction!=0.0f ||
        approach.sampleInterval==NoNativeSampleIndex || m==0 || m+1>=content.centerline.size() ||
        content.lanes.empty() || m>=content.lanes.front().centerline.size()) return false;
    const auto& origin=content.lanes.front().centerline[m];
    if (!Finite(origin) || !Finite(approach.physicalOrigin) || !Finite(content.centerline[m]) ||
        std::hypot(origin.x-approach.physicalOrigin.x,origin.z-approach.physicalOrigin.z)>kInteriorOriginMeters)
        return false;
    approach.interiorAnchor=content.centerline[m];
    approach.hasInteriorAnchor=true;
    return true;
}

// Rewrites an interior arm through the A3 builder on `segment` at sample m,
// keeping its id, kind, markings and branch-facing identity fields.
bool RewriteInteriorArm(const ManagedSegmentContent& content, const WorldSegmentId segment,
    const std::uint32_t m, ManagedJunctionApproach& approach) {
    ManagedJunctionApproach rebuilt;
    if (!BuildManagedInteriorApproach(content,segment,approach.kind,m,approach.id,rebuilt)) return false;
    for (auto& port:rebuilt.ports) {
        const auto old=std::find_if(approach.ports.begin(),approach.ports.end(),
            [&](const auto& p){return p.definitionLaneIndex==port.definitionLaneIndex;});
        if (old!=approach.ports.end()) port.roadmarking=old->roadmarking;
    }
    rebuilt.attachedSourceLaneIndex=approach.attachedSourceLaneIndex;
    rebuilt.laneMerge=approach.laneMerge;
    approach=std::move(rebuilt);
    return true;
}

// Item 7: after a host lane-set change the lane a lane-merge Branch consumed
// may no longer be a vehicle lane of the host arm. Re-resolve it to the
// outermost vehicle lane on the ramp side travelling in the ramp's direction,
// else the outermost vehicle lane on that side (a wrong-way ramp then keeps
// its unreachable / dead-lane markings). laneMerge itself is never cleared.
void ResolveLaneMergeSources(ManagedJunction& junction) {
    const auto* host=ManagedJunctionReceivingRoad(junction);
    if (!host) return;
    const auto hostOut=Normalize(ManagedFloat3{host->outwardTangent.x,0,host->outwardTangent.z});
    if (LengthSquared(hostOut)<0.5f) return;
    // TOOL_SNAP_BRANCH_SIDE_THRESHOLD: a lateral offset below it counts as central (a missing key re-resolves nothing).
    const auto centralOffset=Const(bcc::Key::TOOL_SNAP_BRANCH_SIDE_THRESHOLD);
    if (!centralOffset) return;
    const auto centre=ManagedJunctionApproachCentre(*host);
    const auto sideOf=[&](const ManagedFloat3& point) {
        const auto offset=Subtract(point,centre);
        return hostOut.x*offset.z-hostOut.z*offset.x;
    };
    for (auto& branch:junction.approaches) {
        if (branch.kind!=ManagedJunctionApproachKind::Branch || !branch.laneMerge) continue;
        if (std::any_of(host->ports.begin(),host->ports.end(),[&](const auto& p){
                return p.definitionLaneIndex==branch.attachedSourceLaneIndex && TrafficPort(p);})) continue;
        float side=Finite(branch.physicalOrigin) ? sideOf(branch.physicalOrigin) : 0.0f;
        if (std::abs(side)<*centralOffset)
            for (const auto& q:branch.ports)
                if (TrafficPort(q) && Finite(q.outwardGuide) && std::abs(sideOf(q.outwardGuide))>std::abs(side))
                    side=sideOf(q.outwardGuide);
        if (std::abs(side)<*centralOffset) continue;
        const float sign=side>0 ? 1.0f:-1.0f;
        // Ramp travel: an Exit port carries traffic along +b.out, an Enter
        // port along -b.out (a two-way ramp lane matches either way).
        const auto branchOut=Normalize(ManagedFloat3{branch.outwardTangent.x,0,branch.outwardTangent.z});
        bool rampAlong{},rampAgainst{};
        for (const auto& q:branch.ports) {
            if (!TrafficPort(q)) continue;
            rampAlong|=HasTravel(q.travel,ManagedEndpointTravel::Exit);
            rampAgainst|=HasTravel(q.travel,ManagedEndpointTravel::Enter);
        }
        const auto sameDirection=[&](const ManagedJunctionPort& p) {
            const float dot=hostOut.x*branchOut.x+hostOut.z*branchOut.z;
            // Host port travel along +host.out (Exit) or -host.out (Enter).
            const bool hostAlong=HasTravel(p.travel,ManagedEndpointTravel::Exit);
            const bool hostAgainst=HasTravel(p.travel,ManagedEndpointTravel::Enter);
            return (hostAlong && ((rampAlong && dot>0) || (rampAgainst && dot<0))) ||
                (hostAgainst && ((rampAlong && dot<0) || (rampAgainst && dot>0)));
        };
        const ManagedJunctionPort* best{};
        const ManagedJunctionPort* fallback{};
        for (const auto& p:host->ports) {
            if (!TrafficPort(p) || !Finite(p.worldPosition) || sideOf(p.worldPosition)*sign<=0) continue;
            const float outer=sideOf(p.worldPosition)*sign;
            if (!fallback || outer>sideOf(fallback->worldPosition)*sign) fallback=&p;
            if (sameDirection(p) && (!best || outer>sideOf(best->worldPosition)*sign)) best=&p;
        }
        if (const auto* chosen=best ? best:fallback) branch.attachedSourceLaneIndex=chosen->definitionLaneIndex;
    }
}
}  // namespace

bool BuildManagedInteriorApproach(const ManagedSegmentContent& content, const WorldSegmentId segment,
    const ManagedJunctionApproachKind kind, const std::uint32_t managedSample,
    const ManagedJunctionApproachId id, ManagedJunctionApproach& out) {
    if (!InteriorKind(kind) || !segment || content.lanes.empty()) return false;
    const auto& c=content.centerline;
    const auto m=static_cast<std::size_t>(managedSample);
    if (managedSample==NoNativeSampleIndex || m==0 || m+1>=c.size() || m>=content.nativeSampleIndices.size() ||
        content.nativeSampleIndices[m]==NoNativeSampleIndex || !Finite(c[m])) return false;
    const auto& reference=content.lanes.front().centerline;
    if (m>=reference.size() || !Finite(reference[m])) return false;
    ManagedJunctionApproach approach;
    approach.id=id;
    approach.segmentId=segment;
    approach.kind=kind;
    approach.segmentSide=kind==ManagedJunctionApproachKind::InteriorBefore ?
        ManagedEndpointSide::B:ManagedEndpointSide::A;
    approach.definitionIdentity=content.definitionIdentity;
    approach.sampleInterval=managedSample;
    approach.intervalFraction=0;
    approach.physicalOrigin=reference[m];
    approach.interiorAnchor=c[m];
    approach.hasInteriorAnchor=true;
    if (!ContentArmProfile(content,approach.segmentSide,m,{},approach.ports,approach.dividers,
        approach.outwardTangent)) return false;
    out=std::move(approach);
    return true;
}

bool ValidManagedInteriorAnchor(const ManagedSegmentContent& content,
    const ManagedJunctionApproach& approach) noexcept {
    const auto m=static_cast<std::size_t>(approach.sampleInterval);
    return InteriorKind(approach.kind) && approach.intervalFraction==0.0f &&
        approach.sampleInterval!=NoNativeSampleIndex && m>0 && m+1<content.centerline.size() &&
        m<content.nativeSampleIndices.size() && content.nativeSampleIndices[m]!=NoNativeSampleIndex &&
        approach.hasInteriorAnchor && AnchorMatches(content.centerline[m],approach.interiorAnchor);
}

bool RebuildManagedJunctionFromContent(ManagedJunction& junction,
    const std::span<const ManagedJunctionPolicySegment> segments) noexcept try {
    auto next=junction;
    for (auto& approach:next.approaches) {
        const auto* segment=FindSegment(segments,approach.segmentId);
        if (!segment || segment->content->lanes.empty() ||
            (approach.segmentSide!=ManagedEndpointSide::A && approach.segmentSide!=ManagedEndpointSide::B)) return false;
        const auto& content=*segment->content;
        if (InteriorKind(approach.kind)) {
            // A7: the anchor must still name this station; a loaded arm
            // derives it. Rebuilding through A3 refreshes physicalOrigin and
            // the tangent (Y-only terrain change).
            if (approach.hasInteriorAnchor ? !ValidManagedInteriorAnchor(content,approach) :
                !DeriveInteriorAnchor(content,approach)) return false;
            if (!RewriteInteriorArm(content,approach.segmentId,approach.sampleInterval,approach)) return false;
            continue;
        }
        const bool placeholder=approach.ports.empty();
        std::vector<ManagedJunctionPort> ports;
        std::vector<ManagedJunctionDivider> dividers;
        ManagedFloat3 tangent{};
        if (!ContentArmProfile(content,approach.segmentSide,std::nullopt,approach.ports,ports,dividers,tangent))
            return false;
        approach.ports=std::move(ports);
        approach.dividers=std::move(dividers);
        approach.outwardTangent=tangent;
        approach.definitionIdentity=content.definitionIdentity;
        if (placeholder || !Finite(approach.physicalOrigin))
            approach.physicalOrigin=approach.ports.front().worldPosition;
    }
    ResolveLaneMergeSources(next);
    next.runtimeUnavailable=false;
    next.runtimeDegraded=false;
    bool controlsChanged{};
    if (!ReconcileManagedJunctionControls(next,controlsChanged)) ResetManagedJunctionControls(next);
    if (IsManagedTurnaroundJunction(next)) {
        // P10 (OD-8): a turnaround's movements are its derived U-turns
        // (ApplyDerivedMovements); no physical or degraded set is built.
        next.movements.clear();
        ComputeTerminals(next);
    } else {
        const auto beforeMovements=next;
        if (!BuildManagedJunctionMovements(next)) {
            next=beforeMovements;
            if (!BuildManagedJunctionDegradedMovements(next)) return false;
        }
    }
    ++next.revision;
    junction=std::move(next);
    return true;
} catch (...) { return false; }

std::size_t DropManagedJunctionApproaches(ManagedJunction& junction,
    const std::span<const WorldSegmentId> missing) noexcept try {
    std::set<ManagedJunctionApproachId> dropped;
    for (const auto& approach:junction.approaches)
        if (std::find(missing.begin(),missing.end(),approach.segmentId)!=missing.end()) dropped.insert(approach.id);
    if (dropped.empty()) return 0;
    std::erase_if(junction.approaches,[&](const auto& a){return dropped.contains(a.id);});
    std::erase_if(junction.movements,[&](const auto& m){
        return dropped.contains(m.from.approachId) || dropped.contains(m.to.approachId);});
    std::erase_if(junction.terminalPorts,[&](const auto& t){return dropped.contains(t.port.approachId);});
    std::erase_if(junction.bindings,[&](const auto& b){
        return std::find(missing.begin(),missing.end(),b.first.segmentId)!=missing.end() ||
            std::find(missing.begin(),missing.end(),b.second.segmentId)!=missing.end();});
    bool controlsChanged{};
    if (!ReconcileManagedJunctionControls(junction,controlsChanged)) ResetManagedJunctionControls(junction);
    // P10 (OD-8): one approach stays available only as a turnaround with U-turns.
    if (junction.approaches.size()<2 && (!IsManagedTurnaroundJunction(junction) || junction.movements.empty() ||
        std::any_of(junction.movements.begin(),junction.movements.end(),[](const auto& m){
            return m.movement!=ManagedEndpointMovement::UTurn;}))) junction.runtimeUnavailable=true;
    return dropped.size();
} catch (...) { junction.runtimeUnavailable=true; return 0; }

bool IsManagedJunctionSegmentInteriorConnected(const ManagedJunctionNetwork& network,
    const WorldSegmentId segment) noexcept {
    if (!segment) return false;
    return std::any_of(network.junctions.begin(),network.junctions.end(),[&](const auto& j){
        return !j.runtimeUnavailable && std::any_of(j.approaches.begin(),j.approaches.end(),[&](const auto& a){
            return InteriorKind(a.kind) && a.segmentId==segment;});});
}

}  // namespace wo_infrastructure::builder::segment_ownership
