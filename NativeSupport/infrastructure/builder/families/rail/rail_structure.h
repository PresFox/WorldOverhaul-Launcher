#pragma once
// F6b: the rail structure rules as pure functions (PLAN.md §3.3.3, §3.11, §3.12.1; P (1404FCAF0)
// rail block and V (14051D160) readings; F6B_CONTRACT.md §1.1). Pure C++20, no logging.
// Owner: worker A.
#include "builder/core/builder_types.h"
#include "builder/core/registry_authority.h"
#include "builder/families/rail/rail_rules.h"
#include "builder/roads/structure_plan.h"
#include <array>
#include <cstdint>
#include <functional>
#include <optional>
#include <span>
#include <vector>
namespace wo_infrastructure::builder::builder_core::family::rail::structure {
// RB: the form of a piece is the registry form of its definition (registry_authority::FactsOf); nothing is decided from
// a piece's main type or subtype.
using Form = registry_authority::Form;   // Ground, Bridge, Tunnel

enum class Rule : std::uint8_t { BridgeUnderground, TunnelShort, TunnelCover, TunnelConnector, EndOnSample };
// Tokens, native class, text: bridge_underground (7, 0x45E), tunnel_short (9, 0x458),
// tunnel_cover (8, 0x460), tunnel_connector (8, 0x460), structure_end_on_sample (3, 0x45A).
[[nodiscard]] Refusal Of(Rule rule) noexcept;

// ---- bridge (P:6112-6139 0x45E; V:359-394; P:7806-7851 tolerances) ----
// First interior sample (farther than `clearance`, the piece's registry placement clearance R, from both ends) whose
// deck Y is below terrain - mgr24 (Y at the sample, raw terrain); nullopt: none. Managers 8, 9, 0xF excluded by the caller.
[[nodiscard]] std::optional<std::uint32_t> UndergroundSample(std::span<const Vec3> deck,
    const road_builder::structure_plan::TerrainSource& terrain, float clearance, float mgr24) noexcept;
// V:359-394: a new main-10/0x14 free end exactly (x, y, z) on a sample of any listed piece.
[[nodiscard]] bool EndOnSample(const Vec3& end, std::span<const std::span<const Vec3>> otherSamples) noexcept;
// The three bridge probes of P:7806-7851 ARE the "bridge" / "tunnel" rail rows of the clearance matrix (V's
// CLEARANCE_RAIL_* cells); only the end exemption below is rail's.
[[nodiscard]] float EndExemptRadius(float clearance, float exemptFactor) noexcept;   // factor x the registry clearance R
// P:7834-7849 (bridge), P:7870-7886 (tunnel): the rail-on-rail row with the table tolerance runs for a sample only when
// its plan distance (C3DCalcDistance2d) from BOTH end positions exceeds EndExemptRadius (strict). The road and
// footpath rows of the same block have no exemption. `exemptFactor` is RAIL_BRIDGE_END_EXEMPT_FACTOR.
[[nodiscard]] bool RailRowRuns(const Vec3& sample, const Vec3& first, const Vec3& last, float clearance,
    float exemptFactor) noexcept;

// ---- tunnel (P:5015-5040, P:10132-10205, P:6142-6188; G:9594-9709) ----
struct TunnelInputs final {      // mirrors wo_infrastructure::registry::RailTunnelProperties; no value has a default here
    std::uint32_t minimumSamples{}, minimumSamplesOneUnderground{}, minimumSamplesBothUnderground{};
    float minimumCoverMeters{}, approachLengthMeters{}, portalTerrainThresholdMeters{};
    float undergroundApproachThresholdMeters{}, undergroundApproachLengthMeters{};
    float undergroundEndDepthMeters{};   // $TUNNEL_UNDERGROUND_END_DEPTH: an end deeper under its terrain counts as underground
};
struct TunnelEnd final {
    Vec3 position;
    float terrainY{};            // raw terrain at the end, no water clamp
    bool snapped{};              // attached: end point, split hub or building connector
    bool buildingAttachment{};   // end point +0x70 non-empty
    std::optional<float> connectorHeightMeters;   // that connector record's +0x3C
};
struct TunnelRequest final {
    TunnelInputs inputs;
    std::vector<Vec3> samples;   // A -> B, both ends included, Y as placed
    float sideRadiusMeters{};    // the validator's R (cover side probes)
    std::array<TunnelEnd, 2> ends{};
    bool manager2{};             // read-only import: both tunnel refusals skipped (R51 fact 11)
};
struct Verdict final { Rule rule{}; std::int32_t sample{-1}; };
[[nodiscard]] std::optional<Verdict> CheckConnector(const TunnelRequest& request) noexcept;
[[nodiscard]] std::optional<Verdict> CheckSampleCount(const TunnelRequest& request) noexcept;
[[nodiscard]] std::optional<Verdict> CheckCover(const TunnelRequest& request,
    const road_builder::structure_plan::TerrainSource& terrain) noexcept;
// OD-27, G:9603-9612: end i gets a portal iff !buildingAttachment and terrainY - threshold <= position.y.
[[nodiscard]] std::array<bool, 2> DecidePortals(const TunnelRequest& request) noexcept;

// ---- switch node (DM-32, planner rule 12, F6B §Changed item 4) ----
struct SwitchArm final { std::vector<Vec3> samples; float halfWidthMeters{}; };   // existing arm, node outward
// The node of the NEW piece: station 0 (atStart) or the piece length, the diverging track = the
// existing arm with the smallest turn from the new piece's first direction. nullopt when the node's
// deck height above ground is <= freeElevatedMeters (the builder constant STRUCTURE_FREE_ELEVATED_HEIGHT) or no
// arm is given.
[[nodiscard]] std::optional<road_builder::structure_plan::SwitchNode> SwitchNodeFor(
    std::span<const SwitchArm> existingArms, std::span<const Vec3> newCourse, bool atStart,
    float nodeHeightAboveGround, float freeElevatedMeters) noexcept;

// ---- masts and catenary (L:234-239 guard, :1347-1424 strip loop; PLAN §3.11 seam F) ----
[[nodiscard]] bool WantsMasts(rules::PowerMode power, Form form) noexcept;   // OVERHEAD, ground or bridge
[[nodiscard]] bool WantsWire(rules::PowerMode power, Form form) noexcept;    // OVERHEAD or INTEGRATED, ground or bridge
// yaw is the raw track yaw for both sides: the record writer adds RAIL_MAST_RIGHT_YAW_ADD for side +1 (geometry::MastRecordYaw).
struct Mast final { Vec3 position; float yaw{}; std::int8_t side{};   /* -1 left, +1 right */ };
// RB (Q4): the cadence and the lateral offset are the rail class's ($CATANARY_DISTANCE / step samples,
// $CATENARY_OFFSET metres) for every rail form; there is no native default and no bridge offset.
struct MastRequest final {
    std::span<const Vec3> samples;      // the segment's +0x8 samples with the end points as first and last
    std::uint32_t cadenceSamples{};     // a mast every this many points (>= 1)
    std::uint32_t firstSample{};        // the first interior mast at this point index (the points are the end point 0, the samples, end point 1)
    float sideOffsetMeters{};           // > 0
};
// `blocked(position)` is the 140569D70 obstruction probe (rail and road managers); on a hit the
// other side is used. First and last sample always get a mast. An invalid request plans no mast.
[[nodiscard]] std::vector<Mast> PlanMasts(const MastRequest& request,
    const std::function<bool(const Vec3&)>& blocked);
}
