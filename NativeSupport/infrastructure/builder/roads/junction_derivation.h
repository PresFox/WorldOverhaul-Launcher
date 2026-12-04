#pragma once

// Managed road builder: pure junction derivation, control clusters and ids
// (PLAN.md §3.4, §3.4.3, §3.4.6, §10.1 I1-I15; P3_CONTRACT.md §7).
// Owner: P3 worker B. The API below is FROZEN (contract §7). Amended by
// JUNCTION_ROUND.md C0.1 (append-only fields).
//
// Pure C++20: reads only the decision model and the content snapshot from
// network_model.h. No Windows, native, C3D, registry, mirror or logging.
// Deterministic: ordered containers only, ids from network_model.h hashes.
// Derivation never modifies decisions (AN6): stored pairings and controls
// that no longer fit are skipped and counted in ignoredDecisionRefs.
//
// Implementation defaults (not user decisions):
// - Cut-backs are the P3 estimate (contract §7); worker C replaces them with
//   BuildManagedJunctionBoundaries.
// - DerivedApproach::outward is taken at the arm station (before the
//   cut-back), so it is stable while neighbours change; origin and port
//   positions are at the cut-back station.
// - DerivedRoad::lanes lists every profile lane except Divider, in profile
//   order. DerivedRoad::cutbacks lists one entry per junction incidence in
//   station order (at an interior station: the HostBefore entry first).
// - DerivedJunction::decisionRevision hashes the junction's revision with the
//   revision of every arm road; contentRevisions lists each distinct arm road
//   once, ascending (UINT64_MAX for missing content).
// - Port categories are the profile supports; `allowed`, `crossing` and
//   `allowedCrossing` apply the stored lane overrides (JUNCTION_ROUND.md C1.1).

#include "builder/roads/network_model.h"

#include <cstdint>
#include <map>
#include <memory>
#include <optional>
#include <set>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::road_builder::derivation {

enum class DerivationStatus : std::uint8_t { Ok, Degraded, ReusedLastGood, DeadEndedByFailure };

// JUNCTION_ROUND.md C0.1. Capability bits from categories, as DeriveManagedLaneCapabilities reads `supports`
// (managed_endpoint_tail.cpp:33-57) without lane features: Road = ROAD_VEHICLES or VEHICLES; Pedestrian =
// PEDESTRIAN or PEDESTRIANS; Tram = TRAMS; Trolley = TROLLEYBUSES; ALL = all four.
enum class Capability : std::uint8_t { None = 0, Road = 1, Pedestrian = 2, Tram = 4, Trolley = 8 };
// JUNCTION_ROUND.md C1.7. Straight, Left or Right: Classify's geometry (managed_junction.cpp:164-191) at Side and
// Intersection, and in the Degraded fallback; the branch side of a LaneMergeSplit. None: the adapter maps the kind.
enum class TurnLabel : std::uint8_t { None = 0, Straight = 1, Left = 2, Right = 3 };

struct DerivedPort final {
    LaneId lane{};
    std::uint32_t laneIndex{NoLane};       // definition lane index
    LaneKind kind{};
    LaneTravel travel{};
    Vec3 position;
    float widthMeters{};
    std::vector<CategoryId> categories;    // sorted, unique
    bool dead{};                           // direction conflict (incl. an unreachable wrong-way lane-merge ramp lane) or unused lane-merge branch lane
    // JUNCTION_ROUND.md C1.1 (J1, J3): the lane's access, as content publishes it (C5). All sorted, unique.
    std::vector<CategoryId> allowed;          // the override's longitudinal list intersected with `categories`,
                                              // else `categories`
    std::vector<CategoryId> crossing;         // the profile crossing list
    std::vector<CategoryId> allowedCrossing;  // the override's crossing list, else `crossing`
};

// JUNCTION_ROUND.md C1.1: a Divider lane of an arm. Dividers carry no port; the divider rule (C1.4) and the crosswalk
// rule (C2) read them.
struct DerivedDivider final {
    std::uint32_t laneIndex{NoLane};          // definition lane index
    Vec3 position;                            // as a port: origin + LateralOf(tangent at the cut) * centreOffsetMeters
    float widthMeters{};
    std::vector<CategoryId> crossing;         // sorted, unique
    std::vector<CategoryId> allowedCrossing;  // the override's crossing list, else `crossing`
};

struct DerivedApproach final {
    ApproachId id{};
    std::uint32_t arm{NoArm};
    RoadKey road{};
    RoadEnd side{};                        // the road side that meets the junction
    Vec3 origin;                           // centreline at the cut-back station
    Vec3 outward;                          // horizontal unit, from the junction into the road
    float cutbackMeters{};                 // clamped
    std::vector<DerivedPort> ports;        // profile order, Divider lanes excluded
    std::vector<DerivedDivider> dividers;  // JUNCTION_ROUND.md C1.1; profile order
};

struct DerivedMovement final {
    MovementId id{};
    std::uint32_t fromArm{}, fromLane{}, toArm{}, toLane{};  // lanes = definition lane indices
    MovementKind kind{};
    std::vector<CategoryId> categories;    // supported: both ports' categories, narrowed by every crossed
                                           // divider (C1.4); sorted, unique
    bool yields{};
    // JUNCTION_ROUND.md C0.1 (J1, J3)
    std::vector<CategoryId> allowed;          // both ports' `allowed`, narrowed by crossed dividers (C1.4) and the
                                              // turn-lane allocation (C1.6); sorted, unique
    std::uint8_t withdrawn{};                 // Capability bits the divider and opposing rules removed (C1.4); a
                                              // same-arm Crossing withdraws every bit but Pedestrian (C2)
    TurnLabel turn{TurnLabel::None};
};

// JUNCTION_ROUND.md C0.1 (C1.1, C5): the parts of a stored LaneOverride that take effect. The one override rule of
// both readers: the derivation (C1.1) and content (lane_override_edits::EditsOf, C5.1). A part lane_policy::Apply
// would refuse (managed_lane_policy.h:78-116) is dropped here, so neither reader applies it.
struct UsableOverride final {
    LaneDirection direction{LaneDirection::None};  // the lane's direction for both readers
    bool directionPart{};                          // the override's direction, markings, origin and sign apply
    std::optional<LaneAccess> access;              // canonical lists (C1.1); nullopt: no access override
    bool refused{};                                // a stored part was dropped or narrowed (C5.4 logs it)
};
[[nodiscard]] UsableOverride UsableLaneOverride(const LaneProfile& lane, const LaneOverride* o);

struct DerivedJunction final {
    JunctionKey key{};
    JunctionClass junctionClass{};
    DerivationStatus status{};
    const char* reason{};                  // static snake_case; null when Ok
    std::uint64_t armSetSignature{};       // road, where, quantised station, kind per arm
    std::uint64_t decisionRevision{};      // runtime (ignored by EqualDerived / NetworkFingerprint)
    std::vector<std::pair<RoadKey, std::uint64_t>> contentRevisions;  // runtime, same
    std::vector<DerivedApproach> approaches;   // arm index order
    std::vector<DerivedMovement> movements;    // sorted by id
    std::vector<std::pair<MovementId, MovementId>> conflicts;  // (smaller, larger), sorted, unique
    bool zipperController{};               // OD-21 lane-drop merge present
    std::uint32_t ignoredDecisionRefs{};   // stored pairings / controls / through pair that did not fit
    ClusterId cluster{};                   // 0 = not in a cluster
};

struct DerivedRoad final {
    RoadKey key{};
    std::uint32_t splitGeneration{};
    RoadSurface surface{};
    std::vector<LaneId> lanes;
    std::vector<std::pair<float, float>> cutbacks;   // (station, metres), clamped
};

struct DerivedCluster final {
    ClusterId id{};
    std::vector<JunctionKey> members;      // 2+ members, sorted
};

struct DerivedEntrance final {
    EntranceId id{};
    std::uint64_t building{};
    std::uint32_t connector{};
    JunctionKey junction{};
    std::vector<LaneId> lanes;             // lanes serving usableRole, profile order
    AccessRole usableRole{};               // declared ∩ available (declared when reason is set)
    const char* reason{};                  // static; null when usable
};

// P10 (G1, G2, G13): the road body between two junction mouths, walked across
// Through/ThroughPartition junctions (at most LinkWalkMaxHops). Always recomputed, like
// roads and clusters; not part of EqualDerived or NetworkFingerprint.
struct DerivedLink final {
    JunctionKey from{}, to{};          // the two end junctions, from < to
    std::vector<RoadKey> roads;        // walk order from `from`
    float meters{};                    // body length between the clamped mouths
    bool controlled{};                 // IsControlledClass at both ends
};

struct DerivedNetwork final {
    std::map<JunctionKey, DerivedJunction> junctions;
    std::map<RoadKey, DerivedRoad> roads;
    std::vector<DerivedCluster> clusters;      // sorted by first member
    std::vector<DerivedEntrance> entrances;    // sorted by (building, connector)
    std::vector<DerivedLink> links;  // P10: sorted by (from, to, roads), unique
};

// Full derivation. previous is used only for last-good reuse of failed
// junctions (same key and armSetSignature). An internal allocation failure
// returns an empty network.
[[nodiscard]] DerivedNetwork DeriveNetwork(const NetworkDecisions&, const ContentSnapshot&,
    const DerivedNetwork* previous = nullptr) noexcept;  // previous: last-good only

// §3.4.6: delta junctions; (a) junctions of every changed or removed road;
// (b) one ring: every junction on a road of an (a)/delta junction; then, to a
// fixed point, (c) lane-merge chains through Through junctions (12 hops /
// 80 m, junction positions) and (d) every member of a previous cluster that
// contains a dirty junction. Only junctions present in the decisions.
[[nodiscard]] std::set<JunctionKey> DirtyClosure(const NetworkDecisions&, const DerivedNetwork& previous,
    const StoreDelta&);

// Recomputes the closure; reuses every other previous junction whose
// decision revision, content revisions, clamped cut-backs and cluster match.
// Roads, clusters and entrances are always recomputed (cheap). Equals
// DeriveNetwork with the same previous.
[[nodiscard]] DerivedNetwork DeriveIncremental(const NetworkDecisions&, const ContentSnapshot&,
    const DerivedNetwork& previous, const StoreDelta&) noexcept;

// Ignores decisionRevision and contentRevisions.
[[nodiscard]] bool EqualDerived(const DerivedJunction&, const DerivedJunction&) noexcept;
// Hash in key order of approach ids, port lane ids and travel, movement ids,
// kinds, turn labels, withdrawn bits and allowed lists, conflicts, road lane
// ids, cluster and entrance ids (plus key, class, status and dead flags).
// Revision fields are ignored.
[[nodiscard]] std::uint64_t NetworkFingerprint(const DerivedNetwork&) noexcept;

// The preview scratch (2026-10-26): only the `closure` junctions present in the
// decisions, each derived as DeriveIncremental derives a closure junction (same
// prepass, previous for last-good reuse), plus clusters and links. Roads,
// entrances and every other junction are left out, so a reader looks up closure
// keys only. Skips DeriveIncremental's per-junction reuse check, which costs
// ~25 ms per call on a 2.4k-junction network. Failure returns an empty network.
[[nodiscard]] DerivedNetwork DeriveClosure(const NetworkDecisions&, const ContentSnapshot&,
    const DerivedNetwork& previous, const std::set<JunctionKey>& closure) noexcept;

// ---------------------------------------------------------------- preview cache (2026-10-27, append-only)

// Immutable per-apply data a preview's DirtyClosure would otherwise rebuild from the whole
// committed network: the road -> junction indexes (arms of the decisions, approaches of the
// derived network), the topology facing map and the cluster membership. Opaque; built by the
// overloads below from the decisions and the network they return.
struct BaseCache;

// As DeriveNetwork / DeriveIncremental; additionally *outCache (when not null) receives the cache
// of (decisions, the returned network), null when the derivation failed.
[[nodiscard]] DerivedNetwork DeriveNetwork(const NetworkDecisions&, const ContentSnapshot&,
    const DerivedNetwork* previous, std::shared_ptr<const BaseCache>* outCache) noexcept;
[[nodiscard]] DerivedNetwork DeriveIncremental(const NetworkDecisions&, const ContentSnapshot&,
    const DerivedNetwork& previous, const StoreDelta&, std::shared_ptr<const BaseCache>* outCache) noexcept;

// NetworkDecisions::revision of the decisions the cache was built from.
[[nodiscard]] std::uint64_t BaseRevision(const BaseCache&) noexcept;

// The same set as DirtyClosure(decisions, previous, delta), computed against the cache of the
// committed decisions and `previous` (the network the cache was built with). The caller checks
// that the delta is relative to those decisions (store revision + 1, no remaps). A null cache
// is the full DirtyClosure.
[[nodiscard]] std::set<JunctionKey> DirtyClosure(const NetworkDecisions&, const DerivedNetwork& previous,
    const StoreDelta&, const BaseCache*);

}  // namespace wo_infrastructure::builder::road_builder::derivation
