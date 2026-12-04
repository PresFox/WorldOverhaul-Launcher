#pragma once
// F6a worker B: the pure numbers and rules of the ground-rail generator, stamp and metro holders
// (F6A_CONTRACT.md §3). Everything here is a port of one stated line range of 140552090
// (GenerateInfrastructureSegmentGeometry, family 1 ground branch), 1405247F0 (stamp) or 140564E20
// (metro holders), checked against the decompile of SOVIET64.exe SHA-256 296644a9...6841b8.
// Pure C++20: no Windows or native headers, no logging, no allocation outside std::vector results,
// deterministic. The live files (rail_generator.cpp, rail_stamp.cpp, rail_layer7.cpp) do the native
// reads and calls. Owner: F6a worker B only (B-only header).
//
// RB (RB_CONTRACT.md §8): the geometry decides nothing from a piece's main type or subtype (the registry form is the
// caller's), every rule number is a builder constant (builder_constants.h, loaded once per generation by
// LoadTuning / LoadStampTuning / LoadTubeTuning / LoadMastTuning and passed in as POD) and every class dimension is
// the registry's (the caller passes gauge, heights and metro shape).
#include "builder/core/registry_authority.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <optional>
#include <string_view>
#include <vector>

namespace wo_infrastructure::builder::builder_core::family::rail::geometry {

using Form = registry_authority::Form;   // Ground, Bridge, Tunnel: the registry form of the definition

// ---- builder constants of the ring loop (POD: it lives inside the generator's native frame) ----

struct Tuning final {
    float heightFloorRing{};           // RAIL_HEIGHT_FLOOR: lower clamp of the ring centre y (:2136)
    float heightFloorLookAhead{};      // RAIL_LOOKAHEAD_HEIGHT_FLOOR: lower clamp inside the look-ahead pass (:2531)
    float endRampPerSample{};          // RAIL_END_RAMP_PER_SAMPLE
    std::int32_t endRampMaximum{};     // RAIL_END_RAMP_SAMPLES
    std::int32_t endRampShortLimit{};  // RAIL_END_RAMP_SHORT_LIMIT
    std::int32_t endRampMinimumSamples{};   // RAIL_END_RAMP_MIN_SAMPLES: the start ramp needs more samples than this
    float lookAheadThreshold{};        // RAIL_LOOKAHEAD_THRESHOLD
    std::int32_t lookAheadFar{};       // RAIL_LOOKAHEAD_FAR: first reach in samples
    std::int32_t lookAheadNear{};      // RAIL_LOOKAHEAD_NEAR: last reach in samples
    float sleeperStart{};              // RAIL_SLEEPER_START_OFFSET: the running station before ring -1
    float ballastToeFactor{};          // RAIL_BALLAST_TOE_FACTOR: slope point x = +-factor * the ring half width
    float ballastLeftU{};              // RAIL_BALLAST_TEXTURE_U_LEFT
    float ballastRightU{};             // RAIL_BALLAST_TEXTURE_U_RIGHT
    std::array<float, 3> ballastSlopeNormal{};   // RAIL_BALLAST_SLOPE_NORMAL_X/Y/Z (inner side; the outer mirrors x)
    std::array<float, 3> profileU{};   // RAIL_PROFILE_TEXTURE_U_1..3
    float metroBridgeLift{};           // RAIL_METRO_BRIDGE_LIFT: a metro rail bridge lifts both ring laterals
    std::int32_t holderFirstSample{};  // METRO_HOLDER_FIRST_SAMPLE
    std::int32_t holderStep{};         // METRO_HOLDER_STEP
};
// All keys are read (every missing one is reported); nullopt when any is missing or out of range.
[[nodiscard]] std::optional<Tuning> LoadTuning(const char* site) noexcept;

// ---- end-height settling (pre-pass :2046-2193 and ring loop :2434-2471) ----

struct LateralHeights final {
    float left{};
    float right{};
};
// Both laterals from the terrain heights (already clamped at 0 and raised by the course height): the left
// one at least the centre y (floored at `floor`), the right one at least the left one.
[[nodiscard]] LateralHeights SettleLateral(float centreY, float leftTerrain, float rightTerrain,
    float floor) noexcept;

// The end ramp length in samples: tuning.endRampMaximum, or count / 2 below tuning.endRampShortLimit samples.
[[nodiscard]] std::int32_t EndRamp(std::int32_t count, const Tuning& tuning) noexcept;

// The pre-pass height of ring `ring` (-1..count) of a piece of `count` samples (:2139-2180).
// `startY` / `endY` are the y of end point 0 / 1. Rings -1 and count keep the settled right y.
[[nodiscard]] float PrePassY(float centreY, float leftTerrain, float rightTerrain, std::int32_t ring,
    std::int32_t count, float startY, float endY, const Tuning& tuning) noexcept;

// Look-ahead (:2476-2571): after ring `ring` (0 <= ring) got its y, each reach k = far..near with
// ring + k < count may re-lerp the samples between. The needed height at the far sample is
// max(right, left, max(sample y, floor)); it applies when it differs from the ring y by more than the threshold.
[[nodiscard]] float LookAheadNeeded(float sampleY, float leftTerrain, float rightTerrain, float floor) noexcept;
[[nodiscard]] bool LookAheadApplies(float ringY, float neededY, float threshold) noexcept;
// Interpolation fraction of sample `at` between `ring` and `far` by cumulative distance; 0 when
// the span is degenerate (native would divide by zero).
[[nodiscard]] float LookAheadFraction(float distanceAt, float distanceRing, float distanceFar) noexcept;
[[nodiscard]] float Lerp(float from, float to, float t) noexcept;

// ---- vertices ----

// The six vertices a metal rail adds per ring to seg+0x260 (:2609-2736), relative to the rail base
// (x0, -height, 0). The normal is the terrain normal at the transformed point of vertex
// `normalSource` (the pairs 2-3 and 4-5 share one). `sideFace`: the normal and the tangent (0,-1,0)
// are rotated by the ring frame; else the tangent is the raw, unrotated (1,0,0) and the normal the
// unrotated terrain normal. w is 1.0 and v the running v on all six.
struct ProfileVertex final {
    float x{};                      // relative to x0
    float y{};                      // relative to the base y
    float u{};
    bool sideFace{};
    std::uint8_t normalSource{};    // index of the vertex whose position the terrain normal is read at
};
// `profileU`: RAIL_PROFILE_TEXTURE_U_1..3 (the native table 0, 0.5, 0.5, 1, 0.5, 1 in terms of them).
[[nodiscard]] std::array<ProfileVertex, 6> RailProfile(float halfWidth, float height,
    const std::array<float, 3>& profileU) noexcept;
// Rail x centres in ring space, in native order (:2613-2625): left rail first. `gaugeMeters` is the class $GAUGE.
[[nodiscard]] std::array<float, 2> RailCentres(float gaugeMeters) noexcept;

// The ballast ribbon vertices per ring (:3894-4028): which stream, which point, which u.
enum class Stream : std::uint8_t { Ballast218, Inner248, Outer230 };
enum class Point : std::uint8_t { RightEdge, LeftEdge, RightSlope, LeftSlope };
struct BallastVertex final {
    Stream stream{};
    Point point{};
    float u{};
};
// Native push order: 218 right edge (right u), 218 left edge (left u), 248 right edge (right u),
// 248 right slope (1), 230 left slope (0), 230 left edge (left u).
[[nodiscard]] std::array<BallastVertex, 6> BallastRing(const Tuning& tuning) noexcept;
// Edge points sit (course height - class ballast height) under the lateral; slope points at
// (+-ballastToeFactor * halfWidth, class $BALLAST_EDGE_HEIGHT above the builder base) in ring space.

// The v coordinate advances by ring distance * mgr+0x2C after every ring (:4029).
[[nodiscard]] float NextV(float v, float ringDistance, float vScale) noexcept;

// ---- sleepers (:2740-2787) ----

// The live walk allocates nothing (it runs inside native SEH frames): begin, then next until false,
// then carry. `SleepersOnRing` collects the same walk for the offline test.
inline constexpr std::size_t MaximumSleeperStationsPerRing = 4096;
struct SleeperWalk final {
    float station{};
    float length{};
    float spacing{};
    std::size_t emitted{};
};
[[nodiscard]] SleeperWalk BeginSleepers(float carry, float length, float spacing) noexcept;
// True with the next station while station < length (:2752, :2783); false when the ring is done.
[[nodiscard]] bool NextSleeper(SleeperWalk& walk, float& station) noexcept;
// station - length after the walk (:2786), also when no sleeper was placed.
[[nodiscard]] float SleeperCarry(const SleeperWalk& walk) noexcept;
struct Sleepers final {
    std::vector<float> stations;
    float carry{};
};
[[nodiscard]] Sleepers SleepersOnRing(float carry, float length, float spacing);
// The ring length used by the sleeper loop (:2743-2751): the next cumulative distance minus this
// one; the last ring (count - 1) uses the segment length +0x11C instead of the next distance.
[[nodiscard]] float SleeperRingLength(bool lastRing, float distanceHere, float distanceNext,
    float segmentLength) noexcept;
// The mesh variant of the nth sleeper record: record count modulo the variant count (:2767-2768).
[[nodiscard]] std::size_t SleeperVariant(std::size_t recordCount, std::size_t variants) noexcept;
// RA (RA_CONTRACT.md §4 item 5): the registry sleeper distance when finite and > 0, else nullopt (no native value).
[[nodiscard]] std::optional<float> SleeperSpacing(float registrySpacing) noexcept;

// ---- metro holders (140564E20:663-726) ----

// First holder at sample `first` (METRO_HOLDER_FIRST_SAMPLE), then every `step`-th (METRO_HOLDER_STEP), while the
// sample index is below count - 1; none unless first < count - 1. The live loop is
// `for (s = first; s < count - 1; s += step)`; a step below 1 places none.
[[nodiscard]] bool HoldersApply(std::int32_t count, std::int32_t first) noexcept;
[[nodiscard]] std::vector<std::int32_t> HolderSamples(std::int32_t count, std::int32_t first, std::int32_t step);

// ---- stamp (1405247F0, manager type 1) ----

struct StampTuning final {
    std::int32_t stride{};          // RAIL_GROUND_BRUSH_STRIDE (native: 2 for manager 1, :125-127)
    float dirtInner{};              // RAIL_GROUND_DIRT_INNER
    float dirtOuter{};              // RAIL_GROUND_DIRT_OUTER
    float grassInner{};             // RAIL_GROUND_GRASS_INNER
    float grassOuter{};             // RAIL_GROUND_GRASS_OUTER
    std::int32_t brushAmount{};     // GROUND_BRUSH_AMOUNT: the dirt brush amount and the +-grass record amount
    float nearRadiusFactor{};       // GROUND_REVERT_PROBE_FACTOR: 1403A5930 radius = R * factor (R the registry clearance)
    float nearHeight{};             // PROBE_ANY_HEIGHT
    std::int32_t tunnelMargin{};    // RAIL_TUNNEL_GROUND_PORTAL_MARGIN (native 0xF for manager 1, :138-149)
};
[[nodiscard]] std::optional<StampTuning> LoadStampTuning(const char* site) noexcept;

inline constexpr std::int32_t StampDirtChannel = 2;     // native brush channel ids (call arguments)
inline constexpr std::int32_t StampGrassChannel = 0;
// Sample indices -1, -1 + stride, ... <= count (the "forced last index" branch is dead code). The live
// loop is `for (i = StampFirstIndex; i <= count; i += stride)`; a stride below 1 gives none.
inline constexpr std::int32_t StampFirstIndex = -1;
[[nodiscard]] std::vector<std::int32_t> StampIndices(std::int32_t count, std::int32_t stride);
struct StampSteps final {
    bool dirt{};      // a dirt brush through 14040EAA0
    bool grass{};     // a grass record through 140447D50 (amount +-brushAmount)
};
// Planning (grass only), Activation (dirt only), Revert (dirt while the segment is complete, grass
// unless other infrastructure is near). `complete` is seg+0x140 == 0; `infrastructureNear` the
// 1403A5930 verdict (revert only); an interior tunnel sample stamps nothing.
enum class Phase : std::uint8_t { Planning, Activation, Revert };
[[nodiscard]] StampSteps StampAt(Phase phase, bool complete, bool infrastructureNear, bool tunnelInterior) noexcept;
// :254-259: a tunnel-form piece and margin < index < count - margin.
[[nodiscard]] bool TunnelInterior(bool tunnel, std::int32_t index, std::int32_t count, std::int32_t margin) noexcept;

// ======================================================================================
// F6b worker B: the bridge and tunnel forms of the family-1 branch of 140552090 and the mast loop
// of 140564E20 (F6B_CONTRACT.md §3), as pure functions. Line numbers below refer to the same decompile
// (SOVIET64.exe SHA-256 296644a9...6841b8); the tube numbers come from the instructions
// 140559CF1..14055C186, where the decompile loses the scalar of every C3DVECTOR3::operator*. The live
// files (rail_generator.cpp, rail_tube.cpp, rail_mast.cpp, rail_structure_emit.cpp) do the native
// reads and calls. The float operation order of the native vector operators is kept, so the offline
// numbers equal the engine's.
// ======================================================================================

struct V3 final {
    float x{};
    float y{};
    float z{};
};

// ---- ring loop on a bridge or a tunnel ----

// G:2046-2047 (the end-height pre-pass), G:2434-2571 (the lateral heights and the look-ahead) and
// G:3966 / G:4002 (the terrain height of the ballast slope points) run for the ground form only.
[[nodiscard]] bool HasHeightPass(Form form) noexcept;
[[nodiscard]] bool SlopeUsesTerrain(Form form) noexcept;
// G:2603-2608: on a bridge and a tunnel both ring laterals take the ring centre y; G:3894-3898: a metro bridge
// with seg+0x128 set lifts both by `metroLift` before the ballast ribbons (the rails, drawn earlier,
// do not use the laterals). The sleeper block G:2740-2787 has no form test: sleepers are written on
// bridges and tunnels too (R46 §3; corrects F6B Changed item 6).
[[nodiscard]] LateralHeights StructureLateral(float centreY, Form form, bool metro, float metroLift) noexcept;

// ---- the tube of a rail tunnel (G:4981-5078 join, G:5092-5762 span; family 1, tunnel form) ----

// RB: the arch rows and the texture V bands are builder constants (RAIL_TUNNEL_TUBE_*).
struct TubeTuning final {
    std::array<float, 4> rowHeight{};     // RAIL_TUNNEL_TUBE_ROW_HEIGHT_1..4: row y = tube height * factor
    std::array<float, 4> rowWidth{};      // RAIL_TUNNEL_TUBE_ROW_WIDTH_1..4: half-width factors; 4 is the apex (0 = on the centre line)
    std::array<float, 8> textureV{};      // RAIL_TUNNEL_TUBE_TEXTURE_V_1..8
};
[[nodiscard]] std::optional<TubeTuning> LoadTubeTuning(const char* site) noexcept;

// The 24 distinct vertices of a span, indexed 0..23 as V1..V24 below; the 54 appends of a span are
// TubeSpanOrder (18 triangles). The cross-section is an arch: five rows per wall (floor edge y floorDrop, the registry
// bottom offset; then tube height * rowHeight[0..3] at the half-width factors rowWidth[0..2], and the apex at
// rowWidth[3]) and a floor strip.
struct TubeVertex final {
    V3 position;
    V3 normal;
    V3 tangent;
    float u{};
    float v{};
    float w{};
};
static_assert(sizeof(TubeVertex) == 0x30);
inline constexpr std::size_t TubeSpanVertexCount = 24;
inline constexpr std::size_t TubeSpanAppendCount = 54;
struct TubeSpanInput final {
    V3 start;            // span start, the ring centre (end point 0 or sample i)
    V3 side;             // normalize(up x d), the wall side at the start
    V3 farSide;          // normalize((latX, 0, latZ)) of the far end sample (G:5094-5160)
    V3 direction;        // d, the span direction, unit
    float length{};      // |end - start|
    float width{};       // the registry $TUNNEL_TUBE_WIDTH (TunnelInputs::tubeWidthMeters)
    float height{};      // the registry $TUNNEL_TUBE_HEIGHT (TunnelInputs::tubeHeightMeters)
    float unit{};        // metres per U unit: the definition's course sample distance
    float uScale{};      // mgr+0x5C (material scale; no registry value yet)
    float floorDrop{};   // RA: the registry tunnel bottom offset ($TUNNEL_BOTTOM_OFFSET, rail base -0.25), the floor edge y
    float counter{};     // (float) the U counter k
    bool useJoin{};      // span -1 with a continued U
    float joinU{};       // U of the neighbour's last tube vertex
    TubeTuning tuning;
};
[[nodiscard]] std::array<TubeVertex, TubeSpanVertexCount> TubeSpanVertices(const TubeSpanInput& input) noexcept;
[[nodiscard]] const std::array<std::uint8_t, TubeSpanAppendCount>& TubeSpanOrder() noexcept;
// G:5017-5030 / G:5050-5073: from the neighbour's last tube vertex U: the join U and the next
// counter k = (int)(U / uScale - fraction) + 2, where the fraction is length / unit of the
// neighbour's last sample step when the neighbour has an odd number of samples, else 0.
struct TubeJoin final {
    float joinU{};
    std::int32_t counter{};
};
[[nodiscard]] float TubeJoinFraction(std::size_t neighbourSamples, float lastStepLength, float unit) noexcept;
[[nodiscard]] TubeJoin TubeJoinOf(float lastVertexU, float fraction, float uScale) noexcept;
// Neighbour admission: the +0x20 end (1 or 2 incident pieces) needs a non-empty neighbour tube,
// the +0x28 end (tried only when the +0x20 end has no 1 or 2 incident pieces) more than one vertex;
// both need more than one neighbour sample.
[[nodiscard]] bool TubeJoinAdmitted(bool fromStartEnd, std::size_t neighbourSamples,
    std::size_t neighbourTubeVertices) noexcept;

// ---- masts and catenary (140564E20 B1 :234-657, B6 :1347-1424) ----

// RB (Q4): the mast cadence and offset are the class's ($CATANARY_DISTANCE, $CATENARY_OFFSET, in metres) and the
// wire points the class pole's catalogue `wire_attachments`; the numbers below are the remaining native constants.
struct MastTuning final {
    float rightYawAdd{};          // RAIL_MAST_RIGHT_YAW_ADD: added to the yaw of a right-hand mast
    float roadProbeRadius{};      // RAIL_MAST_ROAD_PROBE_RADIUS
    float roadProbeHeight{};      // RAIL_MAST_ROAD_PROBE_HEIGHT
    float railProbeHeight{};      // PROBE_ANY_HEIGHT: the rail manager probe of a mast candidate
    float lightCullRadius{};      // RAIL_MAST_LIGHT_CULL_RADIUS
    float firstFraction{};        // RAIL_CATENARY_FIRST_FRACTION
};
[[nodiscard]] std::optional<MastTuning> LoadMastTuning(const char* site) noexcept;

// The mast cadence of a class in samples: every round(catenaryDistance / step) samples, the first interior mast at
// round(firstFraction * catenaryDistance / step) samples from the piece start. nullopt: no catenary distance, or a
// step / distance / fraction that is not finite and > 0 (the class gets no masts).
struct MastCadence final {
    std::uint32_t everySamples{};
    std::uint32_t firstSample{};
};
[[nodiscard]] std::optional<MastCadence> CadenceOf(std::optional<float> catenaryDistanceMeters, float stepMeters,
    float firstFraction) noexcept;

// The two vertices a mast adds to seg+0x278 (:1385, :1399): local points in the mast frame (the first two
// wire attachments of the class pole, authored order: lower, upper); normal (0, 1, 0), tangent (1, 0, 0), w 1;
// u 1 / 0, v the running mast index.
struct WireVertex final {
    V3 local;
    float u{};
    float v{};
};
[[nodiscard]] std::array<WireVertex, 2> WireStrip(std::uint32_t mastIndex, const V3& lower, const V3& upper) noexcept;
[[nodiscard]] V3 WireNormal() noexcept;
[[nodiscard]] V3 WireTangent() noexcept;
// The rotation y of a mast record: the track yaw, plus `rightYawAdd` on the right side (side > 0).
[[nodiscard]] float MastRecordYaw(float trackYaw, std::int32_t side, float rightYawAdd) noexcept;
// 1400EA1E0-paired erase of the first mast record when the +0x20 end point lists more than one link
// (+0x10 vector, :310-316, :1405-1414). The native test for the last record reads the +0x28 end at
// ring 1 (140565363: `cmp ebx, 1`, :317-323), so it needs at least one sample (:1415-1423).
[[nodiscard]] bool DropFirstMast(std::size_t startEndLinks) noexcept;
[[nodiscard]] bool DropLastMast(std::size_t endEndLinks, std::size_t sampleCount) noexcept;

}  // namespace wo_infrastructure::builder::builder_core::family::rail::geometry
