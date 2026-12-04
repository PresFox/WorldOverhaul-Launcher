// F6a worker B: the pure numbers and rules of the ground-rail generator, stamp and metro holders.
// See rail_geometry.h. Pure C++20, deterministic, no logging.

#include "builder/families/rail/rail_geometry.h"

#include "builder/families/rail/rail_constants.h"

#include <algorithm>
#include <bit>
#include <cmath>

namespace wo_infrastructure::builder::builder_core::family::rail::geometry {

namespace {
using constants::Key;
using constant_reader::Reader;
}  // namespace

// ---- builder constants ---------------------------------------------------------------------------------------

std::optional<Tuning> LoadTuning(const char* site) noexcept {
    Tuning t;
    Reader reader(site);
    reader.Float(Key::RAIL_HEIGHT_FLOOR, t.heightFloorRing);
    reader.Float(Key::RAIL_LOOKAHEAD_HEIGHT_FLOOR, t.heightFloorLookAhead);
    reader.NonNegativeFloat(Key::RAIL_END_RAMP_PER_SAMPLE, t.endRampPerSample);
    reader.Int(Key::RAIL_END_RAMP_SAMPLES, t.endRampMaximum, 0, 1 << 16);
    reader.Int(Key::RAIL_END_RAMP_SHORT_LIMIT, t.endRampShortLimit, 0, 1 << 16);
    reader.Int(Key::RAIL_END_RAMP_MIN_SAMPLES, t.endRampMinimumSamples, 0, 1 << 16);
    reader.NonNegativeFloat(Key::RAIL_LOOKAHEAD_THRESHOLD, t.lookAheadThreshold);
    reader.Int(Key::RAIL_LOOKAHEAD_FAR, t.lookAheadFar, 0, 256);
    reader.Int(Key::RAIL_LOOKAHEAD_NEAR, t.lookAheadNear, 0, 256);
    reader.Float(Key::RAIL_SLEEPER_START_OFFSET, t.sleeperStart);
    reader.PositiveFloat(Key::RAIL_BALLAST_TOE_FACTOR, t.ballastToeFactor);
    reader.Float(Key::RAIL_BALLAST_TEXTURE_U_LEFT, t.ballastLeftU);
    reader.Float(Key::RAIL_BALLAST_TEXTURE_U_RIGHT, t.ballastRightU);
    reader.Float(Key::RAIL_BALLAST_SLOPE_NORMAL_X, t.ballastSlopeNormal[0]);
    reader.Float(Key::RAIL_BALLAST_SLOPE_NORMAL_Y, t.ballastSlopeNormal[1]);
    reader.Float(Key::RAIL_BALLAST_SLOPE_NORMAL_Z, t.ballastSlopeNormal[2]);
    reader.Float(Key::RAIL_PROFILE_TEXTURE_U_1, t.profileU[0]);
    reader.Float(Key::RAIL_PROFILE_TEXTURE_U_2, t.profileU[1]);
    reader.Float(Key::RAIL_PROFILE_TEXTURE_U_3, t.profileU[2]);
    reader.Float(Key::RAIL_METRO_BRIDGE_LIFT, t.metroBridgeLift);
    reader.Int(Key::METRO_HOLDER_FIRST_SAMPLE, t.holderFirstSample, 0, 1 << 16);
    reader.Int(Key::METRO_HOLDER_STEP, t.holderStep, 1, 1 << 16);
    if (!reader.Ok()) return std::nullopt;
    if (t.lookAheadFar < t.lookAheadNear) {
        constants::Report(Key::RAIL_LOOKAHEAD_FAR, "out_of_range", site);
        return std::nullopt;
    }
    if (!(t.ballastSlopeNormal[0] != 0.0f || t.ballastSlopeNormal[1] != 0.0f || t.ballastSlopeNormal[2] != 0.0f)) {
        constants::Report(Key::RAIL_BALLAST_SLOPE_NORMAL_Y, "out_of_range", site);   // a zero vector cannot be normalised
        return std::nullopt;
    }
    return t;
}

std::optional<StampTuning> LoadStampTuning(const char* site) noexcept {
    StampTuning t;
    Reader reader(site);
    reader.Int(Key::RAIL_GROUND_BRUSH_STRIDE, t.stride, 1, 1 << 16);
    reader.Float(Key::RAIL_GROUND_DIRT_INNER, t.dirtInner);
    reader.Float(Key::RAIL_GROUND_DIRT_OUTER, t.dirtOuter);
    reader.Float(Key::RAIL_GROUND_GRASS_INNER, t.grassInner);
    reader.Float(Key::RAIL_GROUND_GRASS_OUTER, t.grassOuter);
    reader.Int(Key::GROUND_BRUSH_AMOUNT, t.brushAmount, 1, 255);
    reader.PositiveFloat(Key::GROUND_REVERT_PROBE_FACTOR, t.nearRadiusFactor);
    reader.PositiveFloat(Key::PROBE_ANY_HEIGHT, t.nearHeight);
    reader.Int(Key::RAIL_TUNNEL_GROUND_PORTAL_MARGIN, t.tunnelMargin, 0, 1 << 16);
    if (!reader.Ok()) return std::nullopt;
    return t;
}

std::optional<TubeTuning> LoadTubeTuning(const char* site) noexcept {
    TubeTuning t;
    Reader reader(site);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_HEIGHT_1, t.rowHeight[0]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_HEIGHT_2, t.rowHeight[1]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_HEIGHT_3, t.rowHeight[2]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_HEIGHT_4, t.rowHeight[3]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_WIDTH_1, t.rowWidth[0]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_WIDTH_2, t.rowWidth[1]);
    reader.PositiveFloat(Key::RAIL_TUNNEL_TUBE_ROW_WIDTH_3, t.rowWidth[2]);
    reader.NonNegativeFloat(Key::RAIL_TUNNEL_TUBE_ROW_WIDTH_4, t.rowWidth[3]);   // the apex: 0 sits on the centre line
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_1, t.textureV[0]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_2, t.textureV[1]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_3, t.textureV[2]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_4, t.textureV[3]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_5, t.textureV[4]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_6, t.textureV[5]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_7, t.textureV[6]);
    reader.Float(Key::RAIL_TUNNEL_TUBE_TEXTURE_V_8, t.textureV[7]);
    if (!reader.Ok()) return std::nullopt;
    return t;
}

std::optional<MastTuning> LoadMastTuning(const char* site) noexcept {
    MastTuning t;
    Reader reader(site);
    reader.Float(Key::RAIL_MAST_RIGHT_YAW_ADD, t.rightYawAdd);
    reader.PositiveFloat(Key::RAIL_MAST_ROAD_PROBE_RADIUS, t.roadProbeRadius);
    reader.PositiveFloat(Key::RAIL_MAST_ROAD_PROBE_HEIGHT, t.roadProbeHeight);
    reader.PositiveFloat(Key::PROBE_ANY_HEIGHT, t.railProbeHeight);
    reader.PositiveFloat(Key::RAIL_MAST_LIGHT_CULL_RADIUS, t.lightCullRadius);
    reader.PositiveFloat(Key::RAIL_CATENARY_FIRST_FRACTION, t.firstFraction);
    if (!reader.Ok()) return std::nullopt;
    return t;
}

// ---- ring heights ------------------------------------------------------------------------------------------

LateralHeights SettleLateral(float centreY, float leftTerrain, float rightTerrain, float floor) noexcept {
    // 140552090:2450-2460 (ring loop) and :2135-2145 (pre-pass): the same two comparisons.
    const float centre = centreY <= floor ? floor : centreY;
    LateralHeights out;
    out.left = leftTerrain <= centre ? centre : leftTerrain;
    out.right = rightTerrain <= out.left ? out.left : rightTerrain;
    return out;
}

std::int32_t EndRamp(std::int32_t count, const Tuning& tuning) noexcept {
    // :2146-2151: the maximum ramp, or count / 2 below the short limit.
    if (count < 0) return 0;
    return count < tuning.endRampShortLimit ? count / 2 : tuning.endRampMaximum;
}

float PrePassY(float centreY, float leftTerrain, float rightTerrain, std::int32_t ring, std::int32_t count,
    float startY, float endY, const Tuning& tuning) noexcept {
    const LateralHeights settled = SettleLateral(centreY, leftTerrain, rightTerrain, tuning.heightFloorRing);
    float y = settled.right;
    const std::int32_t ramp = EndRamp(count, tuning);
    // :2153-2160 the start ramp: end point 0's y minus the per-sample ramp, never under the terrain.
    if (count > tuning.endRampMinimumSamples && ring >= 0 && ring < ramp) {
        const float candidate = startY - static_cast<float>(ring) * tuning.endRampPerSample;
        y = candidate <= settled.right ? settled.right : candidate;
    }
    // :2161-2180 the end ramp: end point 1's y minus the per-sample ramp per remaining sample, a lower bound.
    if (count - ramp <= ring && ring < count) {
        const float remaining = static_cast<float>(count - ring - 1) * tuning.endRampPerSample;
        if (y < endY - remaining) y = endY - remaining;
    }
    return y;
}

float LookAheadNeeded(float sampleY, float leftTerrain, float rightTerrain, float floor) noexcept {
    // :2531-2542.
    const float centre = sampleY <= floor ? floor : sampleY;
    const float left = leftTerrain <= centre ? centre : leftTerrain;
    return rightTerrain <= left ? left : rightTerrain;
}

bool LookAheadApplies(float ringY, float neededY, float threshold) noexcept {
    return threshold < std::fabs(neededY - ringY);   // :2545
}

float LookAheadFraction(float distanceAt, float distanceRing, float distanceFar) noexcept {
    const float span = distanceFar - distanceRing;
    if (!(std::fabs(span) > 1e-9f)) return 0.0f;   // native divides by zero here; a degenerate span keeps the ring y
    return (distanceAt - distanceRing) / span;
}

float Lerp(float from, float to, float t) noexcept {
    return from + t * (to - from);
}

std::array<ProfileVertex, 6> RailProfile(float halfWidth, float height, const std::array<float, 3>& profileU) noexcept {
    // :2626-2734, one rail. Base (x0, -height, 0); the top is `height` above it.
    return {{
        {-halfWidth, height, profileU[0], false, 0},   // :2626-2644 x - half, y + height; normal = terrain; tangent (1,0,0)
        {halfWidth, height, profileU[1], false, 1},    // :2645-2663 x + half, y + height
        {-halfWidth, 0.0f, profileU[1], true, 2},      // :2664-2688 x - half; terrain normal and (0,-1,0), both rotated
        {-halfWidth, height, profileU[2], true, 2},    // :2689-2698 same normal and tangent as the previous
        {halfWidth, 0.0f, profileU[1], true, 4},       // :2699-2723 x + half; fresh terrain normal, (0,-1,0), rotated
        {halfWidth, height, profileU[2], true, 4},     // :2724-2734 same as the previous
    }};
}

std::array<float, 2> RailCentres(float gaugeMeters) noexcept {
    const float half = gaugeMeters * 0.5f;
    return {-half, half};   // :2613-2625 iVar6 0, then 1
}

std::array<BallastVertex, 6> BallastRing(const Tuning& tuning) noexcept {
    return {{
        {Stream::Ballast218, Point::RightEdge, tuning.ballastRightU},   // :3928
        {Stream::Ballast218, Point::LeftEdge, tuning.ballastLeftU},     // :3954
        {Stream::Inner248, Point::RightEdge, tuning.ballastRightU},     // :3981
        {Stream::Inner248, Point::RightSlope, 1.0f},                    // :3990
        {Stream::Outer230, Point::LeftSlope, 0.0f},                     // :4015
        {Stream::Outer230, Point::LeftEdge, tuning.ballastLeftU},       // :4027
    }};
}

float NextV(float v, float ringDistance, float vScale) noexcept {
    return v + ringDistance * vScale;   // :4029
}

SleeperWalk BeginSleepers(float carry, float length, float spacing) noexcept {
    SleeperWalk walk;
    walk.station = carry;
    walk.length = length;
    walk.spacing = spacing;   // the admitted registry value (NextSleeper refuses a spacing that is not finite and > 0)
    return walk;
}

bool NextSleeper(SleeperWalk& walk, float& station) noexcept {
    // `if (s < len) do { place; s += spacing } while (s < len)` is the same as placing while s < len.
    if (!(std::isfinite(walk.spacing) && walk.spacing > 0.0f)) return false;   // RA: no native spacing hides a missing one
    if (!(walk.station < walk.length) || walk.emitted >= MaximumSleeperStationsPerRing) return false;
    station = walk.station;
    walk.station += walk.spacing;
    ++walk.emitted;
    return true;
}

float SleeperCarry(const SleeperWalk& walk) noexcept {
    return walk.station - walk.length;   // :2786 also runs when no sleeper was placed
}

Sleepers SleepersOnRing(float carry, float length, float spacing) {
    Sleepers out;
    SleeperWalk walk = BeginSleepers(carry, length, spacing);
    float station{};
    while (NextSleeper(walk, station)) out.stations.push_back(station);
    out.carry = SleeperCarry(walk);
    return out;
}

float SleeperRingLength(bool lastRing, float distanceHere, float distanceNext, float segmentLength) noexcept {
    return lastRing ? segmentLength - distanceHere   // :2745
                    : distanceNext - distanceHere;   // :2749
}

std::size_t SleeperVariant(std::size_t recordCount, std::size_t variants) noexcept {
    return variants ? recordCount % variants : 0;   // :2768 (count - count / 5 * 5)
}

std::optional<float> SleeperSpacing(float registrySpacing) noexcept {
    if (std::isfinite(registrySpacing) && registrySpacing > 0.0f) return registrySpacing;
    return std::nullopt;
}

bool HoldersApply(std::int32_t count, std::int32_t first) noexcept {
    return first < count - 1;   // 140564E20:666
}

std::vector<std::int32_t> HolderSamples(std::int32_t count, std::int32_t first, std::int32_t step) {
    std::vector<std::int32_t> out;
    if (!HoldersApply(count, first) || step < 1) return out;
    for (std::int32_t sample = first; sample < count - 1; sample += step) out.push_back(sample);   // :722-725
    return out;
}

std::vector<std::int32_t> StampIndices(std::int32_t count, std::int32_t stride) {
    std::vector<std::int32_t> out;
    if (count < 0 || stride < 1) return out;
    for (std::int32_t index = StampFirstIndex; index <= count; index += stride) out.push_back(index);
    return out;
}

StampSteps StampAt(Phase phase, bool complete, bool infrastructureNear, bool tunnelInterior) noexcept {
    StampSteps steps;
    if (tunnelInterior) return steps;
    switch (phase) {
    case Phase::Planning:
        steps.grass = true;
        break;
    case Phase::Activation:
        steps.dirt = true;
        break;
    case Phase::Revert:
        steps.dirt = complete;
        steps.grass = !infrastructureNear;
        break;
    }
    return steps;
}

bool TunnelInterior(bool tunnel, std::int32_t index, std::int32_t count, std::int32_t margin) noexcept {
    return tunnel && margin < index && index < count - margin;
}

// ======================================================================================
// F6b worker B: bridge and tunnel forms, tube, masts (see rail_geometry.h).
// ======================================================================================

namespace {

// The C3DVECTOR3 operators the native calls (C3DDLL64): component-wise single-precision.
V3 Add(const V3& a, const V3& b) noexcept { return V3{a.x + b.x, a.y + b.y, a.z + b.z}; }
V3 Sub(const V3& a, const V3& b) noexcept { return V3{a.x - b.x, a.y - b.y, a.z - b.z}; }
V3 Neg(const V3& a) noexcept { return V3{-a.x, -a.y, -a.z}; }
V3 Mul(const V3& a, const float s) noexcept { return V3{a.x * s, a.y * s, a.z * s}; }

// One wall offset: ((dir * factor) * width) * 0.5, or (dir * width) * 0.5 for the floor edge.
V3 WallOffset(const V3& dir, const float factor, const bool hasFactor, const float width) noexcept {
    const V3 scaled = hasFactor ? Mul(dir, factor) : dir;
    return Mul(Mul(scaled, width), 0.5f);
}

}  // namespace

bool HasHeightPass(const Form form) noexcept {
    return form == Form::Ground;
}

bool SlopeUsesTerrain(const Form form) noexcept {
    return form == Form::Ground;
}

LateralHeights StructureLateral(const float centreY, const Form form, const bool metro, const float metroLift) noexcept {
    const float y = form == Form::Bridge && metro ? centreY + metroLift : centreY;
    return LateralHeights{y, y};
}

std::array<TubeVertex, TubeSpanVertexCount> TubeSpanVertices(const TubeSpanInput& in) noexcept {
    const V3 up{0.0f, 1.0f, 0.0f};
    const V3 down = Neg(up);
    const TubeTuning& tuning = in.tuning;
    const float rowY[5]{
        in.floorDrop,
        in.height * tuning.rowHeight[0],
        in.height * tuning.rowHeight[1],
        in.height * tuning.rowHeight[2],
        in.height * tuning.rowHeight[3],
    };
    const float rowFactor[5]{1.0f, tuning.rowWidth[0], tuning.rowWidth[1], tuning.rowWidth[2], tuning.rowWidth[3]};
    // Texture V bands: left wall rows 0..3 are bands 1, 3, 4, 5 and the apex 0; the right wall bands 2, 6, 7, 8 and 1.
    const float vThird = tuning.textureV[0];
    const float vTwoThirds = tuning.textureV[1];
    const float leftV[5]{vThird, tuning.textureV[2], tuning.textureV[3], tuning.textureV[4], 0.0f};
    const float rightV[5]{vTwoThirds, tuning.textureV[5], tuning.textureV[6], tuning.textureV[7], 1.0f};

    const float nearU = in.counter * in.uScale;
    const float nearJoinU = in.useJoin ? in.joinU : nearU;   // G:5175-5182 and the rows that repeat it
    const float farU = ((in.length / in.unit) + in.counter) * in.uScale;
    const V3 run = Mul(in.direction, in.length);

    // base(y): the ring centre lowered or raised; wall(dir, row, sign): the lateral offset of a row.
    const auto base = [&](const float y) { return V3{in.start.x + 0.0f, in.start.y + y, in.start.z + 0.0f}; };
    const auto wall = [&](const V3& dir, const std::size_t row) {
        return WallOffset(dir, rowFactor[row], row != 0, in.width);   // the apex factor 0 keeps it on the centre line
    };
    const auto nearLeft = [&](const std::size_t row) { return Sub(base(rowY[row]), wall(in.side, row)); };
    const auto farLeft = [&](const std::size_t row) {
        return Add(Sub(base(rowY[row]), wall(in.farSide, row)), run);
    };
    const auto nearRight = [&](const std::size_t row) { return Add(base(rowY[row]), wall(in.side, row)); };
    const auto farRight = [&](const std::size_t row) {
        return Add(Add(base(rowY[row]), wall(in.farSide, row)), run);
    };

    std::array<TubeVertex, TubeSpanVertexCount> out{};
    const auto set = [&](const std::size_t index, const V3& position, const V3& normal, const float u,
                         const float v) {
        out[index] = TubeVertex{position, normal, in.direction, u, v, 1.0f};
    };

    // Left wall rows, near / far pairs (V1..V10): rows 0, 1, 2, 3, apex. Near rows 0, 2, 3 use the
    // join U at span -1; rows 1 and the apex take the plain counter (G:5287, G:5362).
    set(0, nearLeft(0), in.side, nearJoinU, leftV[0]);
    set(1, nearLeft(1), in.side, nearU, leftV[1]);
    set(2, farLeft(0), in.farSide, farU, leftV[0]);
    set(3, farLeft(1), in.farSide, farU, leftV[1]);
    set(4, nearLeft(2), in.side, nearJoinU, leftV[2]);
    set(5, farLeft(2), in.farSide, farU, leftV[2]);
    set(6, nearLeft(3), in.side, nearJoinU, leftV[3]);
    set(7, farLeft(3), in.farSide, farU, leftV[3]);
    set(8, nearLeft(4), down, nearU, leftV[4]);
    set(9, farLeft(4), down, farU, leftV[4]);
    // Floor strip (V11..V14).
    set(10, nearLeft(0), up, nearJoinU, vThird);
    set(11, farLeft(0), up, farU, vThird);
    set(12, nearRight(0), up, nearJoinU, vTwoThirds);
    set(13, farRight(0), up, farU, vTwoThirds);
    // Right wall rows (V15..V24): the normals face into the tube.
    const V3 insideNear = Neg(in.side);
    const V3 insideFar = Neg(in.farSide);
    set(14, nearRight(0), insideNear, nearJoinU, rightV[0]);
    set(15, farRight(0), insideFar, farU, rightV[0]);
    set(16, nearRight(1), insideNear, nearJoinU, rightV[1]);
    set(17, farRight(1), insideFar, farU, rightV[1]);
    set(18, nearRight(2), insideNear, nearJoinU, rightV[2]);
    set(19, farRight(2), insideFar, farU, rightV[2]);
    set(20, nearRight(3), insideNear, nearJoinU, rightV[3]);
    set(21, farRight(3), insideFar, farU, rightV[3]);
    set(22, nearRight(4), down, nearU, rightV[4]);
    set(23, farRight(4), down, farU, rightV[4]);
    return out;
}

const std::array<std::uint8_t, TubeSpanAppendCount>& TubeSpanOrder() noexcept {
    // The 54 AppendVertex calls of one span, 0-based vertex indices (V1 = 0), in native order
    // (G:5707-5761): eighteen triangles.
    static constexpr std::array<std::uint8_t, TubeSpanAppendCount> order{
        0, 1, 2, 1, 3, 2, 1, 4, 3, 4, 5, 3, 4, 6, 5, 6, 7, 5, 6, 8, 7, 8, 9, 7,
        10, 11, 12, 12, 11, 13,
        14, 15, 16, 16, 15, 17, 16, 17, 18, 18, 17, 19, 18, 19, 20, 20, 19, 21, 20, 21, 22, 22, 21, 23};
    return order;
}

float TubeJoinFraction(const std::size_t neighbourSamples, const float lastStepLength, const float unit) noexcept {
    return (neighbourSamples & 1u) ? lastStepLength / unit : 0.0f;
}

TubeJoin TubeJoinOf(const float lastVertexU, const float fraction, const float uScale) noexcept {
    TubeJoin join;
    join.joinU = lastVertexU;
    join.counter = static_cast<std::int32_t>(lastVertexU / uScale - fraction) + 2;
    return join;
}

bool TubeJoinAdmitted(const bool fromStartEnd, const std::size_t neighbourSamples,
    const std::size_t neighbourTubeVertices) noexcept {
    if (neighbourSamples <= 1) return false;
    return fromStartEnd ? neighbourTubeVertices != 0 : neighbourTubeVertices > 1;
}

std::optional<MastCadence> CadenceOf(const std::optional<float> catenaryDistanceMeters, const float stepMeters,
    const float firstFraction) noexcept {
    if (!catenaryDistanceMeters || !std::isfinite(*catenaryDistanceMeters) || !(*catenaryDistanceMeters > 0.0f))
        return std::nullopt;
    if (!std::isfinite(stepMeters) || !(stepMeters > 0.0f) || !std::isfinite(firstFraction) || !(firstFraction >= 0.0f))
        return std::nullopt;
    const float samples = *catenaryDistanceMeters / stepMeters;
    constexpr float Limit = 1048576.0f;
    if (!std::isfinite(samples) || samples > Limit) return std::nullopt;
    MastCadence cadence;
    cadence.everySamples = static_cast<std::uint32_t>(std::max(1.0f, std::round(samples)));
    cadence.firstSample = static_cast<std::uint32_t>(std::round(firstFraction * samples));
    return cadence;
}

std::array<WireVertex, 2> WireStrip(const std::uint32_t mastIndex, const V3& lower, const V3& upper) noexcept {
    const float v = static_cast<float>(mastIndex);
    return {{
        {lower, 1.0f, v},    // :1385 (u 1)
        {upper, 0.0f, v},    // :1399 (u 0)
    }};
}

V3 WireNormal() noexcept {
    return V3{0.0f, 1.0f, 0.0f};
}

V3 WireTangent() noexcept {
    return V3{1.0f, 0.0f, 0.0f};
}

float MastRecordYaw(const float trackYaw, const std::int32_t side, const float rightYawAdd) noexcept {
    return side > 0 ? trackYaw + rightYawAdd : trackYaw;
}

bool DropFirstMast(const std::size_t startEndLinks) noexcept {
    return startEndLinks > 1;
}

bool DropLastMast(const std::size_t endEndLinks, const std::size_t sampleCount) noexcept {
    return endEndLinks > 1 && sampleCount >= 1;
}

}  // namespace wo_infrastructure::builder::builder_core::family::rail::geometry
