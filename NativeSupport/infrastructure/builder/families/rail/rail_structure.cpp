// F6b-A: the rail structure rules as pure functions (F6B_CONTRACT.md §1.1, §2 item 1;
// RAIL_NETWORK_BUILDER_RESEARCH.md §14). Pure C++20: no Windows, native, registry or logging
// includes; deterministic. Native lines: P = 1404FCAF0 (placement preview), V = 14051D160
// (validator), G = 140552090 (segment geometry), L = 140564E20 (mast loop); SOVIET64.exe
// SHA-256 296644a9...6841b8. Evidence labels: Confirmed (read at the cited lines), Supported
// (strongly implied), Default (an implementation choice, stated).
//
// Implementation defaults and deviations (not stated by the contract):
// - UndergroundSample tests the sample centre only, as the declared signature allows. Native
//   tests three probes per sample (-R side, +R side, centre; P:6119-6131) with the validator's R;
//   a caller that wants the side probes calls it again on laterally shifted decks, or accepts
//   the centre-only reading (Supported gap, listed in section 14 R-A1).
// - The native refusal of UndergroundSample is class 7 / text 0x45E on every failing probe;
//   the first interior sample whose centre fails is returned. `!(0 <= (y - terrain) + mgr24)` is
//   the native expression, so a NaN height also fails.
// - CheckConnector is skipped for manager2 as well: its native gate (P:5019) is manager type in
//   {0, 1, 4} (`(m & ~5) == 0 && m != 5`), which excludes manager 2. CheckSampleCount and
//   CheckCover are skipped for manager2 as the contract states (P:10132-10133, `!= 2`).
// - CheckSampleCount reads the underground end as `position.y < terrainY - undergroundEndDepthMeters` (strict; the
//   registry $TUNNEL_UNDERGROUND_END_DEPTH, native P:10183/P:10191 1.5, not
//   TunnelInputs::portalTerrainThresholdMeters); it ignores
//   `snapped` and `buildingAttachment` for manager 1 (the building exception is the foot
//   branch P:10134-10161). Native runs it only when no earlier refusal class is set
//   (`param_1[99] < 0`, P:10176): ordering is the caller's.
// - CheckCover applies the rail approach exemption (+0x9CC, P:6153-6167) unconditionally: this
//   API is rail-only. An end more than undergroundApproachThresholdMeters below its terrain
//   (strict) replaces that end's approach distance by undergroundApproachLengthMeters (native
//   multiplies 35 by 0, so 0 is the default).
// - PlanMasts: the first and last points always get a mast. Native removes the
//   end mast when both lateral sides are blocked (P:523-529 flags, 1405-1423) and when the end
//   point carries more than one piece (P:310-322): B applies the joined-end removal itself
//   (geometry::DropFirstMast/DropLastMast; M21 integrator: PlanMasts never drops for a shared end);
//   when both sides are blocked at the first or last sample this plan returns the right-hand
//   mast (the position native places before removing it).
// - RB (Q4, user 2026-10-15): the interior masts stand every request.cadenceSamples points, the first at point
//   request.firstSample (the class's $CATANARY_DISTANCE / step and RAIL_CATENARY_FIRST_FRACTION, see
//   geometry::CadenceOf), on the side request.sideOffsetMeters (the class's $CATENARY_OFFSET) for every rail form.
//   A request without a valid cadence or offset plans no mast: the registry is the only source.
// - PlanMasts' yaw is the RAW track yaw atan2(tangent.x, tangent.z) (D3D left-handed rotation about Y,
//   Supported; C3DVec3GetRotationXY's exact convention is not traced). The right-hand yaw addition
//   (RAIL_MAST_RIGHT_YAW_ADD) is added exactly once, by the record writer (geometry::MastRecordYaw,
//   rail_mast.cpp), so Mast::yaw is the same for both sides (M21 integrator).

#include "builder/families/rail/rail_structure.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <limits>

namespace wo_infrastructure::builder::builder_core::family::rail::structure {
namespace {

namespace sp = road_builder::structure_plan;

constexpr std::array<Refusal, 5> RuleTable{{
    {"bridge_underground", 7, 0x45E},       // P:6134-6135
    {"tunnel_short", 9, 0x458},             // P:10167-10168
    {"tunnel_cover", 8, 0x460},             // P:10202-10203
    {"tunnel_connector", 8, 0x460},         // P:5025-5026, P:5035-5036
    {"structure_end_on_sample", 3, 0x45A},  // V:377-378
}};

[[nodiscard]] float Distance3(const Vec3& a, const Vec3& b) noexcept {
    const float dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
    return std::sqrt(dx * dx + dy * dy + dz * dz);
}

[[nodiscard]] float PlanDistanceOf(const Vec3& a, const Vec3& b) noexcept {
    const float dx = b.x - a.x, dz = b.z - a.z;
    return std::sqrt(dx * dx + dz * dz);
}

// Unit horizontal direction, false below 1e-6 m.
[[nodiscard]] bool PlanUnitOf(const Vec3& d, Vec3& unit) noexcept {
    const float length = std::sqrt(d.x * d.x + d.z * d.z);
    if (!(length > 1e-6f) || !std::isfinite(length)) return false;
    unit = Vec3{d.x / length, 0.0f, d.z / length};
    return true;
}

// Plan lateral at sample k, native sign (t.z, -t.x): the chord over the neighbours (previous to
// next); coincident neighbours fall back to the nearest distinct sample ahead, then behind. Zero
// without a direction, so the side probes collapse onto the centre.
[[nodiscard]] Vec3 SampleLateral(const std::span<const Vec3> samples, const std::size_t k) noexcept {
    const std::size_t n = samples.size();
    if (n < 2 || k >= n) return {};
    const std::size_t from = k > 0 ? k - 1 : 0;
    const std::size_t to = k + 1 < n ? k + 1 : n - 1;
    Vec3 unit;
    const auto chord = [&](const Vec3& a, const Vec3& b) { return PlanUnitOf(Vec3{b.x - a.x, 0.0f, b.z - a.z}, unit); };
    if (chord(samples[from], samples[to])) return Vec3{unit.z, 0.0f, -unit.x};
    for (std::size_t j = k + 1; j < n; ++j)
        if (chord(samples[k], samples[j])) return Vec3{unit.z, 0.0f, -unit.x};
    for (std::size_t j = k; j-- > 0;)
        if (chord(samples[j], samples[k])) return Vec3{unit.z, 0.0f, -unit.x};
    return {};
}

// P:10183, P:10191: an end more than the registry $TUNNEL_UNDERGROUND_END_DEPTH under its terrain (strict).
[[nodiscard]] bool UndergroundEnd(const TunnelEnd& end, const float depthMeters) noexcept {
    return end.position.y < end.terrainY - depthMeters;
}

[[nodiscard]] road_builder::Vec3 ToRoad(const Vec3& v) noexcept { return road_builder::Vec3{v.x, v.y, v.z}; }

}  // namespace

Refusal Of(const Rule rule) noexcept {
    const auto index = static_cast<std::size_t>(rule);
    if (index >= RuleTable.size()) return Refusal{"internal", -1, -1};
    return RuleTable[index];
}

// ---------------------------------------------------------------- bridge

std::optional<std::uint32_t> UndergroundSample(const std::span<const Vec3> deck, const sp::TerrainSource& terrain,
    const float clearance, const float mgr24) noexcept {
    // P:6112-6139 (Confirmed): main 10, manager not 8, 9 or 0xF (the caller's gate). Per sample the
    // 3D distance to both end positions must exceed the clearance R (native mgr+0x20; RA: the registry
    // value, strict) before the height test; the
    // sample fails when 0 <= (y - terrain) + mgr+0x24 does not hold (class 7, text 0x45E).
    if (deck.size() < 3) return std::nullopt;
    const Vec3 a = deck.front();
    const Vec3 b = deck.back();
    for (std::size_t k = 1; k + 1 < deck.size(); ++k) {
        const Vec3 s = deck[k];
        if (!(Distance3(s, a) > clearance && Distance3(s, b) > clearance)) continue;
        const float ground = terrain.TerrainHeight(s.x, s.z);
        if (!(0.0f <= (s.y - ground) + mgr24)) return static_cast<std::uint32_t>(k);
    }
    return std::nullopt;
}

bool EndOnSample(const Vec3& end, const std::span<const std::span<const Vec3>> otherSamples) noexcept {
    // V:359-394 (Confirmed): exact float equality of x, y and z with any sample of any listed piece
    // (class 3, text 0x45A). The gate (main 10 or 0x14, bVar4, manager != 0xF) is the caller's.
    for (const std::span<const Vec3>& samples : otherSamples) {
        for (const Vec3& s : samples)
            if (s.x == end.x && s.y == end.y && s.z == end.z) return true;
    }
    return false;
}

float EndExemptRadius(const float clearance, const float exemptFactor) noexcept {
    return exemptFactor * clearance;   // P:7837, P:7841: mgr+0x20 + mgr+0x20 (RAIL_BRIDGE_END_EXEMPT_FACTOR = 2)
}

bool RailRowRuns(const Vec3& sample, const Vec3& first, const Vec3& last, const float clearance,
    const float exemptFactor) noexcept {
    const float radius = EndExemptRadius(clearance, exemptFactor);
    return radius < PlanDistanceOf(sample, first) && radius < PlanDistanceOf(sample, last);
}

// ---------------------------------------------------------------- tunnel

std::optional<Verdict> CheckConnector(const TunnelRequest& request) noexcept {
    // P:5015-5040 (Confirmed): main 0x14, mgr+0x9CB == 0 (the caller's), manager type in {0, 1, 4}
    // (`(m & 0xFFFFFFFA) == 0 && m != 5`): either end's connector record +0x3C >= 0.0.
    if (request.manager2) return std::nullopt;
    for (const TunnelEnd& end : request.ends) {
        if (end.connectorHeightMeters && 0.0f <= *end.connectorHeightMeters)
            return Verdict{Rule::TunnelConnector, -1};
    }
    return std::nullopt;
}

std::optional<Verdict> CheckSampleCount(const TunnelRequest& request) noexcept {
    // P:10172-10197 (Confirmed), manager 1: the registry minimum (native 0x32, 50); an end with
    // y < terrain - the underground end depth (strict) takes the count to the one-underground minimum (native 32),
    // and a second one to the both-underground minimum (native 14). The sample vector must be at least that long.
    if (request.manager2) return std::nullopt;
    const float depth = request.inputs.undergroundEndDepthMeters;
    const int underground = static_cast<int>(UndergroundEnd(request.ends[0], depth)) +
        static_cast<int>(UndergroundEnd(request.ends[1], depth));
    std::uint32_t required = request.inputs.minimumSamples;
    if (underground == 1) required = request.inputs.minimumSamplesOneUnderground;
    if (underground == 2) required = request.inputs.minimumSamplesBothUnderground;
    if (request.samples.size() < required) return Verdict{Rule::TunnelShort, -1};
    return std::nullopt;
}

std::optional<Verdict> CheckCover(const TunnelRequest& request, const sp::TerrainSource& terrain) noexcept {
    // P:6142-6188 and the consumer P:10200-10204 (Confirmed). Approach 35 m (inputs), cover -3.0.
    // Rail (+0x9CC != 0): an end with (end.y - terrain) < -0.5 replaces its approach by 0.
    if (request.manager2) return std::nullopt;
    const TunnelInputs& in = request.inputs;
    const std::span<const Vec3> samples{request.samples};
    const Vec3 a = request.ends[0].position;
    const Vec3 b = request.ends[1].position;
    float approachA = in.approachLengthMeters;
    float approachB = in.approachLengthMeters;
    if (request.ends[0].position.y - request.ends[0].terrainY < -in.undergroundApproachThresholdMeters)
        approachA = in.undergroundApproachLengthMeters;
    if (request.ends[1].position.y - request.ends[1].terrainY < -in.undergroundApproachThresholdMeters)
        approachB = in.undergroundApproachLengthMeters;
    const float limit = -in.minimumCoverMeters;
    const float radius = request.sideRadiusMeters;
    for (std::size_t k = 0; k < samples.size(); ++k) {
        const Vec3 s = samples[k];
        if (!(approachA < Distance3(s, a) && approachB < Distance3(s, b))) continue;   // P:6168-6171
        const Vec3 lateral = SampleLateral(samples, k);
        // -R, +R, centre in native order; the side probes carry the sample's own Y (P:5800-5827).
        const Vec3 probes[3] = {
            {s.x - radius * lateral.x, s.y, s.z - radius * lateral.z},
            {s.x + radius * lateral.x, s.y, s.z + radius * lateral.z},
            s,
        };
        for (const Vec3& probe : probes) {
            if (!(probe.y - terrain.TerrainHeight(probe.x, probe.z) <= limit))   // unordered compare refuses
                return Verdict{Rule::TunnelCover, static_cast<std::int32_t>(std::min<std::size_t>(
                    k, static_cast<std::size_t>(std::numeric_limits<std::int32_t>::max())))};
        }
    }
    return std::nullopt;
}

std::array<bool, 2> DecidePortals(const TunnelRequest& request) noexcept {
    // G:9603-9612 (Confirmed): the end point's +0x70 list empty, and terrain - threshold <= y.
    std::array<bool, 2> portals{};
    for (std::size_t i = 0; i < portals.size(); ++i) {
        const TunnelEnd& end = request.ends[i];
        portals[i] = !end.buildingAttachment &&
            end.terrainY - request.inputs.portalTerrainThresholdMeters <= end.position.y;
    }
    return portals;
}

// ---------------------------------------------------------------- switch node

std::optional<sp::SwitchNode> SwitchNodeFor(const std::span<const SwitchArm> existingArms,
    const std::span<const Vec3> newCourse, const bool atStart, const float nodeHeightAboveGround,
    const float freeElevatedMeters) noexcept {
    // Planner rule 12 / DM-32 (Default for the arm choice): the node belongs to the NEW piece; the
    // diverging track is the existing arm whose outward direction turns least from the new piece's.
    if (existingArms.empty() || newCourse.size() < 2) return std::nullopt;
    if (!(nodeHeightAboveGround > freeElevatedMeters)) return std::nullopt;

    // The new piece's direction away from the node.
    Vec3 outward;
    bool haveOutward = false;
    if (atStart) {
        for (std::size_t j = 1; j < newCourse.size() && !haveOutward; ++j)
            haveOutward = PlanUnitOf(Vec3{newCourse[j].x - newCourse[0].x, 0.0f, newCourse[j].z - newCourse[0].z}, outward);
    } else {
        const Vec3 node = newCourse.back();
        for (std::size_t j = newCourse.size() - 1; j-- > 0 && !haveOutward;)
            haveOutward = PlanUnitOf(Vec3{newCourse[j].x - node.x, 0.0f, newCourse[j].z - node.z}, outward);
    }
    if (!haveOutward) return std::nullopt;

    const SwitchArm* best = nullptr;
    float bestAngle = std::numeric_limits<float>::infinity();
    for (const SwitchArm& arm : existingArms) {
        if (arm.samples.size() < 2) continue;
        Vec3 direction;
        bool have = false;
        for (std::size_t j = 1; j < arm.samples.size() && !have; ++j)
            have = PlanUnitOf(Vec3{arm.samples[j].x - arm.samples[0].x, 0.0f, arm.samples[j].z - arm.samples[0].z}, direction);
        if (!have) continue;
        const float dot = std::clamp(direction.x * outward.x + direction.z * outward.z, -1.0f, 1.0f);
        const float angle = std::acos(dot);
        if (angle < bestAngle) {   // strict: the first arm wins a tie
            bestAngle = angle;
            best = &arm;
        }
    }
    if (best == nullptr) return std::nullopt;

    sp::SwitchNode node;
    if (atStart) {
        node.stationMeters = 0.0f;
    } else {
        float length = 0.0f;
        for (std::size_t j = 1; j < newCourse.size(); ++j) length += PlanDistanceOf(newCourse[j - 1], newCourse[j]);
        node.stationMeters = length;
    }
    node.divergingSamples.reserve(best->samples.size());
    for (const Vec3& s : best->samples) node.divergingSamples.push_back(ToRoad(s));
    node.divergingHalfWidthMeters = best->halfWidthMeters;
    return node;
}

// ---------------------------------------------------------------- masts and catenary

bool WantsMasts(const rules::PowerMode power, const Form form) noexcept {
    // L:234-239: no mast loop for main 0x14 (Confirmed); OVERHEAD draws masts, INTEGRATED does not
    // (registry policy, section 14 R-A2).
    return power == rules::PowerMode::Overhead && form != Form::Tunnel;
}

bool WantsWire(const rules::PowerMode power, const Form form) noexcept {
    return (power == rules::PowerMode::Overhead || power == rules::PowerMode::Integrated) && form != Form::Tunnel;
}

std::vector<Mast> PlanMasts(const MastRequest& request, const std::function<bool(const Vec3&)>& blocked) {
    // L:243-656 (Confirmed structure): intervals i = -1 .. n, each starting at P[i + 1] of the point
    // list P (end points first and last, so interval index j = i + 1 here). A mast is planned at the
    // start of interval j when j == 0, j is the last point, or j is an interior mast station: j >= firstSample and
    // (j - firstSample) is a multiple of cadenceSamples (RB Q4; native counted a countdown 7 then 15 in samples). The
    // left side (-offset along the plan lateral) is tried first; a hit moves the mast to the right
    // side; both blocked: skipped in the interior (native removes it later). Mast::yaw is the raw track yaw.
    std::vector<Mast> masts;
    const std::span<const Vec3> points = request.samples;
    const std::size_t count = points.size();
    if (count < 2) return masts;
    if (request.cadenceSamples < 1 || !std::isfinite(request.sideOffsetMeters) || !(request.sideOffsetMeters > 0.0f))
        return masts;
    const float side = request.sideOffsetMeters;

    const auto isBlocked = [&](const Vec3& position) { return blocked ? blocked(position) : false; };

    // Interval tangent: next point for all but the last point (the last uses the previous one: native
    // extrapolates past B along B - last sample). Coincident points fall back to the nearest distinct.
    const auto tangentAt = [&](const std::size_t j) {
        Vec3 unit;
        for (std::size_t k = j + 1; k < count; ++k)
            if (PlanUnitOf(Vec3{points[k].x - points[j].x, 0.0f, points[k].z - points[j].z}, unit)) return unit;
        for (std::size_t k = j; k-- > 0;)
            if (PlanUnitOf(Vec3{points[j].x - points[k].x, 0.0f, points[j].z - points[k].z}, unit)) return unit;
        return Vec3{0.0f, 0.0f, 1.0f};
    };
    const auto lastTangent = [&]() {
        Vec3 unit;
        for (std::size_t k = count - 1; k-- > 0;)
            if (PlanUnitOf(Vec3{points[count - 1].x - points[k].x, 0.0f, points[count - 1].z - points[k].z}, unit)) return unit;
        return Vec3{0.0f, 0.0f, 1.0f};
    };

    for (std::size_t j = 0; j < count; ++j) {
        const bool first = j == 0;
        const bool last = j == count - 1;
        const bool station = j >= request.firstSample && (j - request.firstSample) % request.cadenceSamples == 0;
        if (first || last || station) {
            const Vec3 direction = last ? lastTangent() : tangentAt(j);
            const Vec3 lateral{direction.z, 0.0f, -direction.x};
            const Vec3 origin = points[j];
            const Vec3 left{origin.x - lateral.x * side, origin.y, origin.z - lateral.z * side};
            const Vec3 right{origin.x + lateral.x * side, origin.y, origin.z + lateral.z * side};
            const float yaw = std::atan2(direction.x, direction.z);
            if (!isBlocked(left)) {
                masts.push_back(Mast{left, yaw, -1});
            } else if (!isBlocked(right) || first || last) {
                masts.push_back(Mast{right, yaw, 1});
            }
        }
    }
    return masts;
}

}  // namespace wo_infrastructure::builder::builder_core::family::rail::structure
