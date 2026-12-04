#pragma once

// Managed road builder: decision model, content snapshot and id hashing
// (PLAN.md §3.2, §3.3.6, §3.4.4, §5.1; P3_CONTRACT.md).
//
// FROZEN contract block for P3 workers A and B. Change it only through the
// integrator. Pure C++20: no Windows, native, C3D, registry or mirror headers
// (only the dependency-free traffic_policy_types.h). The library never logs;
// it returns static reason strings that the runtime logs later.
//
// Persisted versus runtime: every field is persisted in
// worldoverhaul_network.state unless its comment says "runtime". Runtime
// fields are ignored by EqualDecisions and DecisionsFingerprint.
//
// Lane data is a plain value copy of the registry road profile
// (inew/registry_queries.h GetRoadProfile: LaneDefinition directionValue,
// centerOffsetMeters, widthMeters, kind, supports, crossing). The adapter that
// makes that copy lives outside this library (P5b); this library never links
// the registry.

#include "router/traffic/traffic_policy_types.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <limits>
#include <map>
#include <memory>
#include <optional>
#include <set>
#include <span>
#include <string_view>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::road_builder {

// ---------------------------------------------------------------- keys, ids

using RoadKey = std::uint64_t;      // builder-assigned, persisted, never reused in a save
using JunctionKey = std::uint64_t;  // same rules
using LaneId = std::uint64_t;       // hashed (HashLaneId); 0 = none / removed
using ApproachId = std::uint64_t;   // hashed (HashApproachId)
using MovementId = std::uint64_t;   // hashed (HashMovementId)
using ClusterId = std::uint64_t;    // hashed (HashClusterId); derived, never persisted
using EntranceId = std::uint64_t;   // hashed (HashEntranceId)
using CategoryId = std::uint32_t;   // traffic category id, resolved by the adapter

inline constexpr RoadKey NoRoad = 0;
inline constexpr JunctionKey NoJunction = 0;
inline constexpr LaneId NoLaneId = 0;
inline constexpr std::uint32_t NoLane = std::numeric_limits<std::uint32_t>::max();
inline constexpr std::uint32_t NoArm = std::numeric_limits<std::uint32_t>::max();

// ---------------------------------------------------------------- constants

inline constexpr std::uint32_t StateFormatVersion = 5;       // $NETWORK_STATE (2: $ARM seamOffsetMeters; 3: $IMPORT_RULES;
                                                             // 4: $DEFINITION row per $ROAD, ROAD_FILE_READER CONTRACT §6.2;
                                                             // 5: $ARM seamTailX/Z, the T tail)
// The version of the native-import rules (topology_import: junction classification, footpath link and bridge rules). A state
// file records the version its imported junctions were last checked with ($IMPORT_RULES); a file that records less (an older
// file reads as 0) has its untouched imported junctions re-checked by the current rules at load. Raise it with every
// import-rule change that can alter or reject a junction. 1: course-based Side choice, failure list, bridge-arm footpath rule.
inline constexpr std::uint32_t ImportRuleVersion = 1;
inline constexpr std::uint32_t OrphanRetentionSaves = 3;     // OD-11
inline constexpr float ThroughCoincideMeters = 0.01f;        // I3
inline constexpr float MinimumArcMeters = 0.05f;             // I4 epsilon
inline constexpr float StationEpsilonMeters = 0.001f;        // station equality
inline constexpr float MinimumCutbackMeters = 1.0f;          // the cut-back mouth factor and the lane-merge chain
                                                             // limits are builder constants (junction_derivation.cpp)
inline constexpr float FixtureSampleSpacingMeters = 4.0f;    // R26 (native T split spacing)
// P10 (P10_CONTRACT.md §1.1). G1: R19's longest road vehicle chain (bust_skd_9Tr_po1e,
// 19.55 m; L-P3 may raise it) plus gap and stopping margin. A link between two controlled
// junctions shorter than ControlledLinkMinimumMeters joins them in one control cluster.
inline constexpr float LongestRoadVehicleMeters = 19.6f;
inline constexpr float ControlledLinkMinimumMeters = 25.0f;
inline constexpr unsigned LinkWalkMaxHops = 4;           // G1 walk across Through/ThroughPartition
inline constexpr float MinimumBodyMeters = 0.5f;         // G4: a shorter road body clusters its two junctions
inline constexpr float BackwardStationMeters = 0.01f;    // G4
// G2/G13: Lc = clamp(LaneChangeComfortSeconds x speed, Minimum, Maximum) m; mirrors
// traffic_navigation.h kLaneChangeComfort* and kGentleExitMeters.
inline constexpr float LaneChangeComfortSeconds = 3.0f;
inline constexpr float LaneChangeMinimumMeters = 25.0f;
inline constexpr float LaneChangeMaximumMeters = 100.0f;
inline constexpr float GentleExitMeters = 40.0f;

// ---------------------------------------------------------------- enums
// Numeric values are fixed: they feed the id hashes. Never reorder or reuse.

enum class RoadFamily : std::uint8_t { Road = 0, Footpath = 4 };  // = native manager
enum class RoadEnd : std::uint8_t { A = 0, B = 1 };
enum class ArmWhere : std::uint8_t { A = 0, B = 1, Interior = 2 };
enum class ArmKind : std::uint8_t { End = 0, Branch = 1, HostBefore = 2, HostAfter = 3, Footpath = 4 };
enum class JunctionClass : std::uint8_t {
    DeadEnd = 0, Through = 1, ThroughPartition = 2, Side = 3, Intersection = 4,
    LaneMerge = 5, FootpathCrossing = 6,
};
// P10 (G1, G6): the classes that grant conflicting movements.
[[nodiscard]] constexpr bool IsControlledClass(const JunctionClass c) noexcept {
    return c == JunctionClass::Side || c == JunctionClass::Intersection ||
           c == JunctionClass::LaneMerge || c == JunctionClass::FootpathCrossing;
}
enum class RoadState : std::uint8_t { Live = 0, PendingDemolition = 1 };
// Same order as wo_infrastructure::registry::LaneDirection.
enum class LaneDirection : std::uint8_t { AToB = 0, BToA = 1, Both = 2, None = 3 };
enum class LaneKind : std::uint8_t { Vehicle = 0, Pedestrian = 1, Divider = 2, Other = 3 };
enum class LaneTravel : std::uint8_t { None = 0, Arriving = 1, Departing = 2, Both = 3 };
enum class StructureKind : std::uint8_t { Bridge = 0, Tunnel = 1 };
// Derived per road (surface.h); Demolishing closes lanes like NewConstruction.
enum class RoadSurface : std::uint8_t {
    Impassable = 0, NewConstruction = 1, Upgrade = 2, Finished = 3, Demolishing = 4,
};
enum class MovementKind : std::uint8_t {
    Continue = 0,        // Through 1:1 continuation, no controller
    Merge = 1,           // OD-21 lane-drop zipper merge (yields, conflict zone)
    Turn = 2,            // Side / Intersection vehicle movement
    LaneMergeJoin = 3,   // lane-merge branch lane -> host lane
    LaneMergeSplit = 4,  // host lane -> lane-merge branch lane
    Pedestrian = 5,      // pedestrian lane to pedestrian lane
    Crossing = 6,        // OD-3a footpath crossing of the host
    UTurn = 7,           // OD-8/DM-12 (P10): same arm, an arriving lane onto a departing lane
};
enum class AccessRole : std::uint8_t { Ingress = 0, Egress = 1, Both = 2 };

// ---------------------------------------------------------------- tokens
// State-file tokens (upper case written, parsed without regard to case).

template <class E> struct TokenEntry final {
    E value;
    std::string_view token;
};

inline constexpr TokenEntry<JunctionClass> JunctionClassTokens[] = {
    {JunctionClass::DeadEnd, "DEAD_END"}, {JunctionClass::Through, "THROUGH"},
    {JunctionClass::ThroughPartition, "THROUGH_PARTITION"}, {JunctionClass::Side, "SIDE"},
    {JunctionClass::Intersection, "INTERSECTION"}, {JunctionClass::LaneMerge, "LANE_MERGE"},
    {JunctionClass::FootpathCrossing, "FOOTPATH_CROSSING"},
};
inline constexpr TokenEntry<ArmKind> ArmKindTokens[] = {
    {ArmKind::End, "END"}, {ArmKind::Branch, "BRANCH"}, {ArmKind::HostBefore, "HOST_BEFORE"},
    {ArmKind::HostAfter, "HOST_AFTER"}, {ArmKind::Footpath, "FOOTPATH"},
};
inline constexpr TokenEntry<ArmWhere> ArmWhereTokens[] = {
    {ArmWhere::A, "A"}, {ArmWhere::B, "B"}, {ArmWhere::Interior, "I"},
};
inline constexpr TokenEntry<RoadState> RoadStateTokens[] = {
    {RoadState::Live, "LIVE"}, {RoadState::PendingDemolition, "PENDING_DEMOLITION"},
};
inline constexpr TokenEntry<LaneDirection> LaneDirectionTokens[] = {
    {LaneDirection::AToB, "A_TO_B"}, {LaneDirection::BToA, "B_TO_A"},
    {LaneDirection::Both, "BOTH"}, {LaneDirection::None, "NONE"},
};
inline constexpr TokenEntry<StructureKind> StructureKindTokens[] = {
    {StructureKind::Bridge, "BRIDGE"}, {StructureKind::Tunnel, "TUNNEL"},
};
inline constexpr TokenEntry<traffic::PriorityRule> PriorityRuleTokens[] = {
    {traffic::PriorityRule::Uncontrolled, "UNCONTROLLED"}, {traffic::PriorityRule::Priority, "PRIORITY"},
    {traffic::PriorityRule::Yield, "YIELD"}, {traffic::PriorityRule::Stop, "STOP"},
};

namespace detail {
[[nodiscard]] constexpr char Upper(const char c) noexcept {
    return c >= 'a' && c <= 'z' ? static_cast<char>(c - 'a' + 'A') : c;
}
[[nodiscard]] constexpr bool EqualsNoCase(const std::string_view a, const std::string_view b) noexcept {
    if (a.size() != b.size()) return false;
    for (std::size_t i = 0; i < a.size(); ++i)
        if (Upper(a[i]) != Upper(b[i])) return false;
    return true;
}
template <class E, std::size_t N>
[[nodiscard]] constexpr std::string_view TokenOf(const TokenEntry<E> (&table)[N], const E value) noexcept {
    for (const auto& entry : table)
        if (entry.value == value) return entry.token;
    return {};
}
template <class E, std::size_t N>
[[nodiscard]] constexpr bool ParseOf(const TokenEntry<E> (&table)[N], const std::string_view text, E& out) noexcept {
    for (const auto& entry : table)
        if (EqualsNoCase(entry.token, text)) { out = entry.value; return true; }
    return false;
}
}  // namespace detail

[[nodiscard]] constexpr std::string_view Token(const JunctionClass v) noexcept { return detail::TokenOf(JunctionClassTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const ArmKind v) noexcept { return detail::TokenOf(ArmKindTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const ArmWhere v) noexcept { return detail::TokenOf(ArmWhereTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const RoadState v) noexcept { return detail::TokenOf(RoadStateTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const LaneDirection v) noexcept { return detail::TokenOf(LaneDirectionTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const StructureKind v) noexcept { return detail::TokenOf(StructureKindTokens, v); }
[[nodiscard]] constexpr std::string_view Token(const traffic::PriorityRule v) noexcept { return detail::TokenOf(PriorityRuleTokens, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, JunctionClass& v) noexcept { return detail::ParseOf(JunctionClassTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, ArmKind& v) noexcept { return detail::ParseOf(ArmKindTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, ArmWhere& v) noexcept { return detail::ParseOf(ArmWhereTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, RoadState& v) noexcept { return detail::ParseOf(RoadStateTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, LaneDirection& v) noexcept { return detail::ParseOf(LaneDirectionTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, StructureKind& v) noexcept { return detail::ParseOf(StructureKindTokens, t, v); }
[[nodiscard]] constexpr bool ParseToken(const std::string_view t, traffic::PriorityRule& v) noexcept { return detail::ParseOf(PriorityRuleTokens, t, v); }

// ---------------------------------------------------------------- geometry
// Stations are plan-view (XZ) arc lengths in metres from end A along the
// road's native centreline (implementation default; native T spacing is
// measured in plan view, R26). Heights are interpolated, never measured.

struct Vec3 final {
    float x{};
    float y{};
    float z{};
    bool operator==(const Vec3&) const = default;
};

[[nodiscard]] inline Vec3 operator+(const Vec3 a, const Vec3 b) noexcept { return {a.x + b.x, a.y + b.y, a.z + b.z}; }
[[nodiscard]] inline Vec3 operator-(const Vec3 a, const Vec3 b) noexcept { return {a.x - b.x, a.y - b.y, a.z - b.z}; }
[[nodiscard]] inline Vec3 operator*(const Vec3 a, const float s) noexcept { return {a.x * s, a.y * s, a.z * s}; }

[[nodiscard]] inline float PlanDistance(const Vec3 a, const Vec3 b) noexcept {
    const float dx = b.x - a.x, dz = b.z - a.z;
    return std::sqrt(dx * dx + dz * dz);
}
// Unit horizontal direction, or nullopt below 1e-6 m.
[[nodiscard]] inline std::optional<Vec3> PlanUnit(const Vec3 d) noexcept {
    const float length = std::sqrt(d.x * d.x + d.z * d.z);
    if (!(length > 1e-6f) || !std::isfinite(length)) return std::nullopt;
    return Vec3{d.x / length, 0.0f, d.z / length};
}
// Lateral unit of a horizontal unit tangent: (t.z, 0, -t.x). A lane's
// centreOffsetMeters is measured along this vector, looking from A toward B.
[[nodiscard]] inline Vec3 LateralOf(const Vec3 tangent) noexcept { return {tangent.z, 0.0f, -tangent.x}; }

// Cumulative plan-view stations, one per sample (stations[0] = 0).
[[nodiscard]] inline std::vector<float> CumulativeStations(const std::span<const Vec3> samples) {
    std::vector<float> stations;
    stations.reserve(samples.size());
    float total = 0.0f;
    for (std::size_t i = 0; i < samples.size(); ++i) {
        if (i) total += PlanDistance(samples[i - 1], samples[i]);
        stations.push_back(total);
    }
    return stations;
}

struct StationPoint final {
    Vec3 position;               // interpolated, height included
    Vec3 tangent;                // horizontal unit, A -> B
    std::uint32_t interval{};    // samples [interval, interval + 1]
    float fraction{};            // 0..1 inside the interval
};

// nullopt for fewer than 2 samples, mismatched spans, a non-finite station,
// a station outside [0, length + StationEpsilonMeters] or no usable tangent.
[[nodiscard]] inline std::optional<StationPoint> PointAtStation(const std::span<const Vec3> samples,
    const std::span<const float> stations, const float station) noexcept {
    if (samples.size() < 2 || stations.size() != samples.size() || !std::isfinite(station) ||
        station < 0.0f || station > stations.back() + StationEpsilonMeters) return std::nullopt;
    const auto upper = std::upper_bound(stations.begin(), stations.end(), station);
    std::size_t i = upper == stations.begin() ? 0 : static_cast<std::size_t>(upper - stations.begin()) - 1;
    if (i >= samples.size() - 1) i = samples.size() - 2;
    const float span = stations[i + 1] - stations[i];
    const float f = span > 0.0f ? std::clamp((station - stations[i]) / span, 0.0f, 1.0f) : 0.0f;
    std::optional<Vec3> tangent = PlanUnit(samples[i + 1] - samples[i]);
    for (std::size_t back = i; !tangent && back > 0; --back) tangent = PlanUnit(samples[back] - samples[back - 1]);
    for (std::size_t ahead = i + 1; !tangent && ahead + 1 < samples.size(); ++ahead)
        tangent = PlanUnit(samples[ahead + 1] - samples[ahead]);
    if (!tangent) return std::nullopt;
    return StationPoint{samples[i] + (samples[i + 1] - samples[i]) * f, *tangent,
        static_cast<std::uint32_t>(i), f};
}

// Centimetre quantisation for hashes and fingerprints (non-finite -> INT64_MIN).
[[nodiscard]] inline std::int64_t QuantizeCentimetres(const float metres) noexcept {
    if (!std::isfinite(metres)) return std::numeric_limits<std::int64_t>::min();
    const double clamped = std::clamp(static_cast<double>(metres) * 100.0, -1e15, 1e15);
    return static_cast<std::int64_t>(std::llround(clamped));
}

// ---------------------------------------------------------------- id hashing (§3.4.4, OD-13)
// FNV-1a 64 over each value's 8 little-endian bytes after a tag byte, then
// the splitmix64 finalizer; 0 is mapped to 1. Pure and platform-independent.

namespace id_hash {
inline constexpr std::uint64_t Offset = 0xcbf29ce484222325ull;
inline constexpr std::uint64_t Prime = 0x100000001b3ull;
[[nodiscard]] constexpr std::uint64_t Mix(std::uint64_t h, const std::uint64_t value) noexcept {
    for (int i = 0; i < 8; ++i) {
        h ^= (value >> (8 * i)) & 0xFFull;
        h *= Prime;
    }
    return h;
}
[[nodiscard]] constexpr std::uint64_t Finish(std::uint64_t h) noexcept {
    h ^= h >> 30; h *= 0xbf58476d1ce4e5b9ull;
    h ^= h >> 27; h *= 0x94d049bb133111ebull;
    h ^= h >> 31;
    return h ? h : 1;
}
template <class... V>
[[nodiscard]] constexpr std::uint64_t Combine(const std::uint8_t tag, const V... values) noexcept {
    std::uint64_t h = Mix(Offset, tag);
    ((h = Mix(h, static_cast<std::uint64_t>(values))), ...);
    return Finish(h);
}
}  // namespace id_hash

[[nodiscard]] constexpr LaneId HashLaneId(const RoadKey road, const std::uint32_t splitGeneration,
    const std::uint32_t definitionLaneIndex) noexcept {
    return id_hash::Combine('L', road, splitGeneration, definitionLaneIndex);
}
// Station is hashed only for Interior arms; road ends hash 0.
[[nodiscard]] inline ApproachId HashApproachId(const JunctionKey junction, const std::uint32_t arm,
    const RoadKey road, const std::uint32_t splitGeneration, const ArmWhere where, const float station) noexcept {
    const std::int64_t q = where == ArmWhere::Interior ? QuantizeCentimetres(station) : 0;
    return id_hash::Combine('A', junction, arm, road, splitGeneration, where, q);
}
// One arm's road incidence, the movement-id basis for an approach (I14). It
// never hashes the arm index: road key, the road's split generation, where,
// the road side meeting the junction (keeps a HostBefore / HostAfter pair
// apart) and, for Interior arms only, the quantised station. A split ((R,B)
// becomes (R',B) at the same arm index) and a lane-count change (both bump
// splitGeneration) give a new incidence; renumbering after an arm is deleted
// leaves it unchanged.
[[nodiscard]] inline std::uint64_t HashArmIncidence(const RoadKey road, const std::uint32_t splitGeneration,
    const ArmWhere where, const RoadEnd side, const float station) noexcept {
    const std::int64_t q = where == ArmWhere::Interior ? QuantizeCentimetres(station) : 0;
    return id_hash::Combine('I', road, splitGeneration, where, side, q);
}
// From and to are arm incidences (HashArmIncidence) and lane ids (HashLaneId),
// never arm or definition lane indices, so arm renumbering, a split and a
// lane-count change never reuse an id for other geometry (I14), and an
// unchanged movement keeps its id across unrelated edits (I6).
[[nodiscard]] constexpr MovementId HashMovementId(const JunctionKey junction, const std::uint64_t fromIncidence,
    const LaneId fromLane, const std::uint64_t toIncidence, const LaneId toLane, const MovementKind kind) noexcept {
    return id_hash::Combine('M', junction, fromIncidence, fromLane, toIncidence, toLane, kind);
}
// Graph-node basis for one lane end (worker C hashes nodes and edges from it).
[[nodiscard]] constexpr std::uint64_t HashLaneEndId(const LaneId lane, const RoadEnd end) noexcept {
    return id_hash::Combine('N', lane, end);
}
// Members must be sorted ascending and unique.
[[nodiscard]] constexpr ClusterId HashClusterId(const std::span<const JunctionKey> sortedMembers) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'C');
    for (const auto key : sortedMembers) h = id_hash::Mix(h, key);
    return id_hash::Finish(h);
}
// building = the stable building identity the adapter supplies (R20).
[[nodiscard]] constexpr EntranceId HashEntranceId(const std::uint64_t building, const std::uint32_t connector) noexcept {
    return id_hash::Combine('E', building, connector);
}

// ---------------------------------------------------------------- decisions (§3.2)

struct DefinitionIdentity final {
    std::int32_t manager{-1};   // 0 roads, 4 footpaths
    std::int32_t mainType{};
    std::int32_t subType{};
    auto operator<=>(const DefinitionIdentity&) const = default;
};

struct LaneAccess final {                 // user access lists (accessEdited)
    std::vector<CategoryId> longitudinal;
    std::vector<CategoryId> crossing;
    bool operator==(const LaneAccess&) const = default;
};

struct LaneUserConditions final {         // user-set only; construction surfaces are derived
    bool passable{true};
    bool changeAcrossLeft{true};
    bool changeAcrossRight{true};
    bool operator==(const LaneUserConditions&) const = default;
};

// One user decision on one definition lane ($LANE). Never stores derived state.
struct LaneOverride final {
    std::uint32_t laneIndex{NoLane};               // definition lane index
    bool followRegistry{true};                     // true: direction below is ignored
    LaneDirection direction{LaneDirection::None};  // A_TO_B or B_TO_A when !followRegistry
    bool oneWayMarkings{};
    float markingOriginMeters{};
    float markingStationSign{1.0f};
    bool directionPolicy{};
    std::optional<LaneAccess> access;
    std::optional<LaneUserConditions> userConditions;
    bool operator==(const LaneOverride&) const = default;
};

// Bridge or tunnel decisions of one road (a bridge or tunnel definition's road only, RoadProfile::structureKind;
// DM-14, OD-27).
struct Structure final {
    StructureKind kind{StructureKind::Bridge};
    std::uint32_t planRule{};                  // planner rule version; 0 = imported
    std::vector<float> pillarStations;         // Bridge: ascending, in [0, length]
    std::array<bool, 2> portal{};              // Tunnel: [A, B]
    std::uint64_t recordsFp{};                 // fingerprint of the last emitted records
    std::uint32_t flags{};                     // reserved, round-tripped
    bool operator==(const Structure&) const = default;
};

struct TemplateProvenance final {              // $TEMPLATE (P6 fills it)
    std::uint64_t templateId{};
    std::uint64_t instanceId{};
    bool operator==(const TemplateProvenance&) const = default;
};

struct Road final {
    RoadKey key{NoRoad};
    RoadFamily family{RoadFamily::Road};
    std::int32_t mainType{};
    std::int32_t subType{};
    std::array<JunctionKey, 2> endJunction{};  // [A, B]; every end has a junction (OD-6)
    std::uint32_t splitGeneration{};           // +1 on every split and lane-count change
    RoadState state{RoadState::Live};          // diagnostics only at load (native wins, §5.1)
    double pendingSinceGameTime{};             // runtime (derived from the native work object)
    std::vector<LaneOverride> laneOverrides;   // ascending laneIndex, unique
    bool roundabout{};                         // OD-12 flags
    bool upgradeInProgress{};
    std::optional<std::pair<std::int32_t, std::int32_t>> previousIdentity;  // previous main, sub
    std::optional<Structure> structure;
    std::optional<TemplateProvenance> templateProvenance;
    std::uint64_t revision{};                  // runtime: bumped by the store on any change
    std::uint64_t nativeSegment{};             // runtime handle (WorldSegmentId), never persisted

    [[nodiscard]] DefinitionIdentity Identity() const noexcept {
        return {static_cast<std::int32_t>(family), mainType, subType};
    }
};

// Interior arms are HostBefore / HostAfter only: HostBefore is the part
// [0, station] meeting the junction at its B side, HostAfter the part
// [station, length] meeting it at its A side.
struct Arm final {
    RoadKey road{NoRoad};
    ArmWhere where{ArmWhere::A};
    float stationMeters{};          // Interior only; 0 written for A and B
    ArmKind kind{ArmKind::End};
    bool laneMerge{};               // Branch only: stored LaneMerge verdict (never re-derived)
    std::uint32_t sourceLane{NoLane};  // Branch from a lane socket: the host lane consumed
    bool nativeShared{};            // the native end point carries this incidence (I13)
    float seamOffsetMeters{};       // s along LateralOf(arm outward at J); != 0 only on a nativeShared End arm whose origin
                                    // is its first (A) / last (B) native interior sample (SEAM_ROUND D2/D3)
    float seamTailX{};              // T tail (user 2026-10-27): P - E_J in plan (world metres) for a nativeShared A/B arm
    float seamTailZ{};              // whose visible road starts at the dot on the host lane; exclusive with seamOffsetMeters
    bool operator==(const Arm&) const = default;

    // True when the arm's origin is its first (A) / last (B) native interior sample instead of the junction's end point:
    // a lateral seam offset or a T tail. Kind-independent (a T branch arm has kind Branch); THE predicate for "origin".
    // The T tail alone (any arm kind): the sites whose lateral test is End-only keep that test and add this.
    [[nodiscard]] bool HasTail() const noexcept {
        return (where == ArmWhere::A || where == ArmWhere::B) &&
               seamTailX * seamTailX + seamTailZ * seamTailZ > ThroughCoincideMeters * ThroughCoincideMeters;
    }
    [[nodiscard]] bool HasOrigin() const noexcept {
        return (where == ArmWhere::A || where == ArmWhere::B) &&
               (std::fabs(seamOffsetMeters) > ThroughCoincideMeters ||
                seamTailX * seamTailX + seamTailZ * seamTailZ > ThroughCoincideMeters * ThroughCoincideMeters);
    }
};

// Length of the E_J -> P stub: |s| for a lateral arm, |tail| for a tail arm (they are exclusive).
[[nodiscard]] inline float ArmStubMeters(const Arm& arm) noexcept {
    return arm.seamTailX != 0.0f || arm.seamTailZ != 0.0f ? std::hypot(arm.seamTailX, arm.seamTailZ)
                                                          : std::fabs(arm.seamOffsetMeters);
}

// SeamRehome / RehomeTask::offsetMeters of an arm: the signed lateral offset s (its sign places P), or a T tail's stub
// length (a tail arm has no s).
[[nodiscard]] inline float ArmRehomeMeters(const Arm& arm) noexcept {
    return arm.seamTailX != 0.0f || arm.seamTailZ != 0.0f ? std::hypot(arm.seamTailX, arm.seamTailZ)
                                                          : arm.seamOffsetMeters;
}

struct ThroughPair final {          // arm indices; hostLane = selected socket lane of a Side
    std::uint32_t first{NoArm};
    std::uint32_t second{NoArm};
    std::uint32_t hostLane{NoLane};
    bool operator==(const ThroughPair&) const = default;
};

// An explicit physical lane correspondence chosen at placement (undirected).
struct LanePairing final {
    std::uint32_t firstArm{NoArm};
    std::uint32_t firstLane{NoLane};
    std::uint32_t secondArm{NoArm};
    std::uint32_t secondLane{NoLane};
    bool operator==(const LanePairing&) const = default;
};

struct LaneControl final {          // per arriving (arm, definition lane)
    std::uint32_t arm{NoArm};
    std::uint32_t lane{NoLane};
    traffic::PriorityRule priority{traffic::PriorityRule::Uncontrolled};
    std::uint32_t signalGroup{};    // 0 = unsignalised
    bool operator==(const LaneControl&) const = default;
};

struct ControlDecisions final {     // arm-index based; derivation never modifies it (AN6)
    std::uint64_t revision{};
    bool signalsEnabled{};
    std::vector<LaneControl> incoming;
    std::vector<traffic::SignalPhase> phases;
    bool operator==(const ControlDecisions&) const = default;
};

// Arm indices are stable for the junction's lifetime. Removing an arm erases
// it and renumbers every later index in through, pairings and controls in the
// same store mutation.
struct Junction final {
    JunctionKey key{NoJunction};
    Vec3 position;
    JunctionClass junctionClass{JunctionClass::DeadEnd};  // decided at placement (OD-5)
    std::vector<Arm> arms;
    std::optional<ThroughPair> through;
    std::vector<LanePairing> pairings;
    ControlDecisions controls;
    std::uint32_t flags{};                    // reserved, round-tripped
    std::uint64_t revision{};                 // runtime: bumped by the store on any change
    std::vector<std::uint64_t> nativeEndpoints;  // runtime handles (WorldEndpointId)
    bool nativeMismatch{};                    // runtime flag (PA3)
};

struct NetworkDecisions final {
    std::uint64_t revision{};                 // runtime: bumped by every applied mutation
    RoadKey nextRoadKey{1};                   // $NEXT_KEYS; greater than every key ever used
    JunctionKey nextJunctionKey{1};
    std::uint32_t importRules{};              // $IMPORT_RULES; 0 = never stamped (not compared, not hashed)
    std::map<RoadKey, Road> roads;           // ordered: determinism (§3.4.8)
    std::map<JunctionKey, Junction> junctions;
};
using DecisionSnapshot = std::shared_ptr<const NetworkDecisions>;

// ---------------------------------------------------------------- content snapshot (§3.4.1)
// Immutable, built on the game thread from native samples plus the registry
// profile. Derivation reads nothing else.

struct LaneProfile final {
    std::uint32_t definitionLaneIndex{NoLane};
    LaneKind kind{LaneKind::Vehicle};          // Divider from IsDividerLaneKind
    LaneDirection direction{LaneDirection::None};  // registry direction, before overrides
    float centreOffsetMeters{};                // along LateralOf(tangent); adapter converts
    float widthMeters{};
    std::vector<CategoryId> supports;
    std::vector<CategoryId> crossing;
    bool supportsRoadMarkings{true};
};

struct RoadProfile final {
    DefinitionIdentity identity;
    std::vector<LaneProfile> lanes;            // ascending centreOffsetMeters
    float totalWidthMeters{};
    // The registry form of the definition (GetDefinitionForm): Bridge or Tunnel for a structure definition, empty for a
    // ground definition. Only a structure definition's road may carry a Structure decision; no rule reads the main
    // type for it (RB_CONTRACT.md rule 2).
    std::optional<StructureKind> structureKind;
};

// Profile lookup for the store's upgrade carry-over and the fixture.
class ProfileSource {
public:
    virtual ~ProfileSource() = default;
    [[nodiscard]] virtual const RoadProfile* Find(const DefinitionIdentity& identity) const noexcept = 0;
};

struct SurfaceInputs final {                   // native seg +0x140 / +0x141 (§3.2)
    bool planned{};
    bool completed{true};
};

struct RoadContent final {
    RoadKey road{NoRoad};
    std::uint64_t revision{};                  // content revision (incremental reuse, §3.4.6)
    std::shared_ptr<const RoadProfile> profile;
    std::vector<Vec3> centreline;              // native samples, A -> B
    std::vector<float> stations;               // CumulativeStations(centreline)
    SurfaceInputs surface;

    [[nodiscard]] float LengthMeters() const noexcept { return stations.empty() ? 0.0f : stations.back(); }
};
using RoadContentPtr = std::shared_ptr<const RoadContent>;

[[nodiscard]] inline RoadContentPtr MakeRoadContent(const RoadKey road, const std::uint64_t revision,
    std::shared_ptr<const RoadProfile> profile, std::vector<Vec3> centreline, const SurfaceInputs surface) {
    auto content = std::make_shared<RoadContent>();
    content->road = road;
    content->revision = revision;
    content->profile = std::move(profile);
    content->stations = CumulativeStations(centreline);
    content->centreline = std::move(centreline);
    content->surface = surface;
    return content;
}

// A building connector bound to a road end (derived attachment, not an arm).
struct BuildingConnection final {
    std::uint64_t building{};                  // stable building identity (R20)
    std::uint32_t connector{};
    RoadKey road{NoRoad};
    RoadEnd end{RoadEnd::A};
    Vec3 position;
    AccessRole declaredRole{AccessRole::Both};
    bool enabled{true};
};

struct ContentSnapshot final {
    std::map<RoadKey, RoadContentPtr> roads;
    std::vector<BuildingConnection> connections;  // sorted by (building, connector)
};

// ---------------------------------------------------------------- store delta (§3.3.6)

struct LaneRemapEntry final {
    LaneId from{NoLaneId};
    LaneId to{NoLaneId};                       // NoLaneId = removed
    float stationOffsetMeters{};               // new station = old station - offset
    bool operator==(const LaneRemapEntry&) const = default;
};

enum class DecisionRemapKind : std::uint8_t { Moved = 0, Dropped = 1 };
struct DecisionRemap final {                   // logged later as "builder decision dropped:"
    DecisionRemapKind kind{DecisionRemapKind::Dropped};
    JunctionKey junction{NoJunction};
    RoadKey road{NoRoad};
    std::uint32_t arm{NoArm};
    const char* what{};                        // static: "arm" "pairing" "control" "override" "through" "pillar"
    const char* reason{};                      // static
};

// SEAM_ROUND D4 remnant (Q1 = b), one per surviving partner: decided by the store, executed by the seam re-home
// follow-up commit (roads/seam_rehome), never persisted. P = E_J + LateralOf(arm outward at J) * offsetMeters.
// offsetMeters is ArmRehomeMeters(arm): the signed s, or a T tail's stub length.
struct SeamRehome final {
    JunctionKey junction{NoJunction};
    RoadKey road{NoRoad};
    ArmWhere side{ArmWhere::A};
    float offsetMeters{};
};

struct StoreDelta final {
    std::set<RoadKey> changedRoads;            // created or modified
    std::set<RoadKey> removedRoads;
    std::set<JunctionKey> changedJunctions;    // created or modified
    std::set<JunctionKey> removedJunctions;
    std::map<std::uint64_t, RoadKey> createdRoads;          // ChangeSet temp key -> key
    std::map<std::uint64_t, JunctionKey> createdJunctions;  // ChangeSet temp key -> key
    std::vector<LaneRemapEntry> laneRemap;     // sorted by from
    std::vector<DecisionRemap> remaps;
    std::vector<SeamRehome> rehomes;           // SEAM_ROUND D4: remnant partners to re-home (runtime only)
};

// ---------------------------------------------------------------- lane helpers

[[nodiscard]] inline const LaneOverride* FindOverride(const Road& road, const std::uint32_t laneIndex) noexcept {
    const auto it = std::lower_bound(road.laneOverrides.begin(), road.laneOverrides.end(), laneIndex,
        [](const LaneOverride& o, const std::uint32_t index) { return o.laneIndex < index; });
    return it != road.laneOverrides.end() && it->laneIndex == laneIndex ? &*it : nullptr;
}
[[nodiscard]] inline LaneDirection EffectiveDirection(const LaneProfile& lane, const LaneOverride* o) noexcept {
    return o && !o->followRegistry ? o->direction : lane.direction;
}
[[nodiscard]] constexpr LaneTravel TravelAt(const LaneDirection direction, const RoadEnd junctionSide) noexcept {
    switch (direction) {
    case LaneDirection::Both: return LaneTravel::Both;
    case LaneDirection::None: return LaneTravel::None;
    case LaneDirection::AToB: return junctionSide == RoadEnd::A ? LaneTravel::Departing : LaneTravel::Arriving;
    case LaneDirection::BToA: return junctionSide == RoadEnd::A ? LaneTravel::Arriving : LaneTravel::Departing;
    }
    return LaneTravel::None;
}
// The road side that meets the junction.
[[nodiscard]] constexpr RoadEnd JunctionSideOf(const Arm& arm) noexcept {
    if (arm.where == ArmWhere::A) return RoadEnd::A;
    if (arm.where == ArmWhere::B) return RoadEnd::B;
    return arm.kind == ArmKind::HostBefore ? RoadEnd::B : RoadEnd::A;
}
// HashArmIncidence of a stored arm; splitGeneration is its road's.
[[nodiscard]] inline std::uint64_t HashArmIncidence(const Arm& arm, const std::uint32_t splitGeneration) noexcept {
    return HashArmIncidence(arm.road, splitGeneration, arm.where, JunctionSideOf(arm), arm.stationMeters);
}
[[nodiscard]] inline float ArmStation(const Arm& arm, const float roadLength) noexcept {
    return arm.where == ArmWhere::A ? 0.0f : arm.where == ArmWhere::B ? roadLength : arm.stationMeters;
}

// ---------------------------------------------------------------- whole-model checks (network_model.cpp, worker A)

struct DecisionIssue final {
    JunctionKey junction{NoJunction};
    RoadKey road{NoRoad};
    const char* reason{};                      // static
};

// Rules V1-V9 of P3_CONTRACT.md §3. content may be null: the rules that
// need lengths or profiles are then skipped. Never throws.
[[nodiscard]] bool ValidateDecisions(const NetworkDecisions& decisions, const ContentSnapshot* content,
    std::vector<DecisionIssue>* issues) noexcept;
// Persisted fields only (runtime fields and revisions ignored).
[[nodiscard]] bool EqualDecisions(const NetworkDecisions& a, const NetworkDecisions& b) noexcept;
[[nodiscard]] std::uint64_t DecisionsFingerprint(const NetworkDecisions& decisions) noexcept;

}  // namespace wo_infrastructure::builder::road_builder
