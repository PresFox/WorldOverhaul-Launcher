#pragma once
// F6a: the rail rules as pure functions (PLAN.md §3.12.1 closed list, §3.13.2 rail block,
// §3.3.3 rules 3, 4, 9, 12; RAIL_SPLIT_MERGE_ON_BRIDGES.md §1; 14051D160, 1404FCAF0,
// 140518A80:2021-2100). Pure C++20, no logging. Owner: worker A.
// RB (RB_CONTRACT.md §8): nothing is decided from a piece's main type or subtype. The form of a piece is the registry
// form of its definition (registry_authority::Form), supplied by the live caller; the rule numbers are builder
// constants (builder_constants.h) read here or passed in by the caller.
#include "builder/core/builder_types.h"
#include "builder/core/registry_authority.h"
#include <cstddef>
#include <cstdint>
#include <optional>
#include <span>
#include <utility>
#include <vector>
namespace wo_infrastructure::builder::builder_core::family::rail::rules {
using Form = registry_authority::Form;   // Ground, Bridge, Tunnel

enum class Rule : std::uint8_t {
    TooShort, NodeCap, NodeSignal, NodeBuilding, NodeStructure, BridgeSwitch, FormUnsupported,
    Border, Kink, ParallelRun, RoadObstruction, EndHeight, SideSlope, CrossingEnd, CrossingAngle,
    PillarOverlap, Occupied, GaugeMismatch, ConstantMissing, ConnectionType,
    Incline, Descent,   // rail grade (user 2026-10-25, PARITY_AUDIT NR9): the road validator's 0x451 / 0x452
    SpanEndNotBuilding, SpanTooLong, SpanTooLow,   // building-to-building spans (Martijn 2026-11-11), class 3, panel words
};
// Token, native class and text as 14051D160 / 1404FCAF0 store them (-1: none). Tokens:
// too_short rail_node_cap rail_node_signal rail_node_building rail_node_structure
// rail_bridge_switch form_unsupported border rail_kink rail_parallel_run road_obstruction_ends
// end_height side_slope crossing_end crossing_angle pillar_overlap occupied rail_gauge builder_constant_missing
// rail_connection_type incline descent span_end_not_building span_too_long span_too_low.
[[nodiscard]] Refusal Of(Rule rule) noexcept;
[[nodiscard]] bool Warning(Rule rule) noexcept;   // EndHeight, SideSlope (ground rail)

enum class PowerMode : std::uint8_t { None, Overhead, Integrated };   // registry RailPowerMode
// The forms the rail class supports (RailClassDefinition::formSupport: Surface = Ground, Bridge, Tunnel), as a mask.
inline constexpr std::uint8_t SupportGround = 1;
inline constexpr std::uint8_t SupportBridge = 2;
inline constexpr std::uint8_t SupportTunnel = 4;
// The definition's registry form is one its rail class supports (the power mode does not decide admission: the
// generator block draws masts and wire by it).
[[nodiscard]] bool FormAdmitted(Form form, std::uint8_t supportMask) noexcept;

// ---- end topology: 14051D160:249-336, then managed rule 12 (DM-32), then admission ----
struct Arm final {
    PieceIdentity identity;
    Form form{Form::Ground};            // the registry form of the arm's definition (no definition: Ground, D18)
    bool allowSplitAndMerge{};          // RailClassDefinition::allowSplitAndMerge (GetRailProfile)
    bool admitted{};                    // FormAdmitted
    float gauge{};                      // RailClassDefinition::gaugeMeters; 0: unknown (no definition), never compared
};
// R1 (PARITY_AUDIT): two pieces that meet at a node or a split share a gauge (the old rail attachment policy,
// tolerance 0.001 m). The rail class decides, not the vehicle group: classes of one gauge may meet.
[[nodiscard]] bool GaugeMismatch(float first, float second) noexcept;
struct NodeState final {
    std::uint32_t degree{};             // d: raw +0x28 count, a loop twice
    bool signal{};                      // +0xB8 != 0
    bool signalByte{};                  // mgr+0x748[side] (§2 item R-A1)
    bool buildingLink{};                // +0x70 non-empty
    std::vector<Arm> arms;              // incident pieces, +0x28 order
};
struct NewArm final {
    Arm arm;
    std::uint8_t side{};                // 0: the +0x20 end, 1: +0x28
};
// A true dead end: exactly one incident piece (raw degree 1, one arm; a loop counts twice and is no dead end). A different
// gauge is allowed only there (user 2026-10-25, PARITY_AUDIT NR10); everywhere else a node's pieces share a gauge.
[[nodiscard]] bool IsDeadEnd(const NodeState& node) noexcept;
// True: the node is a dead end whose one arm has another gauge than the new piece (the old 0x4EA8 boundary warning).
[[nodiscard]] bool GaugeBoundary(const NodeState& node, const NewArm& arm) noexcept;
// Gate A (NodeCap, NodeSignal, NodeBuilding) → GaugeMismatch against every incident arm unless the node is a dead end → gate B on (d, b) → a gate-B refusal with a
// bridge or tunnel arm (existing or new): passes iff every arm and the new piece set
// allowSplitAndMerge, else BridgeSwitch; a gate-B refusal without one: NodeStructure → any arm
// or the new piece not admitted: FormUnsupported. nullopt: the join passes. `nodeMaxDegree` is the builder constant
// RAIL_NODE_MAX_DEGREE (gate A's cap).
[[nodiscard]] std::optional<Rule> EndTopology(const NodeState& node, const NewArm& arm,
    std::uint32_t nodeMaxDegree) noexcept;
// A split end on `host` at sample k of `count`: a tunnel host is never a split target and
// returns Rule::NodeStructure first (OD-26), then GaugeMismatch against the host, before the DM-32 flag test; a bridge host passes iff host and
// new piece set allowSplitAndMerge, else BridgeSwitch; then FormUnsupported for a non-admitted host or piece.
[[nodiscard]] std::optional<Rule> SplitTopology(const Arm& host, std::uint32_t k, std::uint32_t count,
    const NewArm& arm) noexcept;

// ---- 14051D160 course rules ----
// :157-187 at one joined end: native's angle from the node, the new course's sample next to it
// and the arm's sample next to it; the registry maximumSampleTurnAngleRadians ($MAX_SAMPLE_TURN_ANGLE) exceeded: Kink.
// RA (RA_CONTRACT.md §4 item 3): the limit is the caller's registry value, there is no builder constant.
[[nodiscard]] float KinkAngle(Vec3 node, Vec3 newNext, Vec3 armNext) noexcept;
// :188-219: more than `limit` (the builder constant RAIL_PARALLEL_RUN_LIMIT) consecutive course samples hit the own manager.
[[nodiscard]] bool ParallelRunFails(std::span<const bool> ownHits, std::uint32_t limit) noexcept;

// ---- 140569D70 probes the rail rules need, values from the decompile (§2 item R-A2/R-A3) ----
enum class Probe : std::uint8_t { ParallelRun, RoadObstruction, CrossingRoad, CrossingFootpath };
struct ProbeArgs final {
    bool used{};                        // false: native runs no such probe for manager 1
    std::int32_t target{-1};            // probed manager type
    float radius{}, height{};
    std::int32_t p13{3};
    bool bridgeOnly{};                  // p15 = 1
};
// `clearance` is the piece's registry placement clearance R (registry_authority::PlacementClearance): the radius of
// every probe that native gives the manager's +0x20 (RA_CONTRACT.md §4 item 3). ParallelRun keeps radius 0.
// `anyHeight` is the builder constant PROBE_ANY_HEIGHT (the own-run and road-obstruction probes ignore height),
// `crossingHeight` LEVEL_CROSSING_HEIGHT (the crossing probes).
[[nodiscard]] ProbeArgs Args(Probe probe, float clearance, float anyHeight, float crossingHeight) noexcept;

// ---- 1404FCAF0 rail block ----
struct CrossingSettings final { bool clearanceDisabled{}, angleCheckDisabled{}; };
// Hit at course sample `index` of `count`: the first LEVEL_CROSSING_END_SAMPLES samples from either end:
// CrossingEnd unless clearanceDisabled; interior: CrossingAngle when the plan angle is outside
// [LEVEL_CROSSING_MIN_ANGLE, LEVEL_CROSSING_MAX_ANGLE] unless angleCheckDisabled. nullopt: passes. The three numbers
// are builder constants read here (Rule::ConstantMissing when one is missing).
// NR8 (user 2026-10-25, PARITY_AUDIT): LEVEL_CROSSING_END_SAMPLES and RAIL_PARALLEL_RUN_LIMIT are sample counts tuned for
// the native sample distance; `stepMeters` (the class sample distance) scales the end zone by 1.5 / step.
inline constexpr float NativeRailStepMeters = 1.5f;
// `samples` x 1.5 / step, rounded to nearest, never below 0; a non-finite or <= 0 step counts as 1.5 (identity).
[[nodiscard]] std::int64_t ScaleSamplesToStep(std::int64_t samples, float stepMeters) noexcept;
[[nodiscard]] std::optional<Rule> Crossing(std::uint32_t index, std::uint32_t count, float angle,
    const CrossingSettings& settings, float stepMeters = NativeRailStepMeters) noexcept;

// NR9 (user 2026-10-25, PARITY_AUDIT): one grade interval |rise| / plan run x 100 against a percent limit. Incline when
// rising, Descent when falling; nullopt: within the limit, a zero run or rise, or a missing / non-finite limit.
[[nodiscard]] std::optional<Rule> GradeBetween(Vec3 from, Vec3 to, std::optional<float> limitPercent) noexcept;
struct SampleRange final { std::uint32_t first{}, last{}; };   // inclusive; first > last: none
// The samples the rail block's matrix and own-manager loops cover; a joined end's exemption (the
// clearance exemption at a switch node, rule 12) included (§2 item R-A3).
[[nodiscard]] SampleRange MatrixRange(std::uint32_t count, bool startJoined, bool endJoined) noexcept;
// Managed rule 9 (OD-22), P8b's formula: plan distance < halfWidth + clearance + radius and
// [y - below, y + above] overlaps [footY, topY] (PILLAR_BELOW_SAMPLE / PILLAR_ABOVE_SAMPLE).
[[nodiscard]] bool PillarHit(Vec3 sample, float halfWidth, float clearance, float pillarX, float pillarZ,
    float radius, float footY, float topY, float below, float above) noexcept;
// Managed rule 4 for rail (R14, L-D2): seg +0x38 vehicles or +0x50 reservations.
[[nodiscard]] bool Occupied(std::size_t vehicles, std::size_t reservations) noexcept;

// ---- building-to-building spans (Martijn 2026-11-11) ----
// Definitions with $PILLARS_INSIDE_BUILDINGS_ONLY (registry_authority::Facts::pillarsInsideBuildingsOnly) draw no pillars;
// the span runs door to door in ONE segment (no chain walk), at most $MAX_SPAN_LENGTH long (Facts::maxSpanMeters, the 3D
// course length; not the registry's primarySpanLengthMeters, which is a mesh length). A span is exactly one segment from
// door to door and its ends must be doors, so no Endpoint/Split/Piece end exists and no switch can sit on a span (A2).
// The span end rule: a door is a Free end bound to a building (PieceEnd::building != nullptr).
[[nodiscard]] bool SpanEndIsDoor(EndKind kind, const void* building) noexcept;
// Sum of the 3D distances between consecutive samples (the course length including a connector lead curve).
[[nodiscard]] float CourseLength3D(std::span<const Vec3> samples) noexcept;
// `maxSpan` <= 0 (or not finite): no limit. Longer than the limit plus a small float epsilon refuses.
[[nodiscard]] bool SpanTooLong(float courseLength, float maxSpan) noexcept;
// The clearance the interior of a span must keep: min(minHeight, the lower door clearance) - 0.25 m. `minHeight` <= 0
// counts as no minimum (the result is then the negative tolerance: nothing refuses).
inline constexpr float SpanClearanceToleranceMeters = 0.25f;
[[nodiscard]] float SpanRequiredClearance(float minHeight, float doorClearanceA, float doorClearanceB) noexcept;
// `deck` are the course samples (final deck Y), `ground[i]` the terrain height under sample i, `heightOffset` the
// piece's deck lift above the clearance reference (the planner measures a bridge's height as y - ground - offset).
// Clearance of sample i = deck[i].y - ground[i] - heightOffset. Interior samples are all but the first and the last
// (the door points). Returns the required clearance when an interior sample is lower than it; nullopt: passes, or the
// spans are too short / the arrays disagree.
[[nodiscard]] std::optional<float> SpanTooLow(std::span<const Vec3> deck, std::span<const float> ground,
    float heightOffset, float minHeight) noexcept;

// ---- station track sync (user, 2026-10-18) ----
// A piece attached to a building connector record gives the building's own track (record +0x20) its identity
// when the record is the game's rail connector, kind 1 (the $CONNECTION_RAIL directives), whatever the piece is
// (rail or bridge). Infrastructure's connection types (NARROW_GAUGE, MAGLEV, MONORAIL) keep their track. False
// as well when the track already has the piece's identity and +0x128 byte.
inline constexpr std::int32_t NativeRailConnectorKind = 1;
[[nodiscard]] bool SyncStationTrack(std::int32_t recordKind, bool sameIdentity) noexcept;

// ---- connection types (user, 2026-10-20) ----
// A track may end on a building connector when one of its class's $COMPATIBLE_CONNECTION types has the connector's
// registry kind (`compatibleKinds`: the registry kind of each listed type, RAIL = 1; `connectorKind`: a typed record's
// CONNECTIONS type kind, MAGLEV = 21, else the record's native kind). The building's $RAIL_CLASS does not change a
// connector's kind. Else ConnectionType.
[[nodiscard]] bool ConnectionCompatible(std::span<const std::uint32_t> compatibleKinds, std::int32_t connectorKind) noexcept;

// ---- inside tracks of typed connection pairs (Tester B26, 2026-11-10) ----
// The game's building creation (1402BADE0:10472-10708) pairs connector records by position: a rail record (kind 1) at
// i takes i + 1 whatever its kind and the scan goes on at i + 2; any other record moves it on by 1. Each pair's inside
// track is committed unforced and BOTH records are linked to the last segment of the inside-track manager, made now
// or not: a pair whose commit was refused (the mixed rail depots' elevated typed pairs, right above the building's own
// ground tracks) gets the previous pair's track.
struct InsideRecord final {
    std::int32_t kind{-1};
    const void* track{};   // record +0x20
    float x{}, z{};        // record first point (+0x08, +0x10)
};
struct InsideTrackEnds final {
    bool known{};          // the track's two end points were read
    float ax{}, az{}, bx{}, bz{};
};
// The record pairs (first, first + 1) the scan above forms, in order.
[[nodiscard]] std::vector<std::pair<std::uint32_t, std::uint32_t>> NativeInsidePairs(
    std::span<const InsideRecord> records);
// True when the pair owns its inside track: both records hold the same non-null track, no other record holds it, and
// its two ends lie on the two records' first points (x and z within `tolerance`), either way round.
[[nodiscard]] bool OwnInsideTrack(std::span<const InsideRecord> records, std::uint32_t first, std::uint32_t second,
    const InsideTrackEnds& ends, float tolerance) noexcept;
// ---- inside-track datum (Martijn 2026-11-11, monorail power pillars) ----
// A building's bridge-typed inside track must start and end on the span datum: the course of a span that ends on a door
// is the door record's y plus the class course offset (monorail -1.34, maglev -0.56, ground classes +0.38). Native builds
// the inside track between the doors' first points and lifts both ends by mgr+0x24 = 0.38 (static reading), interior
// samples on the chord; the repair path may leave the interior on the terrain. This decides the corrected heights.
struct DatumPoint final {
    float x{}, z{};
};
struct InsideDatumInput final {
    float doorYA{}, doorYB{};    // the two door records' first-point y
    float endYA{}, endYB{};      // current end point y
    float classOffset{};         // the inside track definition's class course offset
    DatumPoint a, b;             // the two end points' horizontal positions
    std::span<const DatumPoint> samples;   // interior samples, horizontal
    std::span<const float> sampleY;        // their current y (may be empty: not compared)
};
struct InsideDatumResult final {
    bool changed{};
    float endYA{}, endYB{};      // the new end y (the current ones when unchanged)
    std::vector<float> sampleY;  // the new interior y on the chord between the two new end y (empty when unchanged)
};
inline constexpr float InsideDatumToleranceMeters = 0.01f;
// Targets = door y + classOffset. Unchanged (changed = false) when both ends lie within InsideDatumToleranceMeters of
// their targets and no interior sample is further than that from the chord of the current end y (idempotent); else both
// end y become the targets and every interior sample is set to the linear interpolation between them by the sample's
// projection onto the horizontal chord (clamped to [0, 1]; a zero-length chord uses the first end). x and z never change.
// A non-finite input gives unchanged.
[[nodiscard]] InsideDatumResult AlignInsideDatum(const InsideDatumInput& input);

}
