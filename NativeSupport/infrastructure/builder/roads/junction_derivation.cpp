// Managed road builder: pure junction derivation, control clusters and ids
// (PLAN.md §3.4.2-§3.4.8, OD-3a, OD-7, OD-13, OD-21, DM-12, AN6;
// P3_CONTRACT.md §7). Owner: P3 worker B; P8a-A (G10: no movement across a bridge
// host's centreline, CentrelineSides / BridgeSides; P8A_CONTRACT.md §2 item 6); P7-A
// (Footpath arms at DeadEnd and Side, DeadEndFootpaths; P7_CONTRACT.md §2 item 5); P10-A
// (OD-8/DM-12 U-turns, G1/G4 link clusters, DirtyClosure (e); P10_CONTRACT.md §2).
//
// One pass per call: a network prepass (P3 cut-back estimate, per-road clamp,
// links, union-find clusters), then each junction on its own. A junction failure
// never touches another junction: every junction is derived inside its own
// try block and reads only the prepass, its decisions and its arm roads.
//
// U-turns (user 2026-10-13 and 2026-10-14: allowed wherever a valid lane back exists, except
// the innermost-lane U-turn at a Through/ThroughPartition seam; a lane is dead only when no
// legal movement exists). Implementation defaults:
// - Innermost = nearest the road centre line: |offset along LateralOf(outward)| from the
//   approach origin, millimetre-quantised, ties in port order.
// - A lane is no U-turn party when the derivation dead-marked it (unused lane-merge ramp
//   lanes); a user-closed lane (userConditions.passable off) is never a U-turn target. The
//   category test uses the lane override's longitudinal access list when it has one; the
//   movement's categories stay the ports' intersection, as for every other kind.
// - A DeadEnd's rank target that cannot carry the U-turn gives way to the innermost
//   departing lane that can. A Degraded junction (physical fallback) gets no U-turns.
// - At a FootpathCrossing every Crossing also conflicts with every U-turn (I12: both use
//   the host carriageway).
//
// JUNCTION_ROUND.md (J1 = B, J3, J4): a Side or Intersection takes the ported road junction
// rule (RoadJunctionMovements): bindings, opposite arms by maximum overlap, turn pairing per
// arm pair, the turn-lane allocation (turn_allocation.*) and the crosswalks. Every movement is
// judged by `Permitted` (the divider and opposing-carriageway rules). The derivation's movement
// list is the only list; the adapter copies it.

#include "builder/roads/junction_derivation.h"

#include "builder/core/builder_constants.h"
#include "builder/roads/surface.h"
#include "builder/roads/turn_allocation.h"

#include <algorithm>
#include <cmath>
#include <compare>
#include <cstddef>
#include <cstring>
#include <iterator>
#include <limits>
#include <numbers>
#include <optional>
#include <span>
#include <tuple>

namespace wo_infrastructure::builder::road_builder::derivation {
namespace {

// ---------------------------------------------------------------- helpers

// Equal-overlap tie of the TransitionOverlap rule (managed_junction.cpp:251).
constexpr float kOverlapTieMeters = 0.05f;
constexpr std::uint64_t kMissingRevision = std::numeric_limits<std::uint64_t>::max();
constexpr float kNoKey = std::numeric_limits<float>::max();
// Lane-merge side test (implementation defaults): a ramp end at least 1 cm off
// the host centreline gives the side; otherwise its outward direction does,
// when its lateral component exceeds kRampSideSine. Lateral lane order ties
// within 1 mm keep profile order.
constexpr float kRampSideMeters = 0.01f;
constexpr float kRampSideSine = 1e-4f;
constexpr float kLaneOrderTolerance = 0.001f;

// The builder constants the derivation reads (config/infrastructure/builder_constants.ini), loaded once per call.
struct Constants final {
    float mouthWidthFactor{};              // ROAD_JUNCTION_MOUTH_WIDTH_FACTOR: cut-back = this x widest x 0.5
    unsigned laneMergeChainMaxHops{};      // ROAD_MERGE_CHAIN_HOST_MAX_HOPS
    float laneMergeChainMaxMeters{};       // ROAD_MERGE_CHAIN_BRANCH_MAX_LENGTH
    float straightCosine{};                // ROAD_JUNCTION_STRAIGHT_ANGLE as a cosine (JUNCTION_ROUND.md C1.2)
    float oppositeCosine{};                // ROAD_JUNCTION_OPPOSITE_ANGLE as a cosine
    float mouthMaxWidthFactor{};           // ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR
};
// An angle constant in degrees as the cosine of that angle, kept a hair inside the limit exactly as
// managed_junction.cpp CosineLimit does (so a direction exactly on the limit still counts as within it).
[[nodiscard]] std::optional<float> CosineOf(const builder_core::constants::Key key) noexcept {
    const auto degrees = builder_core::constants::RequireDouble(key, "junction_derivation");
    if (!degrees) return std::nullopt;
    return static_cast<float>(std::cos(*degrees * std::numbers::pi / 180.0)) - 1.0e-6f;
}
// nullopt: a key is missing (reported by the helper); the caller derives nothing / marks everything dirty.
[[nodiscard]] std::optional<Constants> LoadConstants() noexcept {
    namespace constants = builder_core::constants;
    const auto mouth = constants::RequireFloat(constants::Key::ROAD_JUNCTION_MOUTH_WIDTH_FACTOR, "junction_derivation");
    const auto hops = constants::RequireInt(constants::Key::ROAD_MERGE_CHAIN_HOST_MAX_HOPS, "junction_derivation");
    const auto metres = constants::RequireFloat(constants::Key::ROAD_MERGE_CHAIN_BRANCH_MAX_LENGTH, "junction_derivation");
    const auto straight = CosineOf(constants::Key::ROAD_JUNCTION_STRAIGHT_ANGLE);
    const auto opposite = CosineOf(constants::Key::ROAD_JUNCTION_OPPOSITE_ANGLE);
    const auto mouthMax = constants::RequireFloat(constants::Key::ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR, "junction_derivation");
    if (!mouth || !hops || !metres || !straight || !opposite || !mouthMax || *hops < 0) return std::nullopt;
    return Constants{*mouth, static_cast<unsigned>(*hops), *metres, *straight, *opposite, *mouthMax};
}

[[nodiscard]] bool IsTraffic(const LaneKind kind) noexcept {
    return kind == LaneKind::Vehicle || kind == LaneKind::Other;
}
[[nodiscard]] bool CanArrive(const LaneTravel travel) noexcept {
    return travel == LaneTravel::Arriving || travel == LaneTravel::Both;
}
[[nodiscard]] bool CanDepart(const LaneTravel travel) noexcept {
    return travel == LaneTravel::Departing || travel == LaneTravel::Both;
}
[[nodiscard]] bool UsesCutback(const JunctionClass c) noexcept {
    return c == JunctionClass::Side || c == JunctionClass::Intersection || c == JunctionClass::FootpathCrossing;
}
[[nodiscard]] bool IsThroughClass(const JunctionClass c) noexcept {
    return c == JunctionClass::Through || c == JunctionClass::ThroughPartition;
}

[[nodiscard]] float PlanDot(const Vec3 a, const Vec3 b) noexcept { return a.x * b.x + a.z * b.z; }
[[nodiscard]] float Distance3(const Vec3 a, const Vec3 b) noexcept {
    const Vec3 d = b - a;
    return std::sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
}
[[nodiscard]] float KeyOrMax(const float value) noexcept { return std::isfinite(value) ? value : kNoKey; }

[[nodiscard]] std::vector<CategoryId> SortedUnique(std::vector<CategoryId> values) {
    std::sort(values.begin(), values.end());
    values.erase(std::unique(values.begin(), values.end()), values.end());
    return values;
}
// Both inputs sorted and unique.
[[nodiscard]] std::vector<CategoryId> Intersect(const std::vector<CategoryId>& a, const std::vector<CategoryId>& b) {
    std::vector<CategoryId> result;
    std::set_intersection(a.begin(), a.end(), b.begin(), b.end(), std::back_inserter(result));
    return result;
}
[[nodiscard]] bool Shares(const std::vector<CategoryId>& a, const std::vector<CategoryId>& b) noexcept {
    auto i = a.begin();
    auto j = b.begin();
    while (i != a.end() && j != b.end()) {
        if (*i == *j) return true;
        if (*i < *j) ++i; else ++j;
    }
    return false;
}

// ---- JUNCTION_ROUND.md C1.3 helpers

[[nodiscard]] CategoryId NamedCategory(const std::wstring_view name) noexcept { return turn_allocation::NamedCategory(name); }

struct CategoryIds final {
    CategoryId all{}, roadVehicles{}, vehicles{}, pedestrian{}, pedestrians{}, trams{}, trolleybuses{};
};
[[nodiscard]] const CategoryIds& Ids() noexcept {
    static const CategoryIds ids{NamedCategory(L"ALL"), NamedCategory(L"ROAD_VEHICLES"), NamedCategory(L"VEHICLES"),
        NamedCategory(L"PEDESTRIAN"), NamedCategory(L"PEDESTRIANS"), NamedCategory(L"TRAMS"),
        NamedCategory(L"TROLLEYBUSES")};
    return ids;
}

constexpr std::uint8_t kRoadBit = static_cast<std::uint8_t>(Capability::Road);
constexpr std::uint8_t kPedestrianBit = static_cast<std::uint8_t>(Capability::Pedestrian);
constexpr std::uint8_t kTramBit = static_cast<std::uint8_t>(Capability::Tram);
constexpr std::uint8_t kTrolleyBit = static_cast<std::uint8_t>(Capability::Trolley);
constexpr std::uint8_t kVehicleBits = kRoadBit | kTramBit | kTrolleyBit;   // kVehicle

// Sorted, unique input.
[[nodiscard]] bool HasCategory(const std::vector<CategoryId>& sorted, const CategoryId id) noexcept {
    return std::binary_search(sorted.begin(), sorted.end(), id);
}
[[nodiscard]] bool HasAll(const std::vector<CategoryId>& sorted) noexcept { return HasCategory(sorted, Ids().all); }

// Capability bits of a sorted, unique category list (JUNCTION_ROUND.md C0.1).
[[nodiscard]] std::uint8_t CapsOf(const std::vector<CategoryId>& sorted) noexcept {
    const CategoryIds& ids = Ids();
    if (HasCategory(sorted, ids.all)) return kRoadBit | kPedestrianBit | kTramBit | kTrolleyBit;
    std::uint8_t bits = 0;
    if (HasCategory(sorted, ids.roadVehicles) || HasCategory(sorted, ids.vehicles)) bits |= kRoadBit;
    if (HasCategory(sorted, ids.pedestrian) || HasCategory(sorted, ids.pedestrians)) bits |= kPedestrianBit;
    if (HasCategory(sorted, ids.trams)) bits |= kTramBit;
    if (HasCategory(sorted, ids.trolleybuses)) bits |= kTrolleyBit;
    return bits;
}

// IntersectCategories' rule (managed_junction.cpp:193-210): ALL imposes no restriction; an empty list permits nothing.
// Both inputs sorted and unique.
[[nodiscard]] std::vector<CategoryId> IntersectWild(const std::vector<CategoryId>& a, const std::vector<CategoryId>& b) {
    if (HasAll(a)) return b;
    if (HasAll(b)) return a;
    std::vector<CategoryId> result;
    std::set_intersection(a.begin(), a.end(), b.begin(), b.end(), std::back_inserter(result));
    return result;
}

[[nodiscard]] Vec3 Unit(const Vec3 v) noexcept {
    const float length = std::sqrt(v.x * v.x + v.z * v.z);
    if (!(length > 1.0e-6f) || !std::isfinite(length)) return Vec3{0.0f, 0.0f, 0.0f};
    return Vec3{v.x / length, 0.0f, v.z / length};
}

[[nodiscard]] const Road* FindRoad(const NetworkDecisions& decisions, const RoadKey key) noexcept {
    const auto it = decisions.roads.find(key);
    return it == decisions.roads.end() ? nullptr : &it->second;
}
[[nodiscard]] const RoadContent* FindContent(const ContentSnapshot& content, const RoadKey key) noexcept {
    const auto it = content.roads.find(key);
    return it == content.roads.end() ? nullptr : it->second.get();
}
[[nodiscard]] const Junction* FindJunction(const NetworkDecisions& decisions, const JunctionKey key) noexcept {
    const auto it = decisions.junctions.find(key);
    return it == decisions.junctions.end() ? nullptr : &it->second;
}
[[nodiscard]] bool IsRoadFamily(const NetworkDecisions& decisions, const RoadKey key) noexcept {
    const Road* road = FindRoad(decisions, key);
    return road && road->family == RoadFamily::Road;
}
[[nodiscard]] bool UsableGeometry(const RoadContent* content) noexcept {
    if (!content || !content->profile || content->centreline.size() < 2 ||
        content->stations.size() != content->centreline.size()) return false;
    const float length = content->LengthMeters();
    return std::isfinite(length) && length > 0.0f;
}
[[nodiscard]] float RoadWidth(const RoadContent* content) noexcept {
    if (!content || !content->profile) return 0.0f;
    const RoadProfile& profile = *content->profile;
    if (std::isfinite(profile.totalWidthMeters) && profile.totalWidthMeters > 0.0f) return profile.totalWidthMeters;
    float extent = 0.0f;
    for (const LaneProfile& lane : profile.lanes) {
        const float edge = std::abs(lane.centreOffsetMeters) + lane.widthMeters * 0.5f;
        if (std::isfinite(edge)) extent = std::max(extent, edge);
    }
    return extent * 2.0f;
}

[[nodiscard]] std::uint64_t ArmSetSignature(const Junction& junction) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'S');
    h = id_hash::Mix(h, junction.arms.size());
    for (const Arm& arm : junction.arms) {
        const std::int64_t q = arm.where == ArmWhere::Interior ? QuantizeCentimetres(arm.stationMeters) : 0;
        h = id_hash::Mix(h, arm.road);
        h = id_hash::Mix(h, static_cast<std::uint64_t>(arm.where));
        h = id_hash::Mix(h, static_cast<std::uint64_t>(q));
        h = id_hash::Mix(h, static_cast<std::uint64_t>(arm.kind));
    }
    return id_hash::Finish(h);
}

[[nodiscard]] std::uint64_t DecisionRevision(const Junction& junction, const NetworkDecisions& decisions) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'R');
    h = id_hash::Mix(h, junction.revision);
    for (const Arm& arm : junction.arms) {
        const Road* road = FindRoad(decisions, arm.road);
        h = id_hash::Mix(h, arm.road);
        h = id_hash::Mix(h, road ? road->revision : kMissingRevision);
    }
    return id_hash::Finish(h);
}

[[nodiscard]] std::vector<std::pair<RoadKey, std::uint64_t>> ContentRevisions(const Junction& junction,
    const ContentSnapshot& content) {
    std::vector<std::pair<RoadKey, std::uint64_t>> result;
    result.reserve(junction.arms.size());
    for (const Arm& arm : junction.arms) {
        const RoadContent* road = FindContent(content, arm.road);
        result.emplace_back(arm.road, road ? road->revision : kMissingRevision);
    }
    std::sort(result.begin(), result.end());
    result.erase(std::unique(result.begin(), result.end()), result.end());
    return result;
}

// ---------------------------------------------------------------- prepass (cut-backs, clusters)

struct CutPoint final {
    float station{};
    bool forward{};             // the road body lies toward increasing station (junction at side A)
    JunctionKey junction{};
    std::uint32_t arm{};
    float raw{};
};

[[nodiscard]] bool PointBefore(const CutPoint& a, const CutPoint& b) noexcept {
    return std::tie(a.station, a.forward, a.junction, a.arm) < std::tie(b.station, b.forward, b.junction, b.arm);
}

// One arm's facing mouth along its road (P10 links): the next cut point the road body leads to.
using ArmRef = std::pair<JunctionKey, std::uint32_t>;
struct FacingEnd final {
    JunctionKey junction{};
    std::uint32_t arm{NoArm};
    RoadKey road{};
    float body{};               // gap minus both clamped cut-backs (0 in the topology walk)
};
using FacingMap = std::map<ArmRef, FacingEnd>;

struct Prepass final {
    std::map<JunctionKey, std::vector<float>> cuts;   // clamped, per arm index
    std::map<JunctionKey, ClusterId> clusterOf;
    std::vector<DerivedCluster> clusters;
    std::map<RoadKey, std::vector<std::pair<float, float>>> roadCuts;
    FacingMap facing;
    std::vector<DerivedLink> links;
};

[[nodiscard]] JunctionKey FindRoot(std::map<JunctionKey, JunctionKey>& parent, JunctionKey key) {
    auto it = parent.find(key);
    if (it == parent.end()) {
        parent.emplace(key, key);
        return key;
    }
    while (it->second != key) {
        key = it->second;
        it = parent.find(key);
    }
    return key;
}

void Unite(std::map<JunctionKey, JunctionKey>& parent, const JunctionKey a, const JunctionKey b) {
    JunctionKey ra = FindRoot(parent, a);
    JunctionKey rb = FindRoot(parent, b);
    if (ra == rb) return;
    if (rb < ra) std::swap(ra, rb);
    parent[rb] = ra;   // the smallest key is the root: order independent
}

// ---------------------------------------------------------------- links (P10 G1, G4)

// The arms a Through or ThroughPartition junction continues a walk on from `arm`: the other
// arm of a two-arm Through; for a ThroughPartition its through pair, the two arms of a
// two-arm partition and the arm pairs of its stored pairings (ApplyClassRule's arm pairs).
[[nodiscard]] std::vector<std::uint32_t> PairedArms(const Junction& junction, const std::uint32_t arm) {
    std::vector<std::uint32_t> out;
    const auto n = junction.arms.size();
    if (arm >= n) return out;
    const auto other = [&](const std::uint32_t a, const std::uint32_t b) {
        if (a == arm && b < n && b != arm) out.push_back(b);
        if (b == arm && a < n && a != arm) out.push_back(a);
    };
    if (junction.junctionClass == JunctionClass::Through) {
        if (n == 2) out.push_back(arm == 0 ? 1u : 0u);
        return out;
    }
    if (junction.junctionClass != JunctionClass::ThroughPartition) return out;
    if (junction.through && junction.through->first < n && junction.through->second < n &&
        junction.through->first != junction.through->second)
        other(junction.through->first, junction.through->second);
    else if (n == 2)
        other(0, 1);
    for (const LanePairing& pairing : junction.pairings) other(pairing.firstArm, pairing.secondArm);
    std::sort(out.begin(), out.end());
    out.erase(std::unique(out.begin(), out.end()), out.end());
    return out;
}

// Walks away from `start` through `from` along road-family roads: `reached(junction, roads,
// bodies)` at every junction met. A Through or ThroughPartition junction continues the walk on
// its paired arms (it adds 0 m) while fewer than LinkWalkMaxHops have been crossed; any other
// junction or a bare road end stops it. A walk back to its own start (or to a junction it
// already crossed) is dropped.
[[nodiscard]] const FacingEnd* FacingLookup(const FacingMap& facing, const ArmRef from) {
    const auto it = facing.find(from);
    return it == facing.end() ? nullptr : &it->second;
}
// The cached topology with the roads a preview touches recomputed (DirtyClosure with a BaseCache).
struct OverlayFacing;
[[nodiscard]] const FacingEnd* FacingLookup(const OverlayFacing& facing, ArmRef from);

template <class Facing, class Reached>
void WalkFrom(const NetworkDecisions& decisions, const Facing& facing, const JunctionKey start, const ArmRef from,
    const unsigned hops, std::vector<RoadKey>& roads, std::vector<float>& bodies, std::vector<JunctionKey>& crossed,
    Reached& reached) {
    const FacingEnd* found = FacingLookup(facing, from);
    if (!found) return;
    const FacingEnd next = *found;
    if (!IsRoadFamily(decisions, next.road) || next.junction == start ||
        std::find(crossed.begin(), crossed.end(), next.junction) != crossed.end())
        return;
    roads.push_back(next.road);
    bodies.push_back(next.body);
    reached(next.junction, roads, bodies);
    const Junction* junction = FindJunction(decisions, next.junction);
    if (junction && IsThroughClass(junction->junctionClass) && hops < LinkWalkMaxHops) {
        crossed.push_back(next.junction);
        for (const std::uint32_t paired : PairedArms(*junction, next.arm))
            WalkFrom(decisions, facing, start, ArmRef{next.junction, paired}, hops + 1, roads, bodies, crossed, reached);
        crossed.pop_back();
    }
    roads.pop_back();
    bodies.pop_back();
}

// G1/G4: a link joins its two junctions in one control cluster.
[[nodiscard]] bool LinkUnites(const DerivedLink& link) noexcept {
    return (link.controlled && link.meters < ControlledLinkMinimumMeters) || link.meters < MinimumBodyMeters;
}

[[nodiscard]] std::vector<DerivedLink> BuildLinks(const NetworkDecisions& decisions, const FacingMap& facing) {
    std::vector<DerivedLink> links;
    const auto controlled = [&decisions](const JunctionKey key) {
        const Junction* junction = FindJunction(decisions, key);
        return junction && IsControlledClass(junction->junctionClass);
    };
    std::vector<RoadKey> roads;
    std::vector<float> bodies;
    std::vector<JunctionKey> crossed;
    for (const auto& [key, junction] : decisions.junctions) {
        const JunctionKey start = key;
        auto record = [&](const JunctionKey reached, const std::vector<RoadKey>& walked, const std::vector<float>& metres) {
            DerivedLink link;
            const bool forward = start < reached;
            link.from = forward ? start : reached;
            link.to = forward ? reached : start;
            link.roads = walked;
            std::vector<float> ordered = metres;
            if (!forward) {
                std::reverse(link.roads.begin(), link.roads.end());
                std::reverse(ordered.begin(), ordered.end());
            }
            float sum = 0.0f;   // in walk order from `from`, so both walks of a link agree
            for (const float body : ordered) sum += body;
            link.meters = sum;
            link.controlled = controlled(link.from) && controlled(link.to);
            links.push_back(std::move(link));
        };
        for (std::size_t i = 0; i < junction.arms.size(); ++i) {
            if (!IsRoadFamily(decisions, junction.arms[i].road)) continue;
            WalkFrom(decisions, facing, start, ArmRef{start, static_cast<std::uint32_t>(i)}, 0u, roads, bodies, crossed, record);
        }
    }
    const auto key = [](const DerivedLink& link) { return std::tie(link.from, link.to, link.roads); };
    std::stable_sort(links.begin(), links.end(), [&](const DerivedLink& a, const DerivedLink& b) { return key(a) < key(b); });
    links.erase(std::unique(links.begin(), links.end(), [&](const DerivedLink& a, const DerivedLink& b) { return key(a) == key(b); }),
        links.end());
    return links;
}

// The facing mouths from the decisions alone (DirtyClosure (e)): end A before every interior
// station, end B after it; no lengths, no cut-backs.
// The topology cut point of one arm; false when the arm has none.
[[nodiscard]] bool TopologyPoint(const Arm& arm, const JunctionKey key, const std::size_t index, CutPoint& out) noexcept {
    float station = 0.0f;
    if (arm.where == ArmWhere::B) {
        station = std::numeric_limits<float>::infinity();
    } else if (arm.where == ArmWhere::Interior) {
        if (arm.kind != ArmKind::HostBefore && arm.kind != ArmKind::HostAfter) return false;
        if (!std::isfinite(arm.stationMeters) || !(arm.stationMeters > StationEpsilonMeters)) return false;
        station = arm.stationMeters;
    }
    out = CutPoint{station, JunctionSideOf(arm) == RoadEnd::A, key, static_cast<std::uint32_t>(index), 0.0f};
    return true;
}

// Sorts one road's topology points and pairs each forward point with the next backward one.
void PairTopology(const RoadKey roadKey, std::vector<CutPoint>& points, FacingMap& facing) {
    std::sort(points.begin(), points.end(), PointBefore);
    std::optional<std::size_t> open;
    for (std::size_t index = 0; index < points.size(); ++index) {
        if (points[index].forward) {
            open = index;
            continue;
        }
        if (!open) continue;
        const CutPoint& f = points[*open];
        const CutPoint& q = points[index];
        open.reset();
        facing.insert_or_assign(ArmRef{f.junction, f.arm}, FacingEnd{q.junction, q.arm, roadKey, 0.0f});
        facing.insert_or_assign(ArmRef{q.junction, q.arm}, FacingEnd{f.junction, f.arm, roadKey, 0.0f});
    }
}

[[nodiscard]] FacingMap TopologyFacing(const NetworkDecisions& decisions) {
    std::map<RoadKey, std::vector<CutPoint>> perRoad;
    for (const auto& [key, junction] : decisions.junctions) {
        for (std::size_t i = 0; i < junction.arms.size(); ++i) {
            CutPoint point;
            if (TopologyPoint(junction.arms[i], key, i, point)) perRoad[junction.arms[i].road].push_back(point);
        }
    }
    FacingMap facing;
    for (auto& [roadKey, points] : perRoad) PairTopology(roadKey, points, facing);
    return facing;
}

// FOOTPATH_ROUND W4.1: how far a footpath arm's end lies from the host centreline, measured along the host's lateral
// at the junction. A hub-centred footpath gives 0 (its cut-back is unchanged); one ending on a pedestrian lane gets a
// shorter cut, so its port node lies near that sidewalk. 0 when the host or either end cannot be read.
[[nodiscard]] float FootpathEndLateral(const Junction& junction, const std::size_t footArm, const ContentSnapshot& content) {
    const Arm& foot = junction.arms[footArm];
    const RoadContent* footRoad = FindContent(content, foot.road);
    if (!UsableGeometry(footRoad)) return 0.0f;
    const auto footAt = PointAtStation(footRoad->centreline, footRoad->stations, ArmStation(foot, footRoad->LengthMeters()));
    if (!footAt) return 0.0f;
    for (const Arm& host : junction.arms) {
        if (host.kind != ArmKind::HostBefore) continue;
        const RoadContent* hostRoad = FindContent(content, host.road);
        if (!UsableGeometry(hostRoad)) return 0.0f;
        const auto hostAt = PointAtStation(hostRoad->centreline, hostRoad->stations, ArmStation(host, hostRoad->LengthMeters()));
        if (!hostAt) return 0.0f;
        return std::abs(PlanDot(footAt->position - hostAt->position, LateralOf(hostAt->tangent)));
    }
    return 0.0f;
}

// Contract §7 cut-back estimate. Per road the incidences are walked in station
// order (A, interior stations, B); a forward cut and the next backward cut
// that overlap are clamped to meet at the midpoint of their overlap on the
// link [s1, s2] (PLAN §3.4.3), so a nonzero cut never collapses to 0. When
// both raw cuts were nonzero the junctions form a cluster. P10: the facing
// mouths give the links (BuildLinks); a link that meets LinkUnites (G1 short
// controlled link, G4 body under 0.5 m) joins its two junctions too.
[[nodiscard]] Prepass BuildPrepass(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const Constants& k) {
    Prepass pre;
    std::map<RoadKey, std::vector<CutPoint>> perRoad;
    for (const auto& [key, junction] : decisions.junctions) {
        auto& cuts = pre.cuts[key];
        cuts.assign(junction.arms.size(), 0.0f);
        if (UsesCutback(junction.junctionClass)) {
            for (std::size_t i = 0; i < junction.arms.size(); ++i) {
                float widest = 0.0f;
                for (std::size_t other = 0; other < junction.arms.size(); ++other)
                    if (other != i) widest = std::max(widest, RoadWidth(FindContent(content, junction.arms[other].road)));
                float lateral = 0.0f;
                if (junction.junctionClass == JunctionClass::FootpathCrossing && junction.arms[i].kind == ArmKind::Footpath &&
                    junction.arms[i].sourceLane != NoLane)   // a pedestrian lane arm; a hub-centred footpath keeps its cut
                    lateral = FootpathEndLateral(junction, i, content);
                cuts[i] = std::max(MinimumCutbackMeters, k.mouthWidthFactor * widest * 0.5f - lateral);
                // T tail (user 2026-10-27): the content starts at P, the dot on the host's outer lane, so the old T's mouth
                // distance is measured from the host centreline: subtract the tail's reach along the arm (the cut is the
                // approach origin's station from P, consumed at BuildApproach). A lateral-only seam arm keeps its cut.
                const Arm& tailArm = junction.arms[i];
                const float tail = std::hypot(tailArm.seamTailX, tailArm.seamTailZ);
                if (tailArm.HasOrigin() && tail > ThroughCoincideMeters) {
                    const RoadContent* tailRoad = FindContent(content, tailArm.road);
                    if (UsableGeometry(tailRoad)) {
                        const auto at = PointAtStation(tailRoad->centreline, tailRoad->stations,
                            ArmStation(tailArm, tailRoad->LengthMeters()));
                        if (at) {
                            const Vec3 outward = JunctionSideOf(tailArm) == RoadEnd::A ? at->tangent : at->tangent * -1.0f;
                            const float along = (tailArm.seamTailX * outward.x + tailArm.seamTailZ * outward.z) / tail;   // sin of the angle to the host
                            cuts[i] = std::max(0.0f, cuts[i] - tail / std::max(along, 0.25f));
                        }
                    }
                }
            }
        }
        for (std::size_t i = 0; i < junction.arms.size(); ++i) {
            const Arm& arm = junction.arms[i];
            const RoadContent* road = FindContent(content, arm.road);
            if (!UsableGeometry(road)) continue;
            const float length = road->LengthMeters();
            if (arm.where == ArmWhere::Interior) {
                if (arm.kind != ArmKind::HostBefore && arm.kind != ArmKind::HostAfter) continue;
                if (!std::isfinite(arm.stationMeters) || !(arm.stationMeters > StationEpsilonMeters) ||
                    !(arm.stationMeters < length - StationEpsilonMeters)) continue;
            }
            perRoad[arm.road].push_back(CutPoint{ArmStation(arm, length), JunctionSideOf(arm) == RoadEnd::A, key,
                static_cast<std::uint32_t>(i), cuts[i]});
        }
    }

    std::map<JunctionKey, JunctionKey> parent;
    for (auto& [roadKey, points] : perRoad) {
        std::sort(points.begin(), points.end(), PointBefore);
        const float length = FindContent(content, roadKey)->LengthMeters();
        std::optional<std::size_t> open;
        std::vector<std::pair<std::size_t, std::size_t>> facingPairs;
        for (std::size_t index = 0; index < points.size(); ++index) {
            if (points[index].forward) {
                open = index;
                continue;
            }
            if (!open) continue;
            const CutPoint& f = points[*open];
            const CutPoint& q = points[index];
            facingPairs.emplace_back(*open, index);
            open.reset();
            float& c1 = pre.cuts[f.junction][f.arm];
            float& c2 = pre.cuts[q.junction][q.arm];
            const float gap = q.station - f.station;
            if (c1 + c2 > gap) {
                // The overlap is the stretch of the link [f, q] both cut-backs
                // claim: a claim reaching past the other junction ends there.
                // Its midpoint leaves every nonzero cut nonzero. The unclipped midpoint
                // gave the smaller cut 0 whenever the larger one alone spanned
                // the link, which put a squeezed Side's host ports on its hub
                // (zero-length host Turns, D1 I4 2026-10-13).
                const float low = std::max(q.station - c2, f.station);
                const float high = std::min(f.station + c1, q.station);
                const float meet = std::clamp((low + high) * 0.5f, f.station, q.station);
                c1 = meet - f.station;
                c2 = q.station - meet;
            }
            // Implementation default: a body left shorter than MinimumArcMeters
            // also clusters, so I4 (no arc under epsilon outside a cluster) holds.
            if (f.raw > 0.0f && q.raw > 0.0f && f.junction != q.junction && f.raw + q.raw > gap - MinimumArcMeters)
                Unite(parent, f.junction, q.junction);
        }
        auto& out = pre.roadCuts[roadKey];
        out.reserve(points.size());
        for (const CutPoint& point : points) {
            float& cut = pre.cuts[point.junction][point.arm];
            const float room = point.forward ? length - point.station : point.station;
            cut = std::clamp(cut, 0.0f, std::max(room, 0.0f));
            out.emplace_back(point.station, cut);
        }
        // The road bodies between the final clamped mouths, both ways (links).
        for (const auto& [fi, qi] : facingPairs) {
            const CutPoint& f = points[fi];
            const CutPoint& q = points[qi];
            const float body = std::max(0.0f, (q.station - pre.cuts[q.junction][q.arm]) - (f.station + pre.cuts[f.junction][f.arm]));
            pre.facing.insert_or_assign(ArmRef{f.junction, f.arm}, FacingEnd{q.junction, q.arm, roadKey, body});
            pre.facing.insert_or_assign(ArmRef{q.junction, q.arm}, FacingEnd{f.junction, f.arm, roadKey, body});
        }
    }

    // P10 G1/G4 (§3.4.3 length trigger): no identity changes, nothing persisted.
    pre.links = BuildLinks(decisions, pre.facing);
    for (const DerivedLink& link : pre.links)
        if (LinkUnites(link)) Unite(parent, link.from, link.to);

    std::map<JunctionKey, std::vector<JunctionKey>> groups;
    for (const auto& entry : parent) groups[FindRoot(parent, entry.first)].push_back(entry.first);
    for (auto& group : groups) {
        auto& members = group.second;
        if (members.size() < 2) continue;
        std::sort(members.begin(), members.end());
        const ClusterId id = HashClusterId(std::span<const JunctionKey>(members));
        for (const JunctionKey member : members) pre.clusterOf[member] = id;
        pre.clusters.push_back(DerivedCluster{id, std::move(members)});
    }
    std::sort(pre.clusters.begin(), pre.clusters.end(),
        [](const DerivedCluster& a, const DerivedCluster& b) { return a.members.front() < b.members.front(); });
    return pre;
}

[[nodiscard]] ClusterId ClusterOf(const Prepass& pre, const JunctionKey key) noexcept {
    const auto it = pre.clusterOf.find(key);
    return it == pre.clusterOf.end() ? ClusterId{} : it->second;
}
[[nodiscard]] std::span<const float> CutsOf(const Prepass& pre, const JunctionKey key) noexcept {
    const auto it = pre.cuts.find(key);
    return it == pre.cuts.end() ? std::span<const float>{} : std::span<const float>(it->second);
}

struct Context final {
    const NetworkDecisions& decisions;
    const ContentSnapshot& content;
    const Prepass& prepass;
    const Constants& constants;
};

// ---------------------------------------------------------------- approaches

// Returns a static failure reason, or null. Fills what is computable.
[[nodiscard]] const char* BuildApproach(const Junction& junction, const std::uint32_t index, const float cut,
    const Context& ctx, DerivedApproach& approach) {
    const Arm& arm = junction.arms[index];
    approach.arm = index;
    approach.road = arm.road;
    approach.side = JunctionSideOf(arm);
    approach.cutbackMeters = cut;
    const Road* road = FindRoad(ctx.decisions, arm.road);
    approach.id = HashApproachId(junction.key, index, arm.road, road ? road->splitGeneration : 0u, arm.where,
        arm.stationMeters);
    if (!road) return "arm_road_missing";
    const RoadContent* content = FindContent(ctx.content, arm.road);
    if (!content) return "arm_content_missing";
    if (!content->profile) return "arm_profile_missing";
    if (!UsableGeometry(content)) return "arm_geometry_invalid";
    if (!std::isfinite(arm.stationMeters)) return "arm_station_invalid";
    const float length = content->LengthMeters();
    if (arm.where == ArmWhere::Interior) {
        if (arm.kind != ArmKind::HostBefore && arm.kind != ArmKind::HostAfter) return "arm_interior_kind";
        if (!(arm.stationMeters > StationEpsilonMeters) || !(arm.stationMeters < length - StationEpsilonMeters))
            return "arm_station_out_of_range";
    }
    const float station = ArmStation(arm, length);
    const auto at = PointAtStation(content->centreline, content->stations, station);
    if (!at) return "arm_geometry_invalid";
    approach.outward = approach.side == RoadEnd::A ? at->tangent : at->tangent * -1.0f;
    const float cutStation = approach.side == RoadEnd::A ? std::min(station + cut, length) : std::max(station - cut, 0.0f);
    const auto atCut = PointAtStation(content->centreline, content->stations, cutStation);
    const StationPoint& point = atCut ? *atCut : *at;
    approach.origin = point.position;
    const Vec3 lateral = LateralOf(point.tangent);
    for (const LaneProfile& lane : content->profile->lanes) {
        // JUNCTION_ROUND.md C1.1: the one override rule of both readers (UsableLaneOverride).
        const UsableOverride usable = UsableLaneOverride(lane, FindOverride(*road, lane.definitionLaneIndex));
        if (lane.kind == LaneKind::Divider) {
            DerivedDivider divider;
            divider.laneIndex = lane.definitionLaneIndex;
            divider.position = point.position + lateral * lane.centreOffsetMeters;
            divider.widthMeters = lane.widthMeters;
            divider.crossing = SortedUnique(lane.crossing);
            divider.allowedCrossing = usable.access ? usable.access->crossing : divider.crossing;
            approach.dividers.push_back(std::move(divider));
            continue;
        }
        DerivedPort port;
        port.lane = HashLaneId(arm.road, road->splitGeneration, lane.definitionLaneIndex);
        port.laneIndex = lane.definitionLaneIndex;
        port.kind = lane.kind;
        port.travel = TravelAt(usable.direction, approach.side);
        port.position = point.position + lateral * lane.centreOffsetMeters;
        port.widthMeters = lane.widthMeters;
        port.categories = SortedUnique(lane.supports);
        port.allowed = usable.access ? usable.access->longitudinal : port.categories;
        port.crossing = SortedUnique(lane.crossing);
        port.allowedCrossing = usable.access ? usable.access->crossing : port.crossing;
        approach.ports.push_back(std::move(port));
    }
    if (approach.ports.empty()) return "arm_no_port";
    return nullptr;
}

[[nodiscard]] std::optional<std::uint32_t> FindPort(const DerivedApproach& approach, const std::uint32_t laneIndex) noexcept {
    for (std::size_t k = 0; k < approach.ports.size(); ++k)
        if (approach.ports[k].laneIndex == laneIndex) return static_cast<std::uint32_t>(k);
    return std::nullopt;
}

// ---------------------------------------------------------------- movement accumulator

struct PortRef final {
    std::uint32_t arm{};
    std::uint32_t port{};
    auto operator<=>(const PortRef&) const = default;
};

using ArmPair = std::pair<std::uint32_t, std::uint32_t>;
using IndexPairs = std::vector<std::pair<std::size_t, std::size_t>>;

// G10 (P8a, P8A_CONTRACT.md §2 item 6): at a Side, LaneMerge or FootpathCrossing junction
// whose host pair is a bridge road, no movement joins ports on opposite sides of the host
// centreline (the `across` sign of LaneMergeBranches): no turn or U-turn across the
// oncoming carriageway, no Crossing. Traffic between the two host arms (Continue, Merge)
// is unchanged. Sides: +1 / -1 along the host's lateral, 0 on the centreline (unrestricted).
struct CentrelineSides final {
    std::uint32_t hostFirst{NoArm};
    std::uint32_t hostSecond{NoArm};
    std::vector<std::vector<int>> portSide;    // per arm index, per port

    [[nodiscard]] int SideOf(const PortRef r) const noexcept {
        if (r.arm >= portSide.size() || r.port >= portSide[r.arm].size()) return 0;
        return portSide[r.arm][r.port];
    }
    [[nodiscard]] bool Across(const PortRef from, const LaneKind fromKind, const PortRef to,
        const LaneKind toKind) const noexcept {
        const bool hostFrom = from.arm == hostFirst || from.arm == hostSecond;
        const bool hostTo = to.arm == hostFirst || to.arm == hostSecond;
        if (hostFrom && hostTo && IsTraffic(fromKind) && IsTraffic(toKind)) return false;
        const int s = SideOf(from);
        const int t = SideOf(to);
        return s != 0 && t != 0 && s != t;
    }
    // P10: a U-turn stays on one arm; on a host arm it crosses the centreline when its two
    // ports lie on opposite sides (the host-pair exemption covers traffic between the arms).
    [[nodiscard]] bool AcrossCentreline(const PortRef from, const PortRef to) const noexcept {
        const int s = SideOf(from);
        const int t = SideOf(to);
        return s != 0 && t != 0 && s != t;
    }
};

// JUNCTION_ROUND.md C1.4: the movement rules of a Side or Intersection (the port of PermittedMovement,
// managed_junction.cpp:1510-1549). Set only while the road junction rule runs; null for every other class.
struct RoadRules final {
    std::optional<std::uint32_t> receiving;    // arm index: the HostBefore/HostAfter arm with the smallest approach id
    const Constants* constants{};
};
struct Permission final {
    std::uint8_t capabilities{};               // CapsOf(from.categories) & CapsOf(to.categories) & ~withdrawn
    std::uint8_t withdrawn{};
    std::vector<CategoryId> supported;         // IntersectWild(from.categories, to.categories), then crossed dividers
    std::vector<CategoryId> allowed;           // IntersectWild(from.allowed, to.allowed), then crossed dividers
};
class JunctionBuilder;
[[nodiscard]] Permission Permitted(const JunctionBuilder&, const RoadRules&, PortRef from, PortRef to);

class JunctionBuilder final {
public:
    // incidences: HashArmIncidence per arm index (movement-id basis, I14).
    JunctionBuilder(DerivedJunction& junction, const std::vector<std::uint64_t>& incidences) noexcept
        : junction_(junction), incidences_(incidences) {}

    [[nodiscard]] const std::vector<DerivedApproach>& Approaches() const noexcept { return junction_.approaches; }
    [[nodiscard]] const DerivedPort& Port(const PortRef r) const { return junction_.approaches[r.arm].ports[r.port]; }

    // JUNCTION_ROUND.md C1.7: Classify's geometry (managed_junction.cpp:164-191) between two arms.
    [[nodiscard]] TurnLabel GeometryLabel(const std::uint32_t fromArm, const std::uint32_t toArm) const noexcept {
        if (!constants || fromArm >= junction_.approaches.size() || toArm >= junction_.approaches.size())
            return TurnLabel::None;
        const Vec3 f = Unit(junction_.approaches[fromArm].outward);
        const Vec3 g = Unit(junction_.approaches[toArm].outward);
        // Vehicles arrive opposite the source's outward direction and leave along the destination's.
        const float dot = -PlanDot(f, g);
        if (dot > constants->straightCosine) return TurnLabel::Straight;
        const float cross = (-f.x) * g.z - (-f.z) * g.x;
        return cross >= 0.0f ? TurnLabel::Left : TurnLabel::Right;
    }

    // The movement between two ports, whatever its kind (the old `emitted` set, managed_junction.cpp:1810); 0 when none.
    [[nodiscard]] MovementId FindPair(const PortRef from, const PortRef to) const {
        for (const auto& [id, ends_] : ends)
            if (ends_.first == from && ends_.second == to) return id;
        return 0;
    }

    // Returns the movement id, or 0 when the pair cannot carry the movement
    // (same arm, wrong travel, no common category, across a bridge host's centreline: G10;
    // with road rules: nothing permitted by the divider and opposing-carriageway rules).
    MovementId Emit(const PortRef from, const PortRef to, const MovementKind kind, const bool yields) {
        if (from.arm == to.arm) return 0;   // the same arm is EmitUTurn's alone (OD-8) and EmitCrossing's
        const DerivedPort& a = Port(from);
        const DerivedPort& b = Port(to);
        if (!CanArrive(a.travel) || !CanDepart(b.travel)) return 0;
        if (sides && sides->Across(from, a.kind, to, b.kind)) return 0;
        // C1.7: Turn movements always carry the geometric label; with road rules so do Continue and Pedestrian.
        const bool labelled = kind == MovementKind::Turn ||
            (rules && (kind == MovementKind::Continue || kind == MovementKind::Pedestrian));
        const TurnLabel turn = labelled ? GeometryLabel(from.arm, to.arm) : TurnLabel::None;
        if (rules) {
            if (const MovementId existing = FindPair(from, to)) return existing;
            Permission p = Permitted(*this, *rules, from, to);
            if (p.capabilities == 0 || p.supported.empty()) return 0;
            return Insert(from, to, kind, yields, std::move(p.supported), std::move(p.allowed), p.withdrawn, turn);
        }
        std::vector<CategoryId> categories = Intersect(a.categories, b.categories);
        if (categories.empty()) return 0;
        return Insert(from, to, kind, yields, std::move(categories), IntersectWild(a.allowed, b.allowed), 0, turn);
    }

    // P10 (OD-8, DM-12, I5): the only same-arm path. An arriving traffic port onto a departing
    // traffic port of the same arm; onto its own lane only when that lane is two-way (Both,
    // user 2026-10-14). G10: never across a bridge host's centreline (Side, LaneMerge,
    // FootpathCrossing; a DeadEnd on a bridge deck is free, L-S10). With road rules a U-turn also
    // passes Permitted (C1.8). 0 when it cannot be carried.
    MovementId EmitUTurn(const PortRef from, const PortRef to) {
        if (from.arm != to.arm) return 0;
        const DerivedPort& a = Port(from);
        const DerivedPort& b = Port(to);
        if (!IsTraffic(a.kind) || !IsTraffic(b.kind) || !CanArrive(a.travel) || !CanDepart(b.travel)) return 0;
        if (from.port == to.port && a.travel != LaneTravel::Both) return 0;
        if (sides && sides->AcrossCentreline(from, to)) return 0;
        if (rules) {
            Permission p = Permitted(*this, *rules, from, to);
            if (p.capabilities == 0 || p.supported.empty()) return 0;
            return Insert(from, to, MovementKind::UTurn, false, std::move(p.supported), std::move(p.allowed),
                p.withdrawn, TurnLabel::None);
        }
        std::vector<CategoryId> categories = Intersect(a.categories, b.categories);
        if (categories.empty()) return 0;
        return Insert(from, to, MovementKind::UTurn, false, std::move(categories), IntersectWild(a.allowed, b.allowed), 0,
            TurnLabel::None);
    }

    // JUNCTION_ROUND.md C2.1: the same-arm Crossing between an approach's outer pedestrian ports (a zebra), beside
    // EmitUTurn the only other same-arm path. G10: never across a bridge host's centreline. It withdraws every
    // capability but Pedestrian (old capabilities = Pedestrians, managed_junction.cpp:2141).
    MovementId EmitCrossing(const PortRef from, const PortRef to, std::vector<CategoryId> supported,
        std::vector<CategoryId> allowed) {
        if (from.arm != to.arm || from.port == to.port) return 0;
        if (sides && sides->AcrossCentreline(from, to)) return 0;
        return Insert(from, to, MovementKind::Crossing, false, std::move(supported), std::move(allowed),
            static_cast<std::uint8_t>(kVehicleBits), TurnLabel::None);
    }

    // P10 U-turn choice: the lane's longitudinal access (the port's `allowed`: the override list, else its
    // categories) and whether the user closed it.
    [[nodiscard]] const std::vector<CategoryId>& AccessOf(const PortRef r) const { return Port(r).allowed; }
    [[nodiscard]] bool Closed(const PortRef r) const noexcept {
        return r.arm < closed.size() && r.port < closed[r.arm].size() && closed[r.arm][r.port];
    }

    void Reset() {
        movements.clear();
        ends.clear();
        hasOut.clear();
        hasIn.clear();
        continueIn.clear();
        used.clear();
        conflictStrip.clear();
        deadMarked.clear();
        conflicts.clear();
        zipper = false;
    }

    std::map<MovementId, DerivedMovement> movements;
    std::map<MovementId, std::pair<PortRef, PortRef>> ends;
    std::set<PortRef> hasOut, hasIn, continueIn, used, conflictStrip, deadMarked;
    std::set<std::pair<MovementId, MovementId>> conflicts;
    std::uint32_t ignored{};
    bool zipper{};
    const CentrelineSides* sides{};   // G10; kept across Reset (the fallback obeys it too)
    std::vector<std::vector<bool>> closed;                      // P10, per arm and port; kept across Reset
    const Junction* source{};                 // the decisions of this junction (arm kinds); kept across Reset
    const NetworkDecisions* decisions{};      // kept across Reset
    const Constants* constants{};             // kept across Reset
    const RoadRules* rules{};                 // JUNCTION_ROUND.md C1.5: set only while the road junction rule runs

private:
    MovementId Insert(const PortRef from, const PortRef to, const MovementKind kind, const bool yields,
        std::vector<CategoryId> categories, std::vector<CategoryId> allowed, const std::uint8_t withdrawn,
        const TurnLabel turn) {
        const DerivedPort& a = Port(from);
        const DerivedPort& b = Port(to);
        const MovementId id = HashMovementId(junction_.key, incidences_[from.arm], a.lane, incidences_[to.arm], b.lane, kind);
        const auto [it, inserted] = movements.try_emplace(id);
        if (inserted) {
            DerivedMovement& m = it->second;
            m.id = id;
            m.fromArm = from.arm;
            m.fromLane = a.laneIndex;
            m.toArm = to.arm;
            m.toLane = b.laneIndex;
            m.kind = kind;
            m.categories = std::move(categories);
            m.allowed = std::move(allowed);
            m.withdrawn = withdrawn;
            m.turn = turn;
            m.yields = yields;
            ends.emplace(id, std::make_pair(from, to));
        }
        hasOut.insert(from);
        hasIn.insert(to);
        if (kind == MovementKind::Continue) continueIn.insert(to);
        return id;
    }

    DerivedJunction& junction_;
    const std::vector<std::uint64_t>& incidences_;
};

void AddConflict(JunctionBuilder& jb, const MovementId a, const MovementId b) {
    if (a == b || !a || !b) return;
    jb.conflicts.insert(a < b ? std::make_pair(a, b) : std::make_pair(b, a));
}

// ---------------------------------------------------------------- road rules (JUNCTION_ROUND.md C1.4)

// The lateral offset of `point` across the receiving road, from `origin` (managed_junction.cpp:1420-1424);
// `t` is the receiving approach's normalised outward direction.
[[nodiscard]] float AcrossOf(const Vec3 t, const Vec3 point, const Vec3 origin) noexcept {
    return -(point.x - origin.x) * t.z + (point.z - origin.z) * t.x;
}

// The direction a port's traffic moves along (managed_junction.cpp:1441-1448): against the outward direction when it
// arrives, along it when it departs; none for a two-way or closed lane.
[[nodiscard]] std::optional<Vec3> TravelDirection(const DerivedApproach& approach, const DerivedPort& port) noexcept {
    const bool in = CanArrive(port.travel);
    const bool out = CanDepart(port.travel);
    if (in == out) return std::nullopt;
    const Vec3 t = Unit(approach.outward);
    if (PlanDot(t, t) < 0.5f) return std::nullopt;
    return in ? t * -1.0f : t;
}

// ManagedJunctionOpeningHalfWidth (managed_junction.cpp:1391-1410): the half of a branch's projected mouth on the
// receiving road, capped at ROAD_JUNCTION_MOUTH_MAX_WIDTH_FACTOR x the width.
[[nodiscard]] float OpeningHalfWidth(const DerivedApproach& branch, const DerivedApproach& receiving, const Constants& k) noexcept {
    float width{};
    for (const DerivedPort& p : branch.ports)
        if (CapsOf(p.categories) & kVehicleBits) width += p.widthMeters;
    if (width <= 0.0f)
        for (const DerivedPort& p : branch.ports) width += p.widthMeters;
    for (const DerivedDivider& d : branch.dividers) width += d.widthMeters;
    const Vec3 a = branch.outward;
    const Vec3 b = receiving.outward;
    const float length = std::hypot(a.x, a.z) * std::hypot(b.x, b.z);
    const float sine = length > 0.0f ? std::abs(a.x * b.z - a.z * b.x) / length : 0.0f;
    return std::min(0.5f * k.mouthWidthFactor * width / std::max(0.0001f, sine), k.mouthMaxWidthFactor * width);
}

// ManagedJunctionDividerOpening (managed_junction.cpp:1603-1637): a closed divider is open where the mouths of two
// branches on opposite sides overlap along it. Only whether it is open matters here. Every arm off the host pair is a
// mouth: the second T of a cross grows into the Side junction as an End arm (Grow, decision_store.cpp), and counting
// Branch arms only kept the median closed for good (live J6, 2026-10-20). Footpath arms carry no vehicle bit.
[[nodiscard]] bool DividerOpen(const JunctionBuilder& jb, const Constants& k, const DerivedApproach& receiving,
    const DerivedDivider& divider) {
    const auto permitted = static_cast<std::uint8_t>(CapsOf(IntersectWild(divider.crossing, divider.allowedCrossing)) & kVehicleBits);
    if (!permitted || !jb.source) return false;
    struct Mouth final {
        float side{}, begin{}, end{};
        std::uint8_t capabilities{};
    };
    std::vector<Mouth> mouths;
    const Vec3 through = Unit(receiving.outward);
    const auto& approaches = jb.Approaches();
    for (std::size_t i = 0; i < approaches.size() && i < jb.source->arms.size(); ++i) {
        const ArmKind kind = jb.source->arms[i].kind;
        if (kind != ArmKind::Branch && kind != ArmKind::End) continue;
        const DerivedApproach& branch = approaches[i];
        std::uint8_t capabilities = 0;
        for (const DerivedPort& p : branch.ports) capabilities |= static_cast<std::uint8_t>(CapsOf(p.categories) & permitted);
        if (!capabilities) continue;
        const Vec3 tangent = Unit(branch.outward);
        const float side = -tangent.x * through.z + tangent.z * through.x;
        // T tail (user 2026-10-27): branch.origin may lie inside the host strip (the mouth sits at the host edge).
        const float position = AcrossOf(through, branch.origin, divider.position);
        if (std::abs(side) < 0.0001f || side * position <= 0.0f) continue;
        const Vec3 delta = branch.origin - divider.position;
        const float center = delta.x * through.x + delta.z * through.z -
            position * (tangent.x * through.x + tangent.z * through.z) / side;
        const float half = OpeningHalfWidth(branch, receiving, k);
        mouths.push_back(Mouth{side, center - half, center + half, capabilities});
    }
    for (const Mouth& a : mouths) {
        for (const Mouth& b : mouths) {
            if (a.side * b.side >= 0.0f || !(a.capabilities & b.capabilities)) continue;
            const float begin = std::max(a.begin, b.begin);
            const float end = std::min(a.end, b.end);
            if (end - begin > 0.01f) return true;
        }
    }
    return false;
}

// OpposingCrossingCapabilities (managed_junction.cpp:1436-1509): the capability bits a movement loses because it
// crosses receiving-road lanes that travel against the lane it belongs to and whose crossing lists forbid its
// categories (CROSSING NONE on bridge and tunnel lanes; user rule 2026-10-07).
[[nodiscard]] std::uint8_t OpposingBlocked(const JunctionBuilder& jb, const DerivedApproach& receiving, const PortRef from,
    const PortRef to) {
    if (!jb.source) return 0;
    const DerivedPort& fp = jb.Port(from);
    const DerivedPort& tp = jb.Port(to);
    const DerivedApproach& fromApproach = jb.Approaches()[from.arm];
    const DerivedApproach& toApproach = jb.Approaches()[to.arm];
    const Vec3 t = Unit(receiving.outward);
    const auto lateral = [&](const DerivedPort& p) { return AcrossOf(t, p.position, receiving.origin); };
    const auto dot = [](const Vec3 l, const Vec3 r) { return l.x * r.x + l.z * r.z; };
    const bool fromRoad = jb.source->arms[from.arm].kind != ArmKind::Branch;
    const bool toRoad = jb.source->arms[to.arm].kind != ArmKind::Branch;
    // The road-lane end whose direction defines "own carriageway".
    const DerivedApproach* ownApproach{};
    const DerivedPort* own{};
    float low{}, high{};
    bool includeHigh{};
    const float a = lateral(fp);
    const float b = lateral(tp);
    if (fromRoad && toRoad) {
        const auto tf = TravelDirection(fromApproach, fp);
        const auto tt = TravelDirection(toApproach, tp);
        if (!tf || !tt || dot(*tf, *tt) >= 0.0f) return 0;   // same direction: a lane change at most
        ownApproach = &fromApproach;
        own = &fp;
        low = std::min(a, b);
        high = std::max(a, b);
        includeHigh = true;
    } else if (fromRoad != toRoad) {
        ownApproach = fromRoad ? &fromApproach : &toApproach;
        own = fromRoad ? &fp : &tp;
        low = std::min(a, b);
        high = std::max(a, b);
    } else {
        low = std::min(a, b);
        high = std::max(a, b);
    }
    std::optional<Vec3> ownTravel;
    if (own) {
        ownTravel = TravelDirection(*ownApproach, *own);
        if (!ownTravel) return 0;
    }
    const float ownLateral = own ? lateral(*own) : 0.0f;
    constexpr float Tolerance = 0.05f;
    const std::vector<CategoryId> movementCategories = IntersectWild(fp.categories, tp.categories);
    std::uint8_t blocked = 0;
    for (const DerivedPort& q : receiving.ports) {
        // No authored crossing value at all (synthetic content): no rule to read. Real lanes always carry one (ALL by
        // default, NONE on bridges).
        const std::uint8_t qCaps = CapsOf(q.categories);
        if (!(qCaps & kVehicleBits) || q.crossing.empty()) continue;
        const float x = lateral(q);
        if (!std::isfinite(x)) continue;
        const bool atOwnEnd = own && std::abs(x - ownLateral) <= Tolerance;
        const bool between = x > low + Tolerance && x < high - Tolerance;
        // A U-turn ends in the opposite lane itself: that lane is crossed into.
        const bool end = includeHigh && !atOwnEnd && (std::abs(x - a) <= Tolerance || std::abs(x - b) <= Tolerance);
        if (!between && !end) continue;
        if (own) {
            const auto tq = TravelDirection(receiving, q);
            if (!tq || dot(*tq, *ownTravel) >= 0.0f) continue;
        }
        // The movement's categories against the lane's crossing permission (ALL = unrestricted; NONE matches no
        // category). Only when none of them may cross is the movement's vehicle capability withdrawn, and only for the
        // vehicle kinds the crossed lane itself carries.
        if (!IntersectWild(movementCategories, IntersectWild(q.crossing, q.allowedCrossing)).empty()) continue;
        blocked |= static_cast<std::uint8_t>(kVehicleBits & qCaps);
    }
    return blocked;
}

Permission Permitted(const JunctionBuilder& jb, const RoadRules& rules, const PortRef from, const PortRef to) {
    const DerivedPort& a = jb.Port(from);
    const DerivedPort& b = jb.Port(to);
    Permission p;
    const auto caps = static_cast<std::uint8_t>(CapsOf(a.categories) & CapsOf(b.categories));
    p.supported = IntersectWild(a.categories, b.categories);
    p.allowed = IntersectWild(a.allowed, b.allowed);
    // With no receiving road there is no divider or opposing rule, as before (managed_junction.cpp:1533).
    if (!rules.receiving || !rules.constants || *rules.receiving >= jb.Approaches().size()) {
        p.capabilities = caps;
        return p;
    }
    const DerivedApproach& receiving = jb.Approaches()[*rules.receiving];
    const Vec3 t = Unit(receiving.outward);
    for (const DerivedDivider& divider : receiving.dividers) {
        if (AcrossOf(t, a.position, divider.position) * AcrossOf(t, b.position, divider.position) >= -0.0001f) continue;
        // Crossing permissions apply to pedestrians as well as vehicles.
        std::uint8_t keep = CapsOf(IntersectWild(divider.crossing, divider.allowedCrossing));
        if (!DividerOpen(jb, *rules.constants, receiving, divider)) keep &= static_cast<std::uint8_t>(~kVehicleBits);
        p.withdrawn |= static_cast<std::uint8_t>(caps & ~keep);
        // Preserve the registry's category restrictions as well as the broad capability bits (:1836-1837).
        p.supported = IntersectWild(p.supported, divider.crossing);
        p.allowed = IntersectWild(p.allowed, divider.allowedCrossing);
    }
    p.withdrawn |= static_cast<std::uint8_t>(caps & OpposingBlocked(jb, receiving, from, to));
    p.capabilities = static_cast<std::uint8_t>(caps & ~p.withdrawn);
    return p;
}

// ---------------------------------------------------------------- through pairing (TransitionOverlap)

// Unused ports of one arm in one group, ordered across the pair's lateral axis.
[[nodiscard]] std::vector<std::uint32_t> LateralOrder(const JunctionBuilder& jb, const std::uint32_t arm,
    const bool traffic, const Vec3 origin, const Vec3 lateral) {
    std::vector<std::uint32_t> order;
    const auto& ports = jb.Approaches()[arm].ports;
    for (std::size_t k = 0; k < ports.size(); ++k) {
        const DerivedPort& port = ports[k];
        if (jb.used.contains(PortRef{arm, static_cast<std::uint32_t>(k)})) continue;
        if (traffic ? !IsTraffic(port.kind) : port.kind != LaneKind::Pedestrian) continue;
        order.push_back(static_cast<std::uint32_t>(k));
    }
    std::stable_sort(order.begin(), order.end(), [&](const std::uint32_t a, const std::uint32_t b) {
        const float ka = KeyOrMax(PlanDot(ports[a].position - origin, lateral));
        const float kb = KeyOrMax(PlanDot(ports[b].position - origin, lateral));
        if (ka != kb) return ka < kb;
        return ports[a].laneIndex < ports[b].laneIndex;
    });
    return order;
}

// The TransitionOverlap rule (managed_junction.cpp:335-369) on plain types:
// a monotonic one-to-one matching of overlapping physical strips; most pairs,
// then (within kOverlapTieMeters) most pairs able to carry traffic in either
// direction, then the shortest total distance.
[[nodiscard]] IndexPairs OverlapStrips(const std::vector<const DerivedPort*>& x,
    const std::vector<const DerivedPort*>& y, const Vec3 lateral) {
    struct Match final {
        IndexPairs pairs;
        double distance{};
        std::size_t directed{};
    };
    const auto better = [](const Match& a, const Match& b) {
        if (a.pairs.size() != b.pairs.size()) return a.pairs.size() > b.pairs.size();
        if (std::abs(a.distance - b.distance) <= kOverlapTieMeters && a.directed != b.directed)
            return a.directed > b.directed;
        return a.distance < b.distance;
    };
    std::vector<std::vector<Match>> table(x.size() + 1, std::vector<Match>(y.size() + 1));
    for (std::size_t i = 1; i <= x.size(); ++i) {
        for (std::size_t j = 1; j <= y.size(); ++j) {
            Match best = table[i - 1][j];
            if (better(table[i][j - 1], best)) best = table[i][j - 1];
            const DerivedPort& a = *x[i - 1];
            const DerivedPort& b = *y[j - 1];
            const Vec3 delta = a.position - b.position;
            const float across = std::abs(delta.x * lateral.x + delta.z * lateral.z);
            if (Shares(a.categories, b.categories) && across < (a.widthMeters + b.widthMeters) * 0.5f - 0.001f) {
                Match candidate = table[i - 1][j - 1];
                candidate.pairs.emplace_back(i - 1, j - 1);
                candidate.distance += Distance3(a.position, b.position);
                const bool directed = (CanArrive(a.travel) && CanDepart(b.travel)) ||
                    (CanArrive(b.travel) && CanDepart(a.travel));
                candidate.directed += directed ? 1u : 0u;
                if (better(candidate, best)) best = std::move(candidate);
            }
            table[i][j] = std::move(best);
        }
    }
    return std::move(table[x.size()][y.size()].pairs);
}

// Pedestrian strips: best index shift of the two ordered groups (ShiftAlign,
// managed_junction.cpp:265-308): most compatible pairs, then shortest distance.
[[nodiscard]] IndexPairs ShiftAlign(const std::vector<const DerivedPort*>& x, const std::vector<const DerivedPort*>& y) {
    IndexPairs best;
    double bestDistance = std::numeric_limits<double>::infinity();
    const auto n = static_cast<std::ptrdiff_t>(x.size());
    const auto m = static_cast<std::ptrdiff_t>(y.size());
    for (std::ptrdiff_t shift = -m + 1; shift < n; ++shift) {
        IndexPairs candidate;
        double distance{};
        for (std::ptrdiff_t xi = 0; xi < n; ++xi) {
            const std::ptrdiff_t yi = xi - shift;
            if (yi < 0 || yi >= m) continue;
            const DerivedPort& a = *x[static_cast<std::size_t>(xi)];
            const DerivedPort& b = *y[static_cast<std::size_t>(yi)];
            if (!Shares(a.categories, b.categories)) continue;
            candidate.emplace_back(static_cast<std::size_t>(xi), static_cast<std::size_t>(yi));
            distance += Distance3(a.position, b.position);
        }
        const bool better = candidate.size() > best.size() ||
            (candidate.size() == best.size() && !candidate.empty() && distance < bestDistance);
        if (better) {
            best = std::move(candidate);
            bestDistance = distance;
        }
    }
    return best;
}

void PairArms(JunctionBuilder& jb, const std::uint32_t first, const std::uint32_t second) {
    const DerivedApproach& a = jb.Approaches()[first];
    const DerivedApproach& b = jb.Approaches()[second];
    const Vec3 lateral = LateralOf(a.outward);
    for (const bool traffic : {true, false}) {
        const auto xi = LateralOrder(jb, first, traffic, a.origin, lateral);
        const auto yi = LateralOrder(jb, second, traffic, a.origin, lateral);
        std::vector<const DerivedPort*> x;
        std::vector<const DerivedPort*> y;
        x.reserve(xi.size());
        y.reserve(yi.size());
        for (const auto k : xi) x.push_back(&a.ports[k]);
        for (const auto k : yi) y.push_back(&b.ports[k]);
        const IndexPairs pairs = traffic ? OverlapStrips(x, y, lateral) : ShiftAlign(x, y);
        const MovementKind kind = traffic ? MovementKind::Continue : MovementKind::Pedestrian;
        for (const auto& [i, j] : pairs) {
            const PortRef p{first, xi[i]};
            const PortRef q{second, yi[j]};
            jb.used.insert(p);
            jb.used.insert(q);
            const bool forward = jb.Emit(p, q, kind, false) != 0;
            const bool backward = jb.Emit(q, p, kind, false) != 0;
            if (traffic && !forward && !backward) {   // DM-12: direction conflict
                jb.conflictStrip.insert(p);
                jb.conflictStrip.insert(q);
            }
        }
    }
}

[[nodiscard]] ArmPair Ordered(const std::uint32_t a, const std::uint32_t b) noexcept {
    return a < b ? ArmPair{a, b} : ArmPair{b, a};
}

// Stored pairings first (undirected physical correspondences). Each valid
// pairing adds its arm pair to the overlap set. Pairings that no longer fit
// are skipped and counted (AN6).
void ApplyPairings(JunctionBuilder& jb, const Junction& junction, std::vector<ArmPair>& armPairs) {
    const auto n = jb.Approaches().size();
    for (const LanePairing& pairing : junction.pairings) {
        if (pairing.firstArm >= n || pairing.secondArm >= n || pairing.firstArm == pairing.secondArm) {
            ++jb.ignored;
            continue;
        }
        const auto p = FindPort(jb.Approaches()[pairing.firstArm], pairing.firstLane);
        const auto q = FindPort(jb.Approaches()[pairing.secondArm], pairing.secondLane);
        if (!p || !q) {
            ++jb.ignored;
            continue;
        }
        const PortRef pr{pairing.firstArm, *p};
        const PortRef qr{pairing.secondArm, *q};
        const DerivedPort& a = jb.Port(pr);
        const DerivedPort& b = jb.Port(qr);
        const bool traffic = IsTraffic(a.kind) && IsTraffic(b.kind);
        const bool walk = a.kind == LaneKind::Pedestrian && b.kind == LaneKind::Pedestrian;
        if ((!traffic && !walk) || jb.used.contains(pr) || jb.used.contains(qr)) {
            ++jb.ignored;
            continue;
        }
        const MovementKind kind = traffic ? MovementKind::Continue : MovementKind::Pedestrian;
        const bool forward = jb.Emit(pr, qr, kind, false) != 0;
        const bool backward = jb.Emit(qr, pr, kind, false) != 0;
        if (!forward && !backward) {
            ++jb.ignored;
            continue;
        }
        jb.used.insert(pr);
        jb.used.insert(qr);
        const ArmPair pair = Ordered(pairing.firstArm, pairing.secondArm);
        if (std::find(armPairs.begin(), armPairs.end(), pair) == armPairs.end()) armPairs.push_back(pair);
    }
}

[[nodiscard]] std::optional<PortRef> NearestDeparting(const JunctionBuilder& jb, const PortRef from,
    const std::set<std::uint32_t>& arms, const bool survivingOnly) {
    const DerivedPort& p = jb.Port(from);
    std::optional<PortRef> best;
    float bestDistance = std::numeric_limits<float>::infinity();
    for (const std::uint32_t arm : arms) {
        if (arm == from.arm) continue;
        const auto& ports = jb.Approaches()[arm].ports;
        for (std::size_t k = 0; k < ports.size(); ++k) {
            const PortRef to{arm, static_cast<std::uint32_t>(k)};
            const DerivedPort& q = ports[k];
            if (!IsTraffic(q.kind) || !CanDepart(q.travel) || !Shares(p.categories, q.categories)) continue;
            if (survivingOnly && !jb.continueIn.contains(to)) continue;
            const float d = Distance3(p.position, q.position);
            if (d < bestDistance) {
                best = to;
                bestDistance = d;
            }
        }
    }
    return best;
}

// OD-21: a same-direction arriving lane left without a continuation merges
// into the nearest surviving lane of its partner arms (yield, zipper). With
// anyArmFallback (Through, ThroughPartition) every arm takes part: an arm in
// no pair, or without a compatible partner lane, uses every other arm (I15).
// The fallback also serves a wrong-direction lane (a head-on join, or a
// partition road flipped against its socket, whose stored pairing then
// carries no movement) and may pick an arm that leaves on the lane's own
// side: a U-turn at the junction point. U-turns are allowed when a valid lane
// back exists (user 2026-10-13), and every target here is one:
// NearestDeparting offers only traffic lanes that leave the junction and
// share a category, and Emit checks travel and category again. A lane with no
// such lane on any other arm gets no movement and Finish marks it dead
// (DM-12: wrong-direction connections are never refused, dead lanes are
// marked instead).
void MergeLeftovers(JunctionBuilder& jb, const std::vector<ArmPair>& armPairs, const bool anyArmFallback) {
    std::map<std::uint32_t, std::set<std::uint32_t>> partners;
    for (const auto& [a, b] : armPairs) {
        partners[a].insert(b);
        partners[b].insert(a);
    }
    std::set<std::uint32_t> everyArm;
    for (std::size_t arm = 0; arm < jb.Approaches().size(); ++arm) everyArm.insert(static_cast<std::uint32_t>(arm));
    if (anyArmFallback)
        for (const std::uint32_t arm : everyArm)
            if (!partners.contains(arm)) partners.emplace(arm, everyArm);
    for (const auto& [arm, others] : partners) {
        const auto& ports = jb.Approaches()[arm].ports;
        for (std::size_t k = 0; k < ports.size(); ++k) {
            const PortRef from{arm, static_cast<std::uint32_t>(k)};
            if (!IsTraffic(ports[k].kind) || !CanArrive(ports[k].travel) || jb.hasOut.contains(from)) continue;
            auto target = NearestDeparting(jb, from, others, true);
            if (!target) target = NearestDeparting(jb, from, others, false);
            if (!target && anyArmFallback) target = NearestDeparting(jb, from, everyArm, true);
            if (!target && anyArmFallback) target = NearestDeparting(jb, from, everyArm, false);
            if (target && jb.Emit(from, *target, MovementKind::Merge, true)) jb.zipper = true;
        }
    }
}

void PairAndMerge(JunctionBuilder& jb, const Junction& junction, std::vector<ArmPair> armPairs, const bool anyArmFallback) {
    ApplyPairings(jb, junction, armPairs);
    for (const auto& [a, b] : armPairs) PairArms(jb, a, b);
    MergeLeftovers(jb, armPairs, anyArmFallback);
}

// ---------------------------------------------------------------- class rules

[[nodiscard]] std::optional<ArmPair> ValidThrough(const Junction& junction, std::uint32_t& ignored) noexcept {
    if (!junction.through) return std::nullopt;
    const ThroughPair& t = *junction.through;
    const auto n = junction.arms.size();
    if (t.first < n && t.second < n && t.first != t.second) return Ordered(t.first, t.second);
    ++ignored;
    return std::nullopt;
}

[[nodiscard]] std::optional<ArmPair> HostPairByKind(const Junction& junction) noexcept {
    std::optional<std::uint32_t> before;
    std::optional<std::uint32_t> after;
    for (std::size_t i = 0; i < junction.arms.size(); ++i) {
        const ArmKind kind = junction.arms[i].kind;
        if (kind == ArmKind::HostBefore && !before) before = static_cast<std::uint32_t>(i);
        if (kind == ArmKind::HostAfter && !after) after = static_cast<std::uint32_t>(i);
    }
    if (!before || !after) return std::nullopt;
    return Ordered(*before, *after);
}

[[nodiscard]] int SignBeyond(const float value, const float tolerance) noexcept {
    return value > tolerance ? 1 : value < -tolerance ? -1 : 0;
}

// G10: the port sides of a Side, LaneMerge or FootpathCrossing junction whose host pair (the
// through pair, else HostBefore/HostAfter) has a bridge road (Road::structure kind Bridge);
// nullopt otherwise. Host ports: their own offset across the host at their arm's origin (the
// second arm's lateral turned to the first's orientation). Other arms: their origin's side, or
// their outward direction's when the origin is on the centreline (LaneMergeBranches' rule).
[[nodiscard]] std::optional<CentrelineSides> BridgeSides(const Junction& junction, const NetworkDecisions& decisions,
    const std::vector<DerivedApproach>& approaches) {
    const JunctionClass c = junction.junctionClass;
    if (c != JunctionClass::Side && c != JunctionClass::LaneMerge && c != JunctionClass::FootpathCrossing)
        return std::nullopt;
    std::uint32_t ignored{};   // ApplyClassRule counts an invalid through pair
    auto host = ValidThrough(junction, ignored);
    if (!host) host = HostPairByKind(junction);
    if (!host || host->first >= approaches.size() || host->second >= approaches.size()) return std::nullopt;
    const auto bridge = [&](const std::uint32_t arm) {
        const Road* road = FindRoad(decisions, junction.arms[arm].road);
        return road && road->structure && road->structure->kind == StructureKind::Bridge;
    };
    if (!bridge(host->first) && !bridge(host->second)) return std::nullopt;
    CentrelineSides sides;
    sides.hostFirst = host->first;
    sides.hostSecond = host->second;
    const DerivedApproach& first = approaches[host->first];
    const DerivedApproach& second = approaches[host->second];
    const Vec3 lateralFirst = LateralOf(first.outward);
    const Vec3 lateralSecond = LateralOf(second.outward * -1.0f);
    sides.portSide.resize(approaches.size());
    for (std::size_t a = 0; a < approaches.size(); ++a) {
        const DerivedApproach& approach = approaches[a];
        auto& out = sides.portSide[a];
        out.assign(approach.ports.size(), 0);
        if (a == host->first || a == host->second) {
            const DerivedApproach& end = a == host->first ? first : second;
            const Vec3 lateral = a == host->first ? lateralFirst : lateralSecond;
            for (std::size_t k = 0; k < approach.ports.size(); ++k)
                out[k] = SignBeyond(PlanDot(approach.ports[k].position - end.origin, lateral), kRampSideMeters);
            continue;
        }
        int side = SignBeyond(PlanDot(approach.origin - first.origin, lateralFirst), kRampSideMeters);
        if (side == 0) side = SignBeyond(PlanDot(approach.outward, lateralFirst), kRampSideSine);
        std::fill(out.begin(), out.end(), side);
    }
    return sides;
}

// The traffic port of one approach with the smallest key (ties within
// kLaneOrderTolerance keep the lower port index); lanes without a travel
// direction carry nothing and take no part.
template <class Key>
[[nodiscard]] std::optional<std::uint32_t> LowestTrafficPort(const DerivedApproach& approach, Key key) {
    std::optional<std::uint32_t> best;
    float bestKey = 0.0f;
    for (std::size_t k = 0; k < approach.ports.size(); ++k) {
        const DerivedPort& port = approach.ports[k];
        if (!IsTraffic(port.kind) || port.travel == LaneTravel::None) continue;
        const float value = key(port);
        if (!std::isfinite(value)) continue;
        if (!best || value < bestKey - kLaneOrderTolerance) {
            best = static_cast<std::uint32_t>(k);
            bestKey = value;
        }
    }
    return best;
}

// Lane merge (§3.3.6 last row, lane-merge-design, DM-12; user rules). The
// ramp meets only the host end most nearly opposite its outward direction
// (ParallelBranchHost, managed_junction.cpp:198-214), and only that end's
// adjacent host lane: the outermost host traffic lane on the ramp's side (the
// outer lane of that carriageway). The ramp lane nearest the host joins it
// (LaneMergeJoin, yields) or leaves it (LaneMergeSplit), whichever the
// current directions give: the stored LaneMerge class is decided once at
// placement, so after a direction flip it stays a lane-merge join and follows
// the new direction. A ramp lane running against the adjacent host lane
// (wrong way) gets no movement and is dead, i.e. unreachable and drawn with
// dead-lane markings. The other host end, other host lanes and the host
// through lanes are never used here: no hairpin, nothing crosses the
// carriageway. Every other ramp lane is dead.
void LaneMergeBranches(JunctionBuilder& jb, const Junction& junction, const ArmPair host) {
    const auto& approaches = jb.Approaches();
    for (std::size_t index = 0; index < junction.arms.size(); ++index) {
        const auto b = static_cast<std::uint32_t>(index);
        const Arm& arm = junction.arms[index];
        if (arm.kind != ArmKind::Branch || !arm.laneMerge || b == host.first || b == host.second) continue;
        const DerivedApproach& branch = approaches[b];
        const float s1 = -PlanDot(branch.outward, approaches[host.first].outward);
        const float s2 = -PlanDot(branch.outward, approaches[host.second].outward);
        const std::uint32_t hostArm = s2 > s1 ? host.second : host.first;
        const DerivedApproach& hostEnd = approaches[hostArm];
        const Vec3 lateral = LateralOf(hostEnd.outward);
        // The ramp's side of the host: from its end point, or from its outward
        // direction when it ends on the host centreline (one-lane host socket).
        float side = PlanDot(branch.origin - hostEnd.origin, lateral);
        if (!(std::abs(side) > kRampSideMeters)) side = PlanDot(branch.outward, lateral);
        const float sign = side > kRampSideSine ? 1.0f : side < -kRampSideSine ? -1.0f : 0.0f;
        const auto across = [&](const DerivedPort& port) { return sign * PlanDot(port.position - hostEnd.origin, lateral); };

        // Without a side (a ramp along the host axis) the nearest lanes stand in.
        const auto adjacent = LowestTrafficPort(hostEnd, [&](const DerivedPort& port) {
            return sign != 0.0f ? -across(port) : Distance3(port.position, branch.origin);
        });
        std::optional<std::uint32_t> inner;
        if (adjacent) {
            const DerivedPort& target = hostEnd.ports[*adjacent];
            inner = LowestTrafficPort(branch, [&](const DerivedPort& port) {
                return sign != 0.0f ? across(port) : Distance3(port.position, target.position);
            });
        }
        bool reached = false;
        if (adjacent && inner) {
            const PortRef branchRef{b, *inner};
            const PortRef hostRef{hostArm, *adjacent};
            // Emit refuses a wrong-way pair (travel) and a pair without a common category.
            if (jb.Emit(branchRef, hostRef, MovementKind::LaneMergeJoin, true)) reached = true;
            if (const MovementId split = jb.Emit(hostRef, branchRef, MovementKind::LaneMergeSplit, false)) {
                reached = true;
                // JUNCTION_ROUND.md C1.7: the split is a turn arrow toward the ramp's side; the driver's left of the
                // host's arriving direction (-outward) is LateralOf(outward), the side `sign` was measured along
                // (managed_junction.cpp:1997-2016: side >= 0 is Left).
                jb.movements.at(split).turn = sign >= 0.0f ? TurnLabel::Left : TurnLabel::Right;
            }
        }
        for (std::size_t k = 0; k < branch.ports.size(); ++k)
            if (!reached || !inner || k != *inner) jb.deadMarked.insert(PortRef{b, static_cast<std::uint32_t>(k)});
    }
}

// JUNCTION_ROUND.md C1.10, the former adapter rule (CrossingCategories) moved here: the categories of a derived
// Crossing (footpath port to footpath port, or footpath port to a host pedestrian port), as the native crossing builds
// them (managed_junction.cpp:1994-2011): the two ends' categories and `allowed`, limited by the lanes the walk passes
// over. A crossed lane is a port or divider of a road (not footpath) approach lying laterally strictly between the two
// ends; it admits its crossing list plus what travels along it (a pedestrian walks over the near sidewalk to the far
// one). The ends' own crossing lists are not used: a sidewalk's `$CROSSING SERVICE_VEHICLES` says what may cross the
// sidewalk, not what may walk from it.
// Returns true when the walk passes over at least one road port or divider (FOOTPATH_ROUND W4.2): only then does the
// crossing conflict with the host's vehicle movements; a same-side walk-on crosses no traffic.
bool NarrowFootpathCrossing(JunctionBuilder& jb, const MovementId id) {
    bool crossed = false;
    const auto& [fromRef, toRef] = jb.ends.at(id);
    const DerivedPort& from = jb.Port(fromRef);
    const DerivedPort& to = jb.Port(toRef);
    std::vector<CategoryId> supported = IntersectWild(from.categories, to.categories);
    std::vector<CategoryId> allowed = IntersectWild(from.allowed, to.allowed);
    const auto joined = [](std::vector<CategoryId> a, const std::vector<CategoryId>& b) {
        a.insert(a.end(), b.begin(), b.end());
        return SortedUnique(std::move(a));
    };
    const auto& approaches = jb.Approaches();
    for (std::size_t a = 0; a < approaches.size() && jb.source && a < jb.source->arms.size(); ++a) {
        const Road* road = jb.decisions ? FindRoad(*jb.decisions, jb.source->arms[a].road) : nullptr;
        if (road && road->family == RoadFamily::Footpath) continue;
        const Vec3 t = Unit(approaches[a].outward);
        if (t.x == 0.0f && t.z == 0.0f) continue;
        const auto between = [&](const Vec3 lane) {
            return AcrossOf(t, from.position, lane) * AcrossOf(t, to.position, lane) < -0.0001f;
        };
        for (const DerivedPort& port : approaches[a].ports) {
            if (!between(port.position)) continue;
            crossed = true;
            supported = IntersectWild(supported, joined(port.crossing, port.categories));
            allowed = IntersectWild(allowed, joined(port.allowedCrossing, port.allowed));
        }
        for (const DerivedDivider& divider : approaches[a].dividers) {
            if (!between(divider.position)) continue;
            crossed = true;
            supported = IntersectWild(supported, divider.crossing);
            allowed = IntersectWild(allowed, divider.allowedCrossing);
        }
    }
    DerivedMovement& m = jb.movements.at(id);
    m.categories = std::move(supported);
    m.allowed = std::move(allowed);
    return crossed;
}

// OD-3a: Crossing between footpath ports of different arms and between
// footpath ports and host pedestrian ports; each Crossing conflicts with
// every vehicle movement of the host pair.
void FootpathCrossings(JunctionBuilder& jb, const Junction& junction, const ArmPair host) {
    const auto& approaches = jb.Approaches();
    std::vector<std::uint32_t> footArms;
    for (std::size_t i = 0; i < junction.arms.size(); ++i) {
        const auto arm = static_cast<std::uint32_t>(i);
        if (junction.arms[i].kind == ArmKind::Footpath && arm != host.first && arm != host.second) footArms.push_back(arm);
    }
    std::vector<MovementId> vehicle;
    for (const auto& [id, m] : jb.movements) {
        const bool between = (m.fromArm == host.first && m.toArm == host.second) ||
            (m.fromArm == host.second && m.toArm == host.first);
        if (between && IsTraffic(jb.Port(jb.ends.at(id).first).kind)) vehicle.push_back(id);
    }
    std::vector<MovementId> crossings;
    // FOOTPATH_ROUND W4.2: a pedestrian lane arm (a Footpath arm with sourceLane, ending on the host's outer pedestrian
    // lane) conflicts with the host's traffic only when its walk passes a road port or divider; a walk between
    // hub-centred footpaths and sidewalks keeps OD-3a (every crossing conflicts), as before.
    const auto laneArm = [&](const PortRef ref) {
        return junction.arms[ref.arm].kind == ArmKind::Footpath && junction.arms[ref.arm].sourceLane != NoLane;
    };
    const auto emit = [&](const PortRef from, const PortRef to) {
        if (const MovementId id = jb.Emit(from, to, MovementKind::Crossing, false)) {
            const bool crossed = NarrowFootpathCrossing(jb, id);   // C1.10
            if (crossed || (!laneArm(from) && !laneArm(to))) crossings.push_back(id);
        }
    };
    const std::uint32_t hosts[] = {host.first, host.second};
    for (const std::uint32_t f : footArms) {
        for (std::size_t p = 0; p < approaches[f].ports.size(); ++p) {
            const PortRef from{f, static_cast<std::uint32_t>(p)};
            if (!CanArrive(jb.Port(from).travel)) continue;
            for (const std::uint32_t g : footArms) {
                if (g == f) continue;
                for (std::size_t q = 0; q < approaches[g].ports.size(); ++q) emit(from, PortRef{g, static_cast<std::uint32_t>(q)});
            }
            for (const std::uint32_t h : hosts)
                for (std::size_t q = 0; q < approaches[h].ports.size(); ++q)
                    if (approaches[h].ports[q].kind == LaneKind::Pedestrian) emit(from, PortRef{h, static_cast<std::uint32_t>(q)});
        }
    }
    for (const std::uint32_t h : hosts) {
        for (std::size_t p = 0; p < approaches[h].ports.size(); ++p) {
            const DerivedPort& port = approaches[h].ports[p];
            if (port.kind != LaneKind::Pedestrian || !CanArrive(port.travel)) continue;
            for (const std::uint32_t f : footArms)
                for (std::size_t q = 0; q < approaches[f].ports.size(); ++q)
                    emit(PortRef{h, static_cast<std::uint32_t>(p)}, PortRef{f, static_cast<std::uint32_t>(q)});
        }
    }
    for (const MovementId c : crossings)
        for (const MovementId v : vehicle) AddConflict(jb, c, v);
}

// P7 (P7_CONTRACT.md §2 item 5, DM-12): a DeadEnd with Footpath arms. Pedestrian
// movements both ways between each Footpath arm's pedestrian ports and the road arm's,
// and between Footpath arms; each one conflicts with the end's U-turn movements
// (DeadEndUTurns runs first). The vehicle rules of the end are unchanged.
void DeadEndFootpaths(JunctionBuilder& jb, const Junction& junction) {
    const auto& approaches = jb.Approaches();
    std::vector<MovementId> walks;
    for (std::size_t a = 0; a < approaches.size(); ++a) {
        for (std::size_t b = 0; b < approaches.size(); ++b) {
            if (a == b) continue;
            if (junction.arms[a].kind != ArmKind::Footpath && junction.arms[b].kind != ArmKind::Footpath) continue;
            for (std::size_t p = 0; p < approaches[a].ports.size(); ++p) {
                if (approaches[a].ports[p].kind != LaneKind::Pedestrian) continue;
                for (std::size_t q = 0; q < approaches[b].ports.size(); ++q) {
                    if (approaches[b].ports[q].kind != LaneKind::Pedestrian) continue;
                    const MovementId id = jb.Emit(PortRef{static_cast<std::uint32_t>(a), static_cast<std::uint32_t>(p)},
                        PortRef{static_cast<std::uint32_t>(b), static_cast<std::uint32_t>(q)}, MovementKind::Pedestrian, false);
                    if (id) walks.push_back(id);
                }
            }
        }
    }
    std::vector<MovementId> uTurns;
    for (const auto& [id, m] : jb.movements)
        if (m.kind == MovementKind::UTurn) uTurns.push_back(id);
    for (const MovementId w : walks)
        for (const MovementId u : uTurns) AddConflict(jb, w, u);
}

// ---------------------------------------------------------------- U-turns (P10; OD-8, DM-12, I5)

// The traffic ports of one arm that can take part in a U-turn, innermost first (nearest the
// road centre line: |offset along LateralOf(outward)| from the origin, millimetre-quantised,
// ties in port order). Dead-marked ports take no part; a closed lane is never a target.
[[nodiscard]] std::vector<std::uint32_t> UTurnPorts(const JunctionBuilder& jb, const std::uint32_t arm, const bool arriving) {
    const DerivedApproach& approach = jb.Approaches()[arm];
    const Vec3 lateral = LateralOf(approach.outward);
    std::vector<std::pair<std::int64_t, std::uint32_t>> ranked;
    for (std::size_t k = 0; k < approach.ports.size(); ++k) {
        const PortRef ref{arm, static_cast<std::uint32_t>(k)};
        const DerivedPort& port = approach.ports[k];
        if (!IsTraffic(port.kind) || jb.deadMarked.contains(ref)) continue;
        if (arriving ? !CanArrive(port.travel) : (!CanDepart(port.travel) || jb.Closed(ref))) continue;
        const float offset = std::abs(PlanDot(port.position - approach.origin, lateral));
        const std::int64_t key = std::isfinite(offset) ? static_cast<std::int64_t>(std::llround(offset * 1000.0f))
                                                       : std::numeric_limits<std::int64_t>::max();
        ranked.emplace_back(key, static_cast<std::uint32_t>(k));
    }
    std::sort(ranked.begin(), ranked.end());
    std::vector<std::uint32_t> order;
    order.reserve(ranked.size());
    for (const auto& entry : ranked) order.push_back(entry.second);
    return order;
}

// A U-turn from `from` onto the first of `targets` (innermost first) whose access shares a
// category and that EmitUTurn accepts; 0 when none can carry it.
MovementId UTurnOntoInnermost(JunctionBuilder& jb, const PortRef from, const std::vector<std::uint32_t>& targets) {
    for (const std::uint32_t target : targets) {
        const PortRef to{from.arm, target};
        if (!Shares(jb.AccessOf(from), jb.AccessOf(to))) continue;
        if (const MovementId id = jb.EmitUTurn(from, to)) return id;
    }
    return 0;
}

// DeadEnd (OD-8, user 2026-10-14: also at a building door; the entrance attachment is not
// touched): arriving rank i turns onto departing rank min(i, D-1); no departing lane (a
// one-way end) gives none. A rank target that cannot carry it gives way to the innermost
// departing lane that can.
void DeadEndUTurns(JunctionBuilder& jb, const std::uint32_t arm) {
    const std::vector<std::uint32_t> arriving = UTurnPorts(jb, arm, true);
    const std::vector<std::uint32_t> departing = UTurnPorts(jb, arm, false);
    if (departing.empty()) return;
    for (std::size_t i = 0; i < arriving.size(); ++i) {
        const PortRef from{arm, arriving[i]};
        const PortRef ranked{arm, departing[std::min(i, departing.size() - 1)]};
        if (Shares(jb.AccessOf(from), jb.AccessOf(ranked)) && jb.EmitUTurn(from, ranked)) continue;
        UTurnOntoInnermost(jb, from, departing);
    }
}

// A Through or ThroughPartition is a seam where two pieces meet mid-road, not a junction a
// driver would turn at (user 2026-10-14).
[[nodiscard]] constexpr bool IsSeamClass(const JunctionClass c) noexcept {
    return c == JunctionClass::Through || c == JunctionClass::ThroughPartition;
}

// Every other class, after its class rule (user 2026-10-14): at a junction (not a seam) the
// innermost arriving lane of each arm turns onto the innermost departing lane of its own arm
// that can carry it, even when it has other movements. At every class, a seam included, an
// arriving lane that would otherwise have no movement does so too (DM-12: it stays dead when
// no lane back exists).
void ArmUTurns(JunctionBuilder& jb, const JunctionClass junctionClass) {
    const bool innermostRule = !IsSeamClass(junctionClass);
    for (std::size_t a = 0; a < jb.Approaches().size(); ++a) {
        const auto arm = static_cast<std::uint32_t>(a);
        const std::vector<std::uint32_t> arriving = UTurnPorts(jb, arm, true);
        if (arriving.empty()) continue;
        const std::vector<std::uint32_t> departing = UTurnPorts(jb, arm, false);
        if (departing.empty()) continue;
        for (std::size_t i = 0; i < arriving.size(); ++i) {
            const PortRef from{arm, arriving[i]};
            if ((i == 0 && innermostRule) || !jb.hasOut.contains(from)) UTurnOntoInnermost(jb, from, departing);
        }
    }
}

// U-turns that share a to-lane conflict (every class). Elsewhere than at a DeadEnd each
// U-turn also conflicts with every other vehicle movement that leaves or enters its arm and,
// at a FootpathCrossing, with every Crossing.
void UTurnConflicts(JunctionBuilder& jb, const JunctionClass junctionClass) {
    std::vector<MovementId> uTurns;
    for (const auto& [id, m] : jb.movements)
        if (m.kind == MovementKind::UTurn) uTurns.push_back(id);
    if (uTurns.empty()) return;
    for (std::size_t i = 0; i < uTurns.size(); ++i)
        for (std::size_t k = i + 1; k < uTurns.size(); ++k)
            if (jb.ends.at(uTurns[i]).second == jb.ends.at(uTurns[k]).second) AddConflict(jb, uTurns[i], uTurns[k]);
    if (junctionClass == JunctionClass::DeadEnd) return;
    for (const MovementId u : uTurns) {
        const std::uint32_t arm = jb.movements.at(u).fromArm;
        for (const auto& [id, m] : jb.movements) {
            if (id == u) continue;
            const auto& [from, to] = jb.ends.at(id);
            // A zebra of the U-turn's own arm (Side, Intersection; JUNCTION_ROUND.md C2.1) conflicts like a
            // footpath crossing does.
            if (m.kind == MovementKind::Crossing &&
                (junctionClass == JunctionClass::FootpathCrossing || (m.fromArm == arm && m.toArm == arm))) {
                AddConflict(jb, u, id);
                continue;
            }
            if (!IsTraffic(jb.Port(from).kind) || !IsTraffic(jb.Port(to).kind)) continue;
            if (m.fromArm == arm || m.toArm == arm) AddConflict(jb, u, id);
        }
    }
}

// The lanes a user closed (P10): a lane closed by its user conditions is never a U-turn target. The longitudinal
// access list is the port's `allowed` (C1.1).
void FillClosedLanes(JunctionBuilder& jb, const Junction& junction, const NetworkDecisions& decisions) {
    const auto& approaches = jb.Approaches();
    jb.closed.assign(approaches.size(), {});
    for (std::size_t a = 0; a < approaches.size() && a < junction.arms.size(); ++a) {
        const Road* road = FindRoad(decisions, junction.arms[a].road);
        auto& closed = jb.closed[a];
        closed.reserve(approaches[a].ports.size());
        for (const DerivedPort& port : approaches[a].ports) {
            const LaneOverride* o = road ? FindOverride(*road, port.laneIndex) : nullptr;
            closed.push_back(o && o->userConditions && !o->userConditions->passable);
        }
    }
}

// ---------------------------------------------------------------- Side, Intersection (JUNCTION_ROUND.md C1.5)

// The ports of one arm in one group, ordered across the source arm's lateral axis (managed_junction.cpp:1912-1922):
// `lateral(p) = (p.x - s.origin.x) * -dir.z + (p.z - s.origin.z) * dir.x`, ties by lane index.
[[nodiscard]] std::vector<std::uint32_t> PhysicalOrder(const DerivedApproach& approach, const DerivedApproach& source) {
    const Vec3 dir = Unit(source.outward);
    const auto lateral = [&](const DerivedPort& p) {
        return (static_cast<double>(p.position.x) - source.origin.x) * -dir.z +
            (static_cast<double>(p.position.z) - source.origin.z) * dir.x;
    };
    std::vector<std::uint32_t> order(approach.ports.size());
    for (std::size_t k = 0; k < order.size(); ++k) order[k] = static_cast<std::uint32_t>(k);
    std::stable_sort(order.begin(), order.end(), [&](const std::uint32_t x, const std::uint32_t y) {
        const double a = lateral(approach.ports[x]);
        const double b = lateral(approach.ports[y]);
        return a != b ? a < b : approach.ports[x].laneIndex < approach.ports[y].laneIndex;
    });
    return order;
}

// ShiftAlign of managed_junction.cpp:327-370 on one capability group: the best index shift of two ordered groups, most
// compatible pairs (the ports share a capability bit), then the shortest total distance; for traffic groups an
// equal-overlap tie (within kOverlapTieMeters) is broken by the number of arriving->departing pairs.
[[nodiscard]] IndexPairs DirectedShiftAlign(const std::vector<const DerivedPort*>& x, const std::vector<const DerivedPort*>& y,
    const bool directed) {
    IndexPairs best;
    double bestDistance = std::numeric_limits<double>::infinity();
    std::size_t bestDirected{};
    const auto n = static_cast<std::ptrdiff_t>(x.size());
    const auto m = static_cast<std::ptrdiff_t>(y.size());
    for (std::ptrdiff_t shift = -m + 1; shift < n; ++shift) {
        IndexPairs candidate;
        double distance{};
        std::size_t candidateDirected{};
        for (std::ptrdiff_t xi = 0; xi < n; ++xi) {
            const std::ptrdiff_t yi = xi - shift;
            if (yi < 0 || yi >= m) continue;
            const DerivedPort& a = *x[static_cast<std::size_t>(xi)];
            const DerivedPort& b = *y[static_cast<std::size_t>(yi)];
            if (!(CapsOf(a.categories) & CapsOf(b.categories))) continue;
            candidate.emplace_back(static_cast<std::size_t>(xi), static_cast<std::size_t>(yi));
            distance += Distance3(a.position, b.position);
            if (directed && CanArrive(a.travel) && CanDepart(b.travel)) ++candidateDirected;
        }
        bool better = candidate.size() > best.size();
        if (!better && candidate.size() == best.size() && !candidate.empty()) {
            if (directed && std::abs(distance - bestDistance) <= kOverlapTieMeters && candidateDirected != bestDirected)
                better = candidateDirected > bestDirected;
            else
                better = distance < bestDistance;
        }
        if (better) {
            best = std::move(candidate);
            bestDistance = distance;
            bestDirected = candidateDirected;
        }
    }
    return best;
}

// MaximumOverlap (managed_junction.cpp:372-383): traffic group (a vehicle capability) and the rest separately; the
// pairs index the two input vectors and are sorted.
[[nodiscard]] IndexPairs MaximumOverlap(const std::vector<const DerivedPort*>& from, const std::vector<const DerivedPort*>& to) {
    IndexPairs result;
    for (const bool traffic : {true, false}) {
        std::vector<std::size_t> fromIndex;
        std::vector<std::size_t> toIndex;
        std::vector<const DerivedPort*> x;
        std::vector<const DerivedPort*> y;
        for (std::size_t i = 0; i < from.size(); ++i)
            if (((CapsOf(from[i]->categories) & kVehicleBits) != 0) == traffic) {
                fromIndex.push_back(i);
                x.push_back(from[i]);
            }
        for (std::size_t j = 0; j < to.size(); ++j)
            if (((CapsOf(to[j]->categories) & kVehicleBits) != 0) == traffic) {
                toIndex.push_back(j);
                y.push_back(to[j]);
            }
        for (const auto& [i, j] : DirectedShiftAlign(x, y, traffic)) result.emplace_back(fromIndex[i], toIndex[j]);
    }
    std::sort(result.begin(), result.end());
    return result;
}

// TurnPortOrder (managed_junction.cpp:435-457) over all ports of the arm: with `preferUnused`, ports no straight pair
// used first; then the driver's left (left turn) or right (right turn) first. `lateral` is TurnLateral: absolute
// positions, larger = further to the driver's left; arriving traffic travels along -outward.
[[nodiscard]] std::vector<std::uint32_t> TurnPortOrder(const JunctionBuilder& jb, const std::uint32_t arm,
    const bool arriving, const bool leftTurn, const bool preferUnused) {
    const DerivedApproach& approach = jb.Approaches()[arm];
    const Vec3 lateralAxis = LateralOf(Unit(approach.outward));
    const auto lateral = [&](const std::uint32_t k) {
        return (arriving ? 1.0f : -1.0f) * PlanDot(approach.ports[k].position, lateralAxis);
    };
    std::vector<std::uint32_t> order(approach.ports.size());
    for (std::size_t k = 0; k < order.size(); ++k) order[k] = static_cast<std::uint32_t>(k);
    std::stable_sort(order.begin(), order.end(), [&](const std::uint32_t x, const std::uint32_t y) {
        const bool xUnused = preferUnused && !jb.used.contains(PortRef{arm, x});
        const bool yUnused = preferUnused && !jb.used.contains(PortRef{arm, y});
        if (xUnused != yUnused) return xUnused;
        const float a = lateral(x);
        const float b = lateral(y);
        return leftTurn ? a > b : a < b;
    });
    return order;
}

// Pass one for an opposite pair (managed_junction.cpp:1890-1941): the maximum-overlap straight correspondence, traffic
// and pedestrian groups separately. Both ports of a pair count as straight-used whether or not a movement resulted.
void OppositeStraight(JunctionBuilder& jb, const std::uint32_t s, const std::uint32_t d) {
    const DerivedApproach& source = jb.Approaches()[s];
    const DerivedApproach& destination = jb.Approaches()[d];
    const std::vector<std::uint32_t> fromOrder = PhysicalOrder(source, source);
    const std::vector<std::uint32_t> toOrder = PhysicalOrder(destination, source);
    std::vector<const DerivedPort*> from;
    std::vector<const DerivedPort*> to;
    for (const std::uint32_t k : fromOrder) from.push_back(&source.ports[k]);
    for (const std::uint32_t k : toOrder) to.push_back(&destination.ports[k]);
    for (const auto& [i, j] : MaximumOverlap(from, to)) {
        const PortRef p{s, fromOrder[i]};
        const PortRef q{d, toOrder[j]};
        const bool traffic = (CapsOf(from[i]->categories) & kVehicleBits) != 0;
        jb.Emit(p, q, traffic ? MovementKind::Continue : MovementKind::Pedestrian, false);
        jb.used.insert(p);
        jb.used.insert(q);
    }
    // Straight candidates (J3b live 2026-10-20): an arriving traffic port that the overlap left without a straight
    // movement (unpaired, or paired against the travel direction) gets one onto the nearest departing traffic port the
    // pair permits. The physical overlap can pick either of two equally near lanes (a one-way 3-lane arm meeting a
    // two-way road's single departing lane), so the turn-lane allocation (step 5) must be able to choose: it keeps the
    // candidate only where the arm has no dedicated straight lane. Candidates mark no port used.
    const auto vehicle = [](const DerivedPort& port) { return (CapsOf(port.categories) & kVehicleBits) != 0; };
    for (std::uint32_t k = 0; k < source.ports.size(); ++k) {
        const PortRef p{s, k};
        if (!vehicle(source.ports[k]) || !CanArrive(source.ports[k].travel)) continue;
        const bool served = std::any_of(jb.ends.begin(), jb.ends.end(),
            [&](const auto& entry) { return entry.second.first == p && entry.second.second.arm == d; });
        if (served) continue;
        std::vector<std::uint32_t> nearest;
        for (std::uint32_t q = 0; q < destination.ports.size(); ++q)
            if (vehicle(destination.ports[q]) && CanDepart(destination.ports[q].travel)) nearest.push_back(q);
        std::stable_sort(nearest.begin(), nearest.end(), [&](const std::uint32_t x, const std::uint32_t y) {
            return Distance3(source.ports[k].position, destination.ports[x].position) <
                Distance3(source.ports[k].position, destination.ports[y].position);
        });
        for (const std::uint32_t q : nearest)
            if (jb.Emit(p, PortRef{d, q}, MovementKind::Continue, false)) break;
    }
}

// Pass two for a non-opposite pair (managed_junction.cpp:1948-1980): each source port, in turn order, takes the first
// destination port not yet taken in this arm pair that is permitted and directed. The source order is the turn side
// first only: preferring a lane no straight pair used sent a turn across the straight lanes (J3b live 2026-10-20: the
// left lane of a one-way 3-lane arm took the right turn too, and the middle lane was left without any movement).
void TurnPairs(JunctionBuilder& jb, const std::uint32_t s, const std::uint32_t d) {
    const Vec3 f = Unit(jb.Approaches()[s].outward);
    const Vec3 g = Unit(jb.Approaches()[d].outward);
    const float cross = (-f.x) * g.z - (-f.z) * g.x;
    const bool leftTurn = cross >= 0.0f;
    const std::vector<std::uint32_t> fromOrder = TurnPortOrder(jb, s, true, leftTurn, false);
    const std::vector<std::uint32_t> toOrder = TurnPortOrder(jb, d, false, leftTurn, true);
    std::set<std::uint32_t> taken;
    for (const std::uint32_t fromIndex : fromOrder) {
        const PortRef from{s, fromIndex};
        std::uint8_t capabilities{};
        const auto match = std::find_if(toOrder.begin(), toOrder.end(), [&](const std::uint32_t toIndex) {
            if (taken.contains(toIndex)) return false;
            const PortRef to{d, toIndex};
            const DerivedPort& a = jb.Port(from);
            const DerivedPort& b = jb.Port(to);
            const Permission permission = Permitted(jb, *jb.rules, from, to);
            if (!permission.capabilities) return false;
            // DirectedPair (managed_junction.cpp:266-270). A pair G10 refuses would spend the destination for nothing.
            if ((permission.capabilities & kVehicleBits) && !(CanArrive(a.travel) && CanDepart(b.travel))) return false;
            if (jb.sides && jb.sides->Across(from, a.kind, to, b.kind)) return false;
            capabilities = permission.capabilities;
            return true;
        });
        if (match == toOrder.end()) continue;
        jb.Emit(from, PortRef{d, *match}, (capabilities & kVehicleBits) ? MovementKind::Turn : MovementKind::Pedestrian, false);
        taken.insert(*match);
    }
}

[[nodiscard]] bool IsHostKind(const Junction& junction, const std::uint32_t arm) noexcept {
    return junction.arms[arm].kind == ArmKind::HostBefore || junction.arms[arm].kind == ArmKind::HostAfter;
}
[[nodiscard]] bool IsRoadEndArm(const Junction& junction, const std::uint32_t arm) noexcept {
    const Arm& a = junction.arms[arm];
    return a.where != ArmWhere::Interior && (a.kind == ArmKind::End || a.kind == ArmKind::Footpath);
}

// C1.6 step 5: the turn-lane allocation of one arm over the movements that leave it.
void AllocateArm(JunctionBuilder& jb, const Junction& junction, const std::uint32_t arm) {
    const auto& approaches = jb.Approaches();
    const DerivedApproach& approach = approaches[arm];
    const Vec3 lateralAxis = LateralOf(Unit(approach.outward));
    std::vector<turn_allocation::Port> ports;
    ports.reserve(approach.ports.size());
    for (const DerivedPort& port : approach.ports)
        ports.push_back(turn_allocation::Port{port.laneIndex, PlanDot(port.position, lateralAxis),
            (CapsOf(port.categories) & kRoadBit) != 0, CanArrive(port.travel)});
    std::vector<turn_allocation::Row> rows;
    for (auto& [id, m] : jb.movements) {
        if (m.fromArm != arm || m.toArm == arm || m.kind == MovementKind::UTurn || m.kind == MovementKind::Crossing) continue;
        if (m.turn == TurnLabel::None) continue;
        const auto& [fromRef, toRef] = jb.ends.at(id);
        const DerivedPort& from = jb.Port(fromRef);
        const DerivedPort& to = jb.Port(toRef);
        const std::uint8_t bits = static_cast<std::uint8_t>(CapsOf(from.categories) & CapsOf(to.categories) & ~m.withdrawn);
        turn_allocation::Row row;
        row.fromLane = m.fromLane;
        row.way = m.turn == TurnLabel::Straight ? turn_allocation::Way::Straight
                : m.turn == TurnLabel::Left     ? turn_allocation::Way::Left
                                                : turn_allocation::Way::Right;
        row.target = approaches[m.toArm].id;
        row.targetDeparting = CanDepart(to.travel);
        row.roadVehicles = (bits & kRoadBit) != 0;
        row.trolley = (bits & kTrolleyBit) != 0;
        if (row.way == turn_allocation::Way::Straight) {
            // A host road running through a side junction keeps every through lane (user 2026-10-08): its outer lane
            // becomes straight + turn, never turn-only. That is a split host or any three-arm T.
            const bool hostRoadThrough = (IsHostKind(junction, m.fromArm) && IsHostKind(junction, m.toArm)) ||
                junction.arms.size() == 3;
            // Two narrower roads can occupy separate groups of one wider terminal: an inferred turn between those
            // branches must not take away their explicitly attached through lanes (stored pairings of the arm pair).
            bool bound = false;
            if (IsRoadEndArm(junction, m.fromArm) && IsRoadEndArm(junction, m.toArm))
                for (const LanePairing& pairing : junction.pairings) {
                    const bool forward = pairing.firstArm == m.fromArm && pairing.secondArm == m.toArm &&
                        pairing.firstLane == m.fromLane && pairing.secondLane == m.toLane;
                    const bool backward = pairing.firstArm == m.toArm && pairing.secondArm == m.fromArm &&
                        pairing.firstLane == m.toLane && pairing.secondLane == m.fromLane;
                    if (forward || backward) {
                        bound = true;
                        break;
                    }
                }
            row.exempt = hostRoadThrough || bound;
        }
        row.supported = &m.categories;
        row.allowed = &m.allowed;
        rows.push_back(row);
    }
    if (!rows.empty()) turn_allocation::Allocate(ports, rows);
}

// C2.1: a zebra between the outer pedestrian ports of each approach (managed_junction.cpp:2095-2156).
void EmitCrossings(JunctionBuilder& jb) {
    const auto& approaches = jb.Approaches();
    for (std::size_t a = 0; a < approaches.size(); ++a) {
        const DerivedApproach& approach = approaches[a];
        std::vector<std::uint32_t> peds;
        for (std::size_t k = 0; k < approach.ports.size(); ++k)
            if (CapsOf(approach.ports[k].categories) & kPedestrianBit) peds.push_back(static_cast<std::uint32_t>(k));
        if (peds.size() < 2) continue;
        std::sort(peds.begin(), peds.end(), [&](const std::uint32_t x, const std::uint32_t y) {
            return approach.ports[x].laneIndex < approach.ports[y].laneIndex;
        });
        const DerivedPort& first = approach.ports[peds.front()];
        const DerivedPort& last = approach.ports[peds.back()];
        if (first.laneIndex + 1 >= last.laneIndex) continue;
        std::vector<CategoryId> supported = IntersectWild(first.categories, last.categories);
        std::vector<CategoryId> allowed = IntersectWild(first.allowed, last.allowed);
        // Every lane and divider in between must explicitly permit the crossing category.
        for (const DerivedPort& port : approach.ports) {
            if (port.laneIndex <= first.laneIndex || port.laneIndex >= last.laneIndex) continue;
            supported = IntersectWild(supported, port.crossing);
            allowed = IntersectWild(allowed, port.allowedCrossing);
        }
        for (const DerivedDivider& divider : approach.dividers) {
            if (divider.laneIndex <= first.laneIndex || divider.laneIndex >= last.laneIndex) continue;
            supported = IntersectWild(supported, divider.crossing);
            allowed = IntersectWild(allowed, divider.allowedCrossing);
        }
        if (supported.empty()) continue;
        const auto arm = static_cast<std::uint32_t>(a);
        const PortRef firstRef{arm, peds.front()};
        const PortRef lastRef{arm, peds.back()};
        std::vector<MovementId> crossings;
        if (const MovementId id = jb.EmitCrossing(firstRef, lastRef, supported, allowed)) crossings.push_back(id);
        if (const MovementId id = jb.EmitCrossing(lastRef, firstRef, supported, allowed)) crossings.push_back(id);
        // A zebra conflicts with every vehicle movement that leaves or enters its arm (FootpathCrossings' rule,
        // applied per arm).
        for (const auto& [id, m] : jb.movements) {
            if (m.kind == MovementKind::Crossing || (m.fromArm != arm && m.toArm != arm)) continue;
            const auto& [from, to] = jb.ends.at(id);
            if (!IsTraffic(jb.Port(from).kind) || !IsTraffic(jb.Port(to).kind)) continue;
            for (const MovementId c : crossings) AddConflict(jb, c, id);
        }
    }
}

// The Side and Intersection rule (C1.5): the port of the physical passes of BuildManagedJunctionMovements
// (managed_junction.cpp:1801-2148) and AssignRoadTurnLanes on derived types. Replaces the former all-to-all TurnAll.
void RoadJunctionMovements(JunctionBuilder& jb, const Junction& junction) {
    const auto& approaches = jb.Approaches();
    const auto n = static_cast<std::uint32_t>(approaches.size());
    if (!jb.constants || !jb.rules) return;
    std::vector<ArmPair> armPairs;
    // 1. Placement bindings.
    ApplyPairings(jb, junction, armPairs);

    // 2. The mutually best opposite arms (managed_junction.cpp:1768-1799).
    std::vector<std::uint32_t> best(n, NoArm);
    for (std::uint32_t s = 0; s < n; ++s) {
        float bestScore = jb.constants->oppositeCosine;
        for (std::uint32_t d = 0; d < n; ++d) {
            if (d == s) continue;
            const float score = -PlanDot(Unit(approaches[s].outward), Unit(approaches[d].outward));
            if (score > bestScore) {
                bestScore = score;
                best[s] = d;
            }
        }
    }
    const auto opposite = [&](const std::uint32_t a, const std::uint32_t b) { return best[a] == b && best[b] == a; };

    // 3. Opposite arms that no binding covers: the maximum-overlap straight correspondence.
    for (std::uint32_t s = 0; s < n; ++s)
        for (std::uint32_t d = 0; d < n; ++d)
            if (s != d && opposite(s, d) && std::find(armPairs.begin(), armPairs.end(), Ordered(s, d)) == armPairs.end())
                OppositeStraight(jb, s, d);

    // 4. Every other ordered arm pair: turns from the turn side, into destination ports no straight pair used first.
    for (std::uint32_t s = 0; s < n; ++s)
        for (std::uint32_t d = 0; d < n; ++d)
            if (s != d && !opposite(s, d)) TurnPairs(jb, s, d);

    // 5. The turn-lane allocation, then 6. the crosswalks.
    for (std::uint32_t arm = 0; arm < n; ++arm) AllocateArm(jb, junction, arm);
    EmitCrossings(jb);
}

// C1.8: after the road rule a traffic port has an exit only when one of its movements still carries a vehicle
// category, so a lane the divider, opposing or allocation rules stranded gets a U-turn when a lane back exists and is
// dead when none does (DM-12).
void RecountExits(JunctionBuilder& jb) {
    jb.hasOut.clear();
    const auto& ids = Ids();
    for (const auto& [id, m] : jb.movements) {
        if (m.kind == MovementKind::UTurn) continue;
        const auto& [from, to] = jb.ends.at(id);
        const std::uint8_t bits = static_cast<std::uint8_t>(
            CapsOf(jb.Port(from).categories) & CapsOf(jb.Port(to).categories) & ~m.withdrawn);
        if (!(bits & kVehicleBits)) continue;
        const bool offersVehicles = HasAll(m.allowed) ||
            std::any_of(m.allowed.begin(), m.allowed.end(),
                [&](const CategoryId c) { return c != ids.pedestrian && c != ids.pedestrians; });
        if (offersVehicles) jb.hasOut.insert(from);
    }
}

// Degraded: every arriving port to the nearest compatible departing port of
// every other arm (same group).
void PhysicalFallback(JunctionBuilder& jb) {
    const auto& approaches = jb.Approaches();
    for (std::size_t a = 0; a < approaches.size(); ++a) {
        for (std::size_t p = 0; p < approaches[a].ports.size(); ++p) {
            const DerivedPort& from = approaches[a].ports[p];
            if (!CanArrive(from.travel)) continue;
            const bool traffic = IsTraffic(from.kind);
            for (std::size_t b = 0; b < approaches.size(); ++b) {
                if (b == a) continue;
                std::optional<std::size_t> best;
                float bestDistance = std::numeric_limits<float>::infinity();
                for (std::size_t q = 0; q < approaches[b].ports.size(); ++q) {
                    const DerivedPort& to = approaches[b].ports[q];
                    if (IsTraffic(to.kind) != traffic || !CanDepart(to.travel) || !Shares(from.categories, to.categories)) continue;
                    const float d = Distance3(from.position, to.position);
                    if (d < bestDistance) {
                        bestDistance = d;
                        best = q;
                    }
                }
                if (best)
                    jb.Emit(PortRef{static_cast<std::uint32_t>(a), static_cast<std::uint32_t>(p)},
                        PortRef{static_cast<std::uint32_t>(b), static_cast<std::uint32_t>(*best)},
                        traffic ? MovementKind::Turn : MovementKind::Pedestrian, false);
            }
        }
    }
}

void CountControls(JunctionBuilder& jb, const Junction& junction) {
    const auto& approaches = jb.Approaches();
    for (const LaneControl& control : junction.controls.incoming) {
        if (control.arm >= approaches.size()) {
            ++jb.ignored;
            continue;
        }
        if (control.lane == NoLane) continue;   // the whole arm's row
        const auto port = FindPort(approaches[control.arm], control.lane);
        if (!port || !CanArrive(approaches[control.arm].ports[*port].travel)) ++jb.ignored;
    }
}

// Returns a shape reason (the decisions do not fit the class) or null.
[[nodiscard]] const char* ApplyClassRule(JunctionBuilder& jb, const Junction& junction) {
    const auto n = junction.arms.size();
    const auto through = ValidThrough(junction, jb.ignored);
    switch (junction.junctionClass) {
    case JunctionClass::DeadEnd: {
        // P7: Footpath arms ride on a DeadEnd; the class counts its road arm only.
        const auto footpathArms = static_cast<std::size_t>(std::count_if(junction.arms.begin(), junction.arms.end(),
            [](const Arm& arm) { return arm.kind == ArmKind::Footpath; }));
        if (n - footpathArms != 1) return "dead_end_shape";
        // P10: the road arm's U-turns, before P7's Pedestrian movements so those conflict with them.
        const auto road = std::find_if(junction.arms.begin(), junction.arms.end(),
            [](const Arm& arm) { return arm.kind != ArmKind::Footpath; });
        DeadEndUTurns(jb, static_cast<std::uint32_t>(road - junction.arms.begin()));
        UTurnConflicts(jb, JunctionClass::DeadEnd);
        if (footpathArms) DeadEndFootpaths(jb, junction);
        return nullptr;
    }
    case JunctionClass::Through:
        if (n != 2) return "through_shape";
        PairAndMerge(jb, junction, {through ? *through : ArmPair{0, 1}}, true);
        return nullptr;
    case JunctionClass::ThroughPartition: {
        if (n < 2) return "through_partition_shape";
        std::vector<ArmPair> armPairs;
        if (through) armPairs.push_back(*through);
        else if (n == 2) armPairs.push_back(ArmPair{0, 1});
        ApplyPairings(jb, junction, armPairs);
        if (armPairs.empty()) return "through_partition_shape";
        for (const auto& [a, b] : armPairs) PairArms(jb, a, b);
        MergeLeftovers(jb, armPairs, true);
        return nullptr;
    }
    case JunctionClass::Side:
        // P7: Footpath arms take part in the road rule's steps like any arm (they carry no traffic
        // lane, so the Side's vehicle Turns are unchanged).
        if (n < 2) return "side_shape";
        RoadJunctionMovements(jb, junction);
        return nullptr;
    case JunctionClass::Intersection:
        if (n < 2) return "intersection_shape";
        RoadJunctionMovements(jb, junction);
        return nullptr;
    case JunctionClass::LaneMerge: {
        const auto host = through ? through : HostPairByKind(junction);
        if (!host) return "lane_merge_shape";
        PairAndMerge(jb, junction, {*host}, false);
        LaneMergeBranches(jb, junction, *host);
        return nullptr;
    }
    case JunctionClass::FootpathCrossing: {
        const auto host = through ? through : HostPairByKind(junction);
        if (!host) return "footpath_crossing_shape";
        PairAndMerge(jb, junction, {*host}, false);
        FootpathCrossings(jb, junction, *host);
        return nullptr;
    }
    }
    return "unknown_class";
}

// Movements that share a destination lane end conflict when one of them yields
// (lane-drop merge, lane-merge join).
void YieldConflicts(JunctionBuilder& jb) {
    std::map<PortRef, std::vector<MovementId>> byTarget;
    for (const auto& [id, ends] : jb.ends) byTarget[ends.second].push_back(id);
    for (const auto& [target, ids] : byTarget) {
        for (std::size_t i = 0; i < ids.size(); ++i)
            for (std::size_t k = i + 1; k < ids.size(); ++k)
                if (jb.movements.at(ids[i]).yields || jb.movements.at(ids[k]).yields) AddConflict(jb, ids[i], ids[k]);
    }
}

void Finish(JunctionBuilder& jb, DerivedJunction& out, const bool markArriving) {
    YieldConflicts(jb);
    for (std::size_t a = 0; a < out.approaches.size(); ++a) {
        auto& ports = out.approaches[a].ports;
        for (std::size_t k = 0; k < ports.size(); ++k) {
            const PortRef r{static_cast<std::uint32_t>(a), static_cast<std::uint32_t>(k)};
            DerivedPort& port = ports[k];
            bool dead = jb.deadMarked.contains(r);
            if (markArriving && IsTraffic(port.kind) && CanArrive(port.travel) && !jb.hasOut.contains(r)) dead = true;
            if (IsTraffic(port.kind) && port.travel == LaneTravel::Departing && jb.conflictStrip.contains(r) &&
                !jb.hasIn.contains(r)) dead = true;
            port.dead = dead;
        }
    }
    out.movements.clear();
    out.movements.reserve(jb.movements.size());
    for (auto& entry : jb.movements) out.movements.push_back(std::move(entry.second));
    out.conflicts.assign(jb.conflicts.begin(), jb.conflicts.end());
    out.zipperController = jb.zipper;
    out.ignoredDecisionRefs = jb.ignored;
}

// Last-good reuse (§3.4.2 step 6, I8): same key and arm-set signature, and
// the previous result was usable. Otherwise dead-ended: lane ends kept, no
// movements. May throw (copy); the caller catches.
[[nodiscard]] DerivedJunction Fail(DerivedJunction out, const char* reason, const DerivedNetwork* previous) {
    if (previous) {
        const auto it = previous->junctions.find(out.key);
        if (it != previous->junctions.end() && it->second.armSetSignature == out.armSetSignature &&
            it->second.status != DerivationStatus::DeadEndedByFailure) {
            DerivedJunction copy = it->second;
            copy.status = DerivationStatus::ReusedLastGood;
            copy.reason = reason;
            copy.decisionRevision = out.decisionRevision;
            copy.contentRevisions = std::move(out.contentRevisions);
            copy.cluster = out.cluster;
            return copy;
        }
    }
    out.movements.clear();
    out.conflicts.clear();
    out.zipperController = false;
    for (auto& approach : out.approaches)
        for (auto& port : approach.ports) port.dead = false;
    out.status = DerivationStatus::DeadEndedByFailure;
    out.reason = reason;
    return out;
}

[[nodiscard]] DerivedJunction DeriveJunction(const Junction& junction, const Context& ctx,
    const DerivedNetwork* previous) noexcept {
    DerivedJunction out;
    out.key = junction.key;
    out.junctionClass = junction.junctionClass;
    try {
        out.armSetSignature = ArmSetSignature(junction);
        out.decisionRevision = DecisionRevision(junction, ctx.decisions);
        out.contentRevisions = ContentRevisions(junction, ctx.content);
        out.cluster = ClusterOf(ctx.prepass, junction.key);
        const auto cuts = CutsOf(ctx.prepass, junction.key);
        const char* failure = junction.arms.empty() ? "junction_no_arms" : nullptr;
        out.approaches.resize(junction.arms.size());
        for (std::size_t i = 0; i < junction.arms.size(); ++i) {
            const float cut = i < cuts.size() ? cuts[i] : 0.0f;
            const char* reason = BuildApproach(junction, static_cast<std::uint32_t>(i), cut, ctx, out.approaches[i]);
            if (reason && !failure) failure = reason;
        }
        if (failure) return Fail(std::move(out), failure, previous);

        std::vector<std::uint64_t> incidences;
        incidences.reserve(junction.arms.size());
        for (const Arm& arm : junction.arms) {
            const Road* road = FindRoad(ctx.decisions, arm.road);   // present: BuildApproach succeeded
            incidences.push_back(HashArmIncidence(arm, road ? road->splitGeneration : 0u));
        }
        JunctionBuilder jb(out, incidences);
        const auto sides = BridgeSides(junction, ctx.decisions, out.approaches);
        if (sides) jb.sides = &*sides;
        jb.source = &junction;
        jb.decisions = &ctx.decisions;
        jb.constants = &ctx.constants;
        FillClosedLanes(jb, junction, ctx.decisions);
        CountControls(jb, junction);
        // JUNCTION_ROUND.md C1.4/C1.5: a Side or Intersection runs the road rules; the receiving road is the host arm
        // with the smallest approach id (ManagedJunctionReceivingRoad).
        RoadRules rules;
        const bool roadClass = junction.junctionClass == JunctionClass::Side || junction.junctionClass == JunctionClass::Intersection;
        if (roadClass) {
            rules.constants = &ctx.constants;
            for (std::size_t i = 0; i < junction.arms.size(); ++i) {
                if (!IsHostKind(junction, static_cast<std::uint32_t>(i))) continue;
                if (!rules.receiving || out.approaches[i].id < out.approaches[*rules.receiving].id)
                    rules.receiving = static_cast<std::uint32_t>(i);
            }
            jb.rules = &rules;
        }
        const std::uint32_t controlsIgnored = jb.ignored;
        const char* shape = ApplyClassRule(jb, junction);
        if (shape) {
            jb.Reset();
            jb.rules = nullptr;   // the Degraded fallback runs no road rules (C1.5)
            jb.ignored = controlsIgnored;
            PhysicalFallback(jb);
            if (jb.movements.empty() && junction.arms.size() >= 2)
                return Fail(std::move(out), "fallback_no_movement", previous);
            out.status = DerivationStatus::Degraded;
            out.reason = shape;
        } else if (junction.junctionClass != JunctionClass::DeadEnd) {
            if (jb.rules) RecountExits(jb);   // C1.8: before the U-turns, whose rule reads `hasOut`
            ArmUTurns(jb, junction.junctionClass);   // P10 (the DeadEnd rule ran inside ApplyClassRule)
            UTurnConflicts(jb, junction.junctionClass);
            jb.rules = nullptr;
        }
        Finish(jb, out, junction.junctionClass != JunctionClass::DeadEnd);
        return out;
    } catch (...) {
        try {
            return Fail(std::move(out), "derivation_exception", previous);
        } catch (...) {
            DerivedJunction bare;
            bare.key = junction.key;
            bare.junctionClass = junction.junctionClass;
            bare.status = DerivationStatus::DeadEndedByFailure;
            bare.reason = "derivation_exception";
            return bare;
        }
    }
}

// ---------------------------------------------------------------- roads, entrances

[[nodiscard]] std::map<RoadKey, DerivedRoad> DeriveRoads(const NetworkDecisions& decisions,
    const ContentSnapshot& content, const Prepass& pre) {
    std::map<RoadKey, DerivedRoad> roads;
    for (const auto& [key, road] : decisions.roads) {
        DerivedRoad derived;
        derived.key = key;
        derived.splitGeneration = road.splitGeneration;
        const RoadContent* c = FindContent(content, key);
        derived.surface = c ? DeriveRoadSurface(c->surface, road.upgradeInProgress, road.state) : RoadSurface::Impassable;
        if (c && c->profile)
            for (const LaneProfile& lane : c->profile->lanes)
                if (lane.kind != LaneKind::Divider) derived.lanes.push_back(HashLaneId(key, road.splitGeneration, lane.definitionLaneIndex));
        if (const auto it = pre.roadCuts.find(key); it != pre.roadCuts.end()) derived.cutbacks = it->second;
        roads.emplace(key, std::move(derived));
    }
    return roads;
}

// OD-15, §3.2: Arriving lanes allow Ingress, Departing lanes Egress;
// usableRole = declared ∩ available.
[[nodiscard]] std::vector<DerivedEntrance> DeriveEntrances(const NetworkDecisions& decisions, const ContentSnapshot& content) {
    std::vector<const BuildingConnection*> order;
    for (const BuildingConnection& connection : content.connections)
        if (connection.enabled) order.push_back(&connection);
    std::stable_sort(order.begin(), order.end(), [](const BuildingConnection* a, const BuildingConnection* b) {
        return std::tie(a->building, a->connector) < std::tie(b->building, b->connector);
    });
    std::vector<DerivedEntrance> entrances;
    entrances.reserve(order.size());
    for (const BuildingConnection* connection : order) {
        DerivedEntrance entrance;
        entrance.id = HashEntranceId(connection->building, connection->connector);
        entrance.building = connection->building;
        entrance.connector = connection->connector;
        entrance.usableRole = connection->declaredRole;
        const Road* road = FindRoad(decisions, connection->road);
        const RoadContent* c = FindContent(content, connection->road);
        if (!road) {
            entrance.reason = "entrance_road_missing";
        } else {
            entrance.junction = road->endJunction[connection->end == RoadEnd::A ? 0 : 1];
            if (!c || !c->profile) entrance.reason = "entrance_content_missing";
        }
        if (!entrance.reason) {
            const bool wantIngress = connection->declaredRole != AccessRole::Egress;
            const bool wantEgress = connection->declaredRole != AccessRole::Ingress;
            bool haveIngress = false;
            bool haveEgress = false;
            for (const LaneProfile& lane : c->profile->lanes) {
                if (lane.kind == LaneKind::Divider) continue;
                const LaneTravel t = TravelAt(UsableLaneOverride(lane, FindOverride(*road, lane.definitionLaneIndex)).direction, connection->end);
                haveIngress = haveIngress || CanArrive(t);
                haveEgress = haveEgress || CanDepart(t);
            }
            const bool ingress = wantIngress && haveIngress;
            const bool egress = wantEgress && haveEgress;
            if (!ingress && !egress) {
                entrance.reason = "no_lane_for_role";
            } else {
                entrance.usableRole = ingress && egress ? AccessRole::Both : ingress ? AccessRole::Ingress : AccessRole::Egress;
                for (const LaneProfile& lane : c->profile->lanes) {
                    if (lane.kind == LaneKind::Divider) continue;
                    const LaneTravel t = TravelAt(UsableLaneOverride(lane, FindOverride(*road, lane.definitionLaneIndex)).direction, connection->end);
                    if ((ingress && CanArrive(t)) || (egress && CanDepart(t)))
                        entrance.lanes.push_back(HashLaneId(road->key, road->splitGeneration, lane.definitionLaneIndex));
                }
            }
        }
        entrances.push_back(std::move(entrance));
    }
    return entrances;
}

// ---------------------------------------------------------------- incremental helpers

[[nodiscard]] bool Reusable(const DerivedJunction& previous, const Junction& junction, const Context& ctx) {
    if (previous.decisionRevision != DecisionRevision(junction, ctx.decisions)) return false;
    if (previous.contentRevisions != ContentRevisions(junction, ctx.content)) return false;
    if (previous.cluster != ClusterOf(ctx.prepass, junction.key)) return false;
    const auto cuts = CutsOf(ctx.prepass, junction.key);
    if (previous.approaches.size() != cuts.size()) return false;
    for (std::size_t i = 0; i < cuts.size(); ++i)
        if (!(previous.approaches[i].cutbackMeters == cuts[i])) return false;
    return true;
}

using RoadIndex = std::map<RoadKey, std::set<JunctionKey>>;

void AddRoadJunctions(const RoadIndex& index, const RoadKey road, std::set<JunctionKey>& into) {
    const auto it = index.find(road);
    if (it != index.end()) into.insert(it->second.begin(), it->second.end());
}

// The cached index with the junctions a preview touches replaced (DirtyClosure with a BaseCache).
struct OverlayIndex;
void AddRoadJunctions(const OverlayIndex& index, RoadKey road, std::set<JunctionKey>& into);

// §3.4.6 (c): bounded walk through Through / LaneMerge junctions. From a
// LaneMerge start every visited junction is returned; from a Through start
// only the LaneMerge junctions reached.
template <class Index>
[[nodiscard]] std::vector<JunctionKey> LaneMergeChain(const NetworkDecisions& decisions, const Index& index,
    const JunctionKey start, const Constants& k) {
    const auto first = decisions.junctions.find(start);
    if (first == decisions.junctions.end()) return {};
    const JunctionClass startClass = first->second.junctionClass;
    if (startClass != JunctionClass::LaneMerge && startClass != JunctionClass::Through) return {};
    struct Visit final {
        JunctionKey key{};
        unsigned hops{};
        float metres{};
    };
    std::vector<Visit> queue{Visit{start, 0u, 0.0f}};
    std::set<JunctionKey> seen{start};
    std::vector<JunctionKey> result;
    for (std::size_t head = 0; head < queue.size(); ++head) {
        const Visit visit = queue[head];
        const auto it = decisions.junctions.find(visit.key);
        if (it == decisions.junctions.end()) continue;
        const Junction& junction = it->second;
        if (visit.key != start) {
            if (startClass == JunctionClass::LaneMerge || junction.junctionClass == JunctionClass::LaneMerge)
                result.push_back(visit.key);
            if (junction.junctionClass != JunctionClass::Through && junction.junctionClass != JunctionClass::LaneMerge)
                continue;
        }
        if (visit.hops >= k.laneMergeChainMaxHops) continue;
        std::set<JunctionKey> next;
        for (const Arm& arm : junction.arms) AddRoadJunctions(index, arm.road, next);
        for (const JunctionKey key : next) {
            if (seen.contains(key)) continue;
            const auto other = decisions.junctions.find(key);
            if (other == decisions.junctions.end()) continue;
            const float metres = visit.metres + PlanDistance(junction.position, other->second.position);
            if (!(metres <= k.laneMergeChainMaxMeters)) continue;
            seen.insert(key);
            queue.push_back(Visit{key, visit.hops + 1u, metres});
        }
    }
    return result;
}

// ---------------------------------------------------------------- equality, fingerprint

[[nodiscard]] bool SameFloat(const float a, const float b) noexcept { return a == b || (std::isnan(a) && std::isnan(b)); }
[[nodiscard]] bool SameVec(const Vec3 a, const Vec3 b) noexcept {
    return SameFloat(a.x, b.x) && SameFloat(a.y, b.y) && SameFloat(a.z, b.z);
}
[[nodiscard]] bool SameReason(const char* a, const char* b) noexcept {
    if (a == b) return true;
    if (!a || !b) return false;
    return std::strcmp(a, b) == 0;
}
[[nodiscard]] bool SamePort(const DerivedPort& a, const DerivedPort& b) noexcept {
    return a.lane == b.lane && a.laneIndex == b.laneIndex && a.kind == b.kind && a.travel == b.travel &&
        SameVec(a.position, b.position) && SameFloat(a.widthMeters, b.widthMeters) && a.categories == b.categories &&
        a.dead == b.dead && a.allowed == b.allowed && a.crossing == b.crossing && a.allowedCrossing == b.allowedCrossing;
}
[[nodiscard]] bool SameDivider(const DerivedDivider& a, const DerivedDivider& b) noexcept {
    return a.laneIndex == b.laneIndex && SameVec(a.position, b.position) && SameFloat(a.widthMeters, b.widthMeters) &&
        a.crossing == b.crossing && a.allowedCrossing == b.allowedCrossing;
}
[[nodiscard]] bool SameApproach(const DerivedApproach& a, const DerivedApproach& b) noexcept {
    if (a.id != b.id || a.arm != b.arm || a.road != b.road || a.side != b.side || !SameVec(a.origin, b.origin) ||
        !SameVec(a.outward, b.outward) || !SameFloat(a.cutbackMeters, b.cutbackMeters) || a.ports.size() != b.ports.size() ||
        a.dividers.size() != b.dividers.size())
        return false;
    for (std::size_t i = 0; i < a.ports.size(); ++i)
        if (!SamePort(a.ports[i], b.ports[i])) return false;
    for (std::size_t i = 0; i < a.dividers.size(); ++i)
        if (!SameDivider(a.dividers[i], b.dividers[i])) return false;
    return true;
}
[[nodiscard]] bool SameMovement(const DerivedMovement& a, const DerivedMovement& b) noexcept {
    return a.id == b.id && a.fromArm == b.fromArm && a.fromLane == b.fromLane && a.toArm == b.toArm &&
        a.toLane == b.toLane && a.kind == b.kind && a.categories == b.categories && a.yields == b.yields &&
        a.allowed == b.allowed && a.withdrawn == b.withdrawn && a.turn == b.turn;
}

}  // namespace

// ---------------------------------------------------------------- public API

// JUNCTION_ROUND.md C1.1. The one override rule of both readers (the derivation and content). Mirrors what
// lane_policy::Apply (managed_lane_policy.h:78-116) accepts, so neither reader applies a part the other would refuse.
UsableOverride UsableLaneOverride(const LaneProfile& lane, const LaneOverride* o) {
    UsableOverride usable;
    usable.direction = lane.direction;
    if (!o) return usable;
    // Direction part: in play when the override sets a direction policy or does not follow the registry
    // (EffectiveDirection obeys !followRegistry alone, network_model.h:607-609, so content must too).
    if (o->directionPolicy || !o->followRegistry) {
        const LaneDirection d = o->followRegistry ? lane.direction : o->direction;
        const bool vehicle = lane.kind != LaneKind::Divider && (CapsOf(SortedUnique(lane.supports)) & kVehicleBits) != 0;
        const bool usableDirection = d == LaneDirection::AToB || d == LaneDirection::BToA;
        if (vehicle && usableDirection && std::isfinite(o->markingOriginMeters) &&
            (o->markingStationSign == 1.0f || o->markingStationSign == -1.0f)) {
            usable.directionPart = true;
            usable.direction = d;
        } else {
            usable.refused = true;
        }
    }
    // Access part: canonical lists, clamped to what the lane carries. A plain set_intersection, because Apply's subset
    // test treats ALL as a literal (:86-96).
    if (o->access) {
        const auto canonical = [&usable](std::vector<CategoryId> stored, const std::vector<CategoryId>& carried) {
            const std::size_t before = stored.size();
            stored.erase(std::remove(stored.begin(), stored.end(), CategoryId{0}), stored.end());
            stored = SortedUnique(std::move(stored));
            std::vector<CategoryId> clamped = Intersect(stored, carried);
            if (clamped.size() != before) usable.refused = true;
            return std::make_pair(std::move(clamped), before != 0);
        };
        auto [longitudinal, longitudinalSet] = canonical(o->access->longitudinal, SortedUnique(lane.supports));
        auto [crossing, crossingSet] = canonical(o->access->crossing, SortedUnique(lane.crossing));
        // A non-empty list that ends empty: the override no longer names anything the lane carries, so the whole
        // access part is dropped (old Inherit left it empty, which closed the lane to every vehicle). An empty stored
        // list stays empty, as Apply accepts it.
        if ((longitudinalSet && longitudinal.empty()) || (crossingSet && crossing.empty())) {
            usable.refused = true;
        } else {
            usable.access = LaneAccess{std::move(longitudinal), std::move(crossing)};
        }
    }
    return usable;
}

// ---------------------------------------------------------------- preview cache

// Everything DirtyClosure derives from the committed network alone (see junction_derivation.h).
struct BaseCache final {
    std::uint64_t revision{};                                  // decisions.revision
    RoadIndex arms;                                            // road -> junctions whose decision arms lie on it
    RoadIndex approaches;                                      // road -> junctions whose derived approaches lie on it
    FacingMap topology;                                        // TopologyFacing(decisions)
    std::map<JunctionKey, std::vector<RoadKey>> roadsOf;       // junction -> roads of its decision arms
    std::map<JunctionKey, std::vector<std::size_t>> clustersOf;   // junction -> indices into the network's clusters
};

namespace {

[[nodiscard]] std::shared_ptr<const BaseCache> MakeBase(const NetworkDecisions& decisions,
    const DerivedNetwork& network) noexcept {
    try {
        auto base = std::make_shared<BaseCache>();
        base->revision = decisions.revision;
        for (const auto& [key, junction] : decisions.junctions)
            for (const Arm& arm : junction.arms) {
                base->arms[arm.road].insert(key);
                base->roadsOf[key].push_back(arm.road);
            }
        for (const auto& [key, junction] : network.junctions)
            for (const DerivedApproach& approach : junction.approaches) base->approaches[approach.road].insert(key);
        base->topology = TopologyFacing(decisions);
        for (std::size_t c = 0; c < network.clusters.size(); ++c)
            for (const JunctionKey member : network.clusters[c].members) base->clustersOf[member].push_back(c);
        return base;
    } catch (...) {
        return nullptr;
    }
}

// The full index (arms of the after decisions + approaches of the previous network) is the cached
// one with the junctions the delta touches replaced by their after arms: every other junction has
// the same arms before and after.
struct OverlayIndex final {
    const BaseCache& base;
    std::set<JunctionKey> touched;
    RoadIndex extra;   // road -> touched junctions whose after arms lie on it
};

void AddRoadJunctions(const OverlayIndex& index, const RoadKey road, std::set<JunctionKey>& into) {
    if (const auto it = index.base.arms.find(road); it != index.base.arms.end())
        for (const JunctionKey key : it->second)
            if (!index.touched.contains(key)) into.insert(key);
    if (const auto it = index.extra.find(road); it != index.extra.end()) into.insert(it->second.begin(), it->second.end());
    if (const auto it = index.base.approaches.find(road); it != index.base.approaches.end())
        into.insert(it->second.begin(), it->second.end());
}

[[nodiscard]] OverlayIndex MakeOverlayIndex(const NetworkDecisions& decisions, const StoreDelta& delta,
    const BaseCache& base) {
    OverlayIndex index{base, {}, {}};
    index.touched.insert(delta.changedJunctions.begin(), delta.changedJunctions.end());
    index.touched.insert(delta.removedJunctions.begin(), delta.removedJunctions.end());
    for (const JunctionKey key : index.touched)
        if (const auto it = decisions.junctions.find(key); it != decisions.junctions.end())
            for (const Arm& arm : it->second.arms) index.extra[arm.road].insert(key);
    return index;
}

// The cached topology for every road the delta cannot have changed; the roads it can have
// changed (changed and removed roads, every road of a touched junction before and after) are
// paired afresh from the overlay index.
struct OverlayFacing final {
    const BaseCache& base;
    const NetworkDecisions& decisions;
    std::set<RoadKey> roads;
    FacingMap local;
};

const FacingEnd* FacingLookup(const OverlayFacing& facing, const ArmRef from) {
    const auto junction = facing.decisions.junctions.find(from.first);
    if (junction == facing.decisions.junctions.end() || from.second >= junction->second.arms.size()) return nullptr;
    const RoadKey road = junction->second.arms[from.second].road;
    return FacingLookup(facing.roads.contains(road) ? facing.local : facing.base.topology, from);
}

[[nodiscard]] OverlayFacing MakeOverlayFacing(const NetworkDecisions& decisions, const StoreDelta& delta,
    const OverlayIndex& index) {
    OverlayFacing facing{index.base, decisions, {}, {}};
    facing.roads.insert(delta.changedRoads.begin(), delta.changedRoads.end());
    facing.roads.insert(delta.removedRoads.begin(), delta.removedRoads.end());
    for (const JunctionKey key : index.touched) {
        if (const auto it = index.base.roadsOf.find(key); it != index.base.roadsOf.end())
            facing.roads.insert(it->second.begin(), it->second.end());
        if (const auto it = decisions.junctions.find(key); it != decisions.junctions.end())
            for (const Arm& arm : it->second.arms) facing.roads.insert(arm.road);
    }
    for (const RoadKey road : facing.roads) {
        std::set<JunctionKey> on;
        AddRoadJunctions(index, road, on);
        std::vector<CutPoint> points;
        for (const JunctionKey key : on) {
            const auto junction = decisions.junctions.find(key);
            if (junction == decisions.junctions.end()) continue;
            for (std::size_t i = 0; i < junction->second.arms.size(); ++i) {
                CutPoint point;
                if (junction->second.arms[i].road == road && TopologyPoint(junction->second.arms[i], key, i, point))
                    points.push_back(point);
            }
        }
        PairTopology(road, points, facing.local);
    }
    return facing;
}

}  // namespace

DerivedNetwork DeriveNetwork(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const DerivedNetwork* previous) noexcept {
    return DeriveNetwork(decisions, content, previous, nullptr);
}

DerivedNetwork DeriveNetwork(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const DerivedNetwork* previous, std::shared_ptr<const BaseCache>* outCache) noexcept {
    if (outCache) outCache->reset();
    try {
        // A missing builder constant derives nothing (as any other failure of the whole pass).
        const auto k = LoadConstants();
        if (!k) return {};
        const Prepass prepass = BuildPrepass(decisions, content, *k);
        const Context ctx{decisions, content, prepass, *k};
        DerivedNetwork network;
        for (const auto& [key, junction] : decisions.junctions)
            network.junctions.emplace(key, DeriveJunction(junction, ctx, previous));
        network.roads = DeriveRoads(decisions, content, prepass);
        network.clusters = prepass.clusters;
        network.entrances = DeriveEntrances(decisions, content);
        network.links = prepass.links;
        if (outCache) *outCache = MakeBase(decisions, network);
        return network;
    } catch (...) {
        return {};
    }
}

std::uint64_t BaseRevision(const BaseCache& cache) noexcept { return cache.revision; }

namespace {

// The body of DirtyClosure over the road index, the topology facing and the cluster membership
// lookup, which come either built from scratch or from a BaseCache (same contents).
template <class Index, class Facing, class ClusterLookup>
[[nodiscard]] std::set<JunctionKey> ClosureCore(const NetworkDecisions& decisions, const DerivedNetwork& previous,
    const StoreDelta& delta, const Constants& k, const Index& index, const Facing& topology,
    const ClusterLookup& clustersFor) {
    std::set<JunctionKey> seed(delta.changedJunctions.begin(), delta.changedJunctions.end());
    seed.insert(delta.removedJunctions.begin(), delta.removedJunctions.end());
    for (const RoadKey road : delta.changedRoads) AddRoadJunctions(index, road, seed);   // (a)
    for (const RoadKey road : delta.removedRoads) AddRoadJunctions(index, road, seed);

    std::set<JunctionKey> dirty = seed;
    for (const JunctionKey key : seed) {   // (b) one ring
        if (const auto it = decisions.junctions.find(key); it != decisions.junctions.end())
            for (const Arm& arm : it->second.arms) AddRoadJunctions(index, arm.road, dirty);
        if (const auto it = previous.junctions.find(key); it != previous.junctions.end())
            for (const DerivedApproach& approach : it->second.approaches) AddRoadJunctions(index, approach.road, dirty);
    }

    // (e) P10 links: every junction on a walk from a seed junction, along each of its arms
    // (so through a Through seed in both directions). A link's length and its end classes
    // change only through a road or junction on it, and that element's junctions are seeds,
    // so these walks reach both ends of every changed link; the old cluster mates of the
    // junctions reached join through (d) below. Junctions a walk reaches start no walks of
    // their own: unbounded, that would close over the whole connected network.
    {
        std::vector<RoadKey> roads;
        std::vector<float> bodies;
        std::vector<JunctionKey> crossed;
        auto reach = [&dirty](const JunctionKey key, const std::vector<RoadKey>&, const std::vector<float>&) { dirty.insert(key); };
        for (const JunctionKey key : seed) {
            const Junction* junction = FindJunction(decisions, key);
            if (!junction) continue;
            for (std::size_t i = 0; i < junction->arms.size(); ++i)
                if (IsRoadFamily(decisions, junction->arms[i].road))
                    WalkFrom(decisions, topology, key, ArmRef{key, static_cast<std::uint32_t>(i)}, 0u, roads, bodies, crossed, reach);
        }
    }

    std::set<JunctionKey> expanded;
    for (bool grew = true; grew;) {   // (c), (d) to a fixed point
        grew = false;
        std::vector<JunctionKey> pending;
        for (const JunctionKey key : dirty)
            if (!expanded.contains(key)) pending.push_back(key);
        for (const JunctionKey key : pending) {
            expanded.insert(key);
            if (const std::vector<std::size_t>* list = clustersFor(key))
                for (const std::size_t c : *list)
                    for (const JunctionKey member : previous.clusters[c].members) grew = dirty.insert(member).second || grew;
            for (const JunctionKey member : LaneMergeChain(decisions, index, key, k))
                grew = dirty.insert(member).second || grew;
        }
    }
    std::erase_if(dirty, [&](const JunctionKey key) { return !decisions.junctions.contains(key); });
    return dirty;
}

}  // namespace

std::set<JunctionKey> DirtyClosure(const NetworkDecisions& decisions, const DerivedNetwork& previous,
    const StoreDelta& delta) {
    const auto k = LoadConstants();
    if (!k) {
        // The lane-merge chain walk cannot run: everything is dirty (a full re-derivation).
        std::set<JunctionKey> all;
        for (const auto& entry : decisions.junctions) all.insert(entry.first);
        return all;
    }
    RoadIndex index;
    for (const auto& [key, junction] : decisions.junctions)
        for (const Arm& arm : junction.arms) index[arm.road].insert(key);
    for (const auto& [key, junction] : previous.junctions)
        for (const DerivedApproach& approach : junction.approaches) index[approach.road].insert(key);
    const FacingMap topology = TopologyFacing(decisions);
    std::map<JunctionKey, std::vector<std::size_t>> clustersOf;
    for (std::size_t c = 0; c < previous.clusters.size(); ++c)
        for (const JunctionKey member : previous.clusters[c].members) clustersOf[member].push_back(c);
    const auto clustersFor = [&clustersOf](const JunctionKey key) -> const std::vector<std::size_t>* {
        const auto it = clustersOf.find(key);
        return it == clustersOf.end() ? nullptr : &it->second;
    };
    return ClosureCore(decisions, previous, delta, *k, index, topology, clustersFor);
}

std::set<JunctionKey> DirtyClosure(const NetworkDecisions& decisions, const DerivedNetwork& previous,
    const StoreDelta& delta, const BaseCache* cache) {
    if (!cache) return DirtyClosure(decisions, previous, delta);
    const auto k = LoadConstants();
    if (!k) {
        std::set<JunctionKey> all;
        for (const auto& entry : decisions.junctions) all.insert(entry.first);
        return all;
    }
    const OverlayIndex index = MakeOverlayIndex(decisions, delta, *cache);
    const OverlayFacing topology = MakeOverlayFacing(decisions, delta, index);
    const auto clustersFor = [cache](const JunctionKey key) -> const std::vector<std::size_t>* {
        const auto it = cache->clustersOf.find(key);
        return it == cache->clustersOf.end() ? nullptr : &it->second;
    };
    return ClosureCore(decisions, previous, delta, *k, index, topology, clustersFor);
}

DerivedNetwork DeriveIncremental(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const DerivedNetwork& previous, const StoreDelta& delta) noexcept {
    return DeriveIncremental(decisions, content, previous, delta, nullptr);
}

DerivedNetwork DeriveIncremental(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const DerivedNetwork& previous, const StoreDelta& delta, std::shared_ptr<const BaseCache>* outCache) noexcept {
    if (outCache) outCache->reset();
    try {
        const auto k = LoadConstants();
        if (!k) return {};
        const Prepass prepass = BuildPrepass(decisions, content, *k);
        const Context ctx{decisions, content, prepass, *k};
        const std::set<JunctionKey> closure = DirtyClosure(decisions, previous, delta);
        DerivedNetwork network;
        for (const auto& [key, junction] : decisions.junctions) {
            if (!closure.contains(key)) {
                const auto it = previous.junctions.find(key);
                if (it != previous.junctions.end() && Reusable(it->second, junction, ctx)) {
                    network.junctions.emplace(key, it->second);
                    continue;
                }
            }
            network.junctions.emplace(key, DeriveJunction(junction, ctx, &previous));
        }
        network.roads = DeriveRoads(decisions, content, prepass);
        network.clusters = prepass.clusters;
        network.entrances = DeriveEntrances(decisions, content);
        network.links = prepass.links;
        if (outCache) *outCache = MakeBase(decisions, network);
        return network;
    } catch (...) {
        return {};
    }
}

DerivedNetwork DeriveClosure(const NetworkDecisions& decisions, const ContentSnapshot& content,
    const DerivedNetwork& previous, const std::set<JunctionKey>& closure) noexcept {
    try {
        const auto k = LoadConstants();
        if (!k) return {};
        const Prepass prepass = BuildPrepass(decisions, content, *k);
        const Context ctx{decisions, content, prepass, *k};
        DerivedNetwork network;
        for (const JunctionKey key : closure)
            if (const auto it = decisions.junctions.find(key); it != decisions.junctions.end())
                network.junctions.emplace(key, DeriveJunction(it->second, ctx, &previous));
        network.clusters = prepass.clusters;
        network.links = prepass.links;
        return network;
    } catch (...) {
        return {};
    }
}

bool EqualDerived(const DerivedJunction& a, const DerivedJunction& b) noexcept {
    if (a.key != b.key || a.junctionClass != b.junctionClass || a.status != b.status || !SameReason(a.reason, b.reason) ||
        a.armSetSignature != b.armSetSignature || a.zipperController != b.zipperController ||
        a.ignoredDecisionRefs != b.ignoredDecisionRefs || a.cluster != b.cluster || a.conflicts != b.conflicts ||
        a.approaches.size() != b.approaches.size() || a.movements.size() != b.movements.size())
        return false;
    for (std::size_t i = 0; i < a.approaches.size(); ++i)
        if (!SameApproach(a.approaches[i], b.approaches[i])) return false;
    for (std::size_t i = 0; i < a.movements.size(); ++i)
        if (!SameMovement(a.movements[i], b.movements[i])) return false;
    return true;
}

std::uint64_t NetworkFingerprint(const DerivedNetwork& network) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'F');
    const auto mix = [&h](const std::uint64_t value) { h = id_hash::Mix(h, value); };
    mix(network.junctions.size());
    for (const auto& [key, j] : network.junctions) {
        mix(key);
        mix(static_cast<std::uint64_t>(j.junctionClass));
        mix(static_cast<std::uint64_t>(j.status));
        mix(j.cluster);
        mix(j.zipperController ? 1u : 0u);
        mix(j.approaches.size());
        for (const DerivedApproach& approach : j.approaches) {
            mix(approach.id);
            mix(approach.ports.size());
            for (const DerivedPort& port : approach.ports) {
                mix(port.lane);
                mix(static_cast<std::uint64_t>(port.travel));
                mix(port.dead ? 1u : 0u);
            }
        }
        mix(j.movements.size());
        for (const DerivedMovement& movement : j.movements) {
            mix(movement.id);
            mix(static_cast<std::uint64_t>(movement.kind));
            mix(movement.yields ? 1u : 0u);
            mix(static_cast<std::uint64_t>(movement.turn));
            mix(static_cast<std::uint64_t>(movement.withdrawn));
            mix(movement.allowed.size());
            for (const CategoryId category : movement.allowed) mix(category);
        }
        mix(j.conflicts.size());
        for (const auto& [first, second] : j.conflicts) {
            mix(first);
            mix(second);
        }
    }
    mix(network.roads.size());
    for (const auto& [key, road] : network.roads) {
        mix(key);
        mix(static_cast<std::uint64_t>(road.surface));
        mix(road.lanes.size());
        for (const LaneId lane : road.lanes) mix(lane);
    }
    mix(network.clusters.size());
    for (const DerivedCluster& cluster : network.clusters) {
        mix(cluster.id);
        mix(cluster.members.size());
        for (const JunctionKey member : cluster.members) mix(member);
    }
    mix(network.entrances.size());
    for (const DerivedEntrance& entrance : network.entrances) {
        mix(entrance.id);
        mix(entrance.junction);
        mix(static_cast<std::uint64_t>(entrance.usableRole));
        mix(entrance.reason ? 1u : 0u);
        mix(entrance.lanes.size());
        for (const LaneId lane : entrance.lanes) mix(lane);
    }
    return id_hash::Finish(h);
}

}  // namespace wo_infrastructure::builder::road_builder::derivation
