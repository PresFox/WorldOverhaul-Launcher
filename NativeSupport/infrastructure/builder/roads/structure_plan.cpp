// Managed pillar and span planner (PLAN.md P8b; contract in structure_plan.h).
// Owner: P8b worker A (P8B_CONTRACT.md §2 item 1).
//
// P8b-A review fixes (each with a failing case in tests/structure_plan_validation.cpp C1, C5, C6,
// C8 and C15); where structure_plan.h's "Implementation defaults" text differs, this list wins:
// - Straight native-parity candidates are the n + 1 joints r/2 + k*L, k = 0..n: 140552090's pillar
//   test `i < n` (:9020) runs for i = -1..n-1 (R67 §3 item 5: "for k = 0 .. n").
// - Straight forms are laid along the 3D arc of the deck, as 1405622F0 lerps its joints and pieces
//   along the 3D chord (:8908-8911, :9111-9112); stations stay plan-view (network_model.h).
//   $PILLAR_DISTANCE candidates use the same metric, so they stay on the joints on a slope.
// - Native curved cadence counts all N samples (both end points included): sections i = -1..N-1,
//   the penultimate pillar at i == N-2 (:8812-8815, :8869-8873).
// - Deck scaleAlong: 3D piece length / mesh Z extent ($PILLAR_SPACING sets the joint spacing, not
//   the mesh length); a curved section is 1.25 x its 3D gap / mesh Z extent (:8802-8805).
// - Pillar stacks step down by the pillar mesh's minimum Y (bbox +4, :9057, :8858); a stretched
//   pillar (segment +0x130) stays unscaled when the stack height fits one piece (:9063-9087).
// - Place mode: a zone touching an end (a ramp's merge part that LevelMergeParts levelled onto the
//   host deck) keeps its input Y; the chord runs from the zone's inner boundary sample.
// - PostRemoval: a new free end on an imported piece (planRule 0) gets no end pillar
//   (P8B_CONTRACT.md "Changed since PLAN" item 6).

// P9P-B (P9P_CONTRACT.md §3): PlanStructure is split into Prepare + station search + Finish (output
// unchanged); PlanParallelStructures aligns one pillar row set across the copies of a parallel
// gesture. Writer defaults: the row window and step are the reference copy's, in drawn metres;
// rule 10 between copies is a plan-view test (footprint + other deck half width + clearance) that
// ignores height, because parallel copies share a level; managed rule 11 stays in Prepare, so a
// building refusal still precedes a pillar refusal as before.

#include "builder/roads/structure_plan.h"

#include "builder/core/builder_constants.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <functional>
#include <limits>
#include <memory>
#include <optional>
#include <set>
#include <span>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::road_builder::structure_plan {

namespace {

namespace constants = builder_core::constants;

constexpr float Epsilon = 1e-4f;
constexpr float BuildingSampleStepMeters = 0.5f;
constexpr float SweptSampleStepMeters = 0.5f;
constexpr float ZoneEndToleranceMeters = 0.01f;   // a zone touches an end within 1 cm

[[nodiscard]] bool Finite(const float v) noexcept { return std::isfinite(v); }
[[nodiscard]] bool Finite(const Vec3& v) noexcept { return Finite(v.x) && Finite(v.y) && Finite(v.z); }

[[nodiscard]] float Distance3(const Vec3& a, const Vec3& b) noexcept {
    const float dx = b.x - a.x, dy = b.y - a.y, dz = b.z - a.z;
    return std::sqrt(dx * dx + dy * dy + dz * dz);
}

[[nodiscard]] Refusal MakeRefusal(const char* reason, const std::uint32_t textId, const std::int32_t nativeClass,
    const std::uint32_t managedRule, const std::uint32_t plannerRule, const float station,
    const std::uint64_t obstacle = 0) noexcept {
    return Refusal{reason, textId, nativeClass, managedRule, plannerRule, station, obstacle};
}

[[nodiscard]] Refusal Internal(const float station = -1.0f) noexcept {
    return MakeRefusal(ReasonInvalidInput, 0, -1, 0, 0, station);
}

// A builder constant the planner needs is absent (the Require helper reported which).
[[nodiscard]] Refusal MissingConstant() noexcept {
    return MakeRefusal(constants::MissingToken, 0, -1, 0, 0, -1.0f);
}

// ---------------------------------------------------------------- 2D geometry

struct Closest final {
    float distance{};
    float t{};
};

[[nodiscard]] Closest ClosestOnSegment(const float px, const float pz, const Vec3& a, const Vec3& b) noexcept {
    const float dx = b.x - a.x, dz = b.z - a.z;
    const float lengthSquared = dx * dx + dz * dz;
    float t = 0.0f;
    if (lengthSquared > 1e-12f) t = std::clamp(((px - a.x) * dx + (pz - a.z) * dz) / lengthSquared, 0.0f, 1.0f);
    const float cx = a.x + dx * t - px, cz = a.z + dz * t - pz;
    return {std::sqrt(cx * cx + cz * cz), t};
}

[[nodiscard]] float PointBoxDistance(const float x, const float z, const BuildingObstacle& box) noexcept {
    const float dx = std::max({box.minX - x, 0.0f, x - box.maxX});
    const float dz = std::max({box.minZ - z, 0.0f, z - box.maxZ});
    return std::sqrt(dx * dx + dz * dz);
}

// Liang-Barsky clip of the plan-view segment against the box.
[[nodiscard]] bool SegmentHitsBox(const Vec3& a, const Vec3& b, const BuildingObstacle& box) noexcept {
    float t0 = 0.0f, t1 = 1.0f;
    const float d[2] = {b.x - a.x, b.z - a.z};
    const float p0[2] = {a.x, a.z};
    const float lo[2] = {box.minX, box.minZ};
    const float hi[2] = {box.maxX, box.maxZ};
    for (int k = 0; k < 2; ++k) {
        if (std::fabs(d[k]) < 1e-12f) {
            if (p0[k] < lo[k] || p0[k] > hi[k]) return false;
            continue;
        }
        float ta = (lo[k] - p0[k]) / d[k];
        float tb = (hi[k] - p0[k]) / d[k];
        if (ta > tb) std::swap(ta, tb);
        t0 = std::max(t0, ta);
        t1 = std::min(t1, tb);
        if (t0 > t1) return false;
    }
    return true;
}

[[nodiscard]] float SegmentBoxDistance(const Vec3& a, const Vec3& b, const BuildingObstacle& box) noexcept {
    if (SegmentHitsBox(a, b, box)) return 0.0f;
    float best = std::min(PointBoxDistance(a.x, a.z, box), PointBoxDistance(b.x, b.z, box));
    const float cx[4] = {box.minX, box.maxX, box.maxX, box.minX};
    const float cz[4] = {box.minZ, box.minZ, box.maxZ, box.maxZ};
    for (int k = 0; k < 4; ++k) best = std::min(best, ClosestOnSegment(cx[k], cz[k], a, b).distance);
    return best;
}

[[nodiscard]] float DistanceToPolyline(const float x, const float z, const std::span<const Vec3> line) noexcept {
    float best = std::numeric_limits<float>::max();
    if (line.size() == 1) return PlanDistance({x, 0.0f, z}, line[0]);
    for (std::size_t i = 0; i + 1 < line.size(); ++i) best = std::min(best, ClosestOnSegment(x, z, line[i], line[i + 1]).distance);
    return best;
}

// ---------------------------------------------------------------- derived inputs

[[nodiscard]] float PlacementClearance(const StructureInputs& in) noexcept {
    const float c = in.placementClearanceMeters.value_or(0.0f);
    return Finite(c) && c > 0.0f ? c : 0.0f;
}

[[nodiscard]] float SupportDepth(const StructureInputs& in) noexcept {
    if (in.supportDepthMeters && Finite(*in.supportDepthMeters)) return *in.supportDepthMeters;
    if (in.deckVerticalOffsetMeters && Finite(*in.deckVerticalOffsetMeters)) return *in.deckVerticalOffsetMeters;
    return DefaultSupportDepthMeters;
}

[[nodiscard]] float PillarRadius(const std::int32_t manager, const StructureInputs& in) noexcept {
    if (in.pillarBounds) {
        const MeshBounds& b = *in.pillarBounds;
        const float r = std::max({std::fabs(b.minimum.x), std::fabs(b.maximum.x), std::fabs(b.minimum.z),
            std::fabs(b.maximum.z)});
        if (Finite(r)) return r;
    }
    if (in.curvedAlignment) return NativeCurvedPillarRadiusMeters;
    return manager == 4 ? NativeFootpathPillarRadiusMeters : NativeRoadPillarRadiusMeters;
}

// Stack step: each next piece sits lower by the pillar mesh's minimum Y (bbox +4,
// 140552090.c:9057 straight, :8858 curved); the mesh origin is the piece top.
[[nodiscard]] float PillarStep(const StructureInputs& in) noexcept {
    if (!in.pillarBounds) return 0.0f;
    const float step = -in.pillarBounds->minimum.y;
    return Finite(step) && step > 1e-3f ? step : 0.0f;
}

// Stretched mode compares and scales with the full Y extent (bbox +0x10 - +4, :9064-9068).
[[nodiscard]] float PillarFullHeight(const StructureInputs& in) noexcept {
    if (!in.pillarBounds) return 0.0f;
    const float h = in.pillarBounds->maximum.y - in.pillarBounds->minimum.y;
    return Finite(h) && h > 1e-3f ? h : 0.0f;
}

[[nodiscard]] float DeckHalfWidth(const StructureRequest& r) noexcept {
    const float factor = r.inputs && r.inputs->meshWidthFactor && Finite(*r.inputs->meshWidthFactor) &&
            *r.inputs->meshWidthFactor > 0.0f ? *r.inputs->meshWidthFactor : 1.0f;
    const float w = r.course.halfWidthMeters * factor;
    return Finite(w) && w > 0.0f ? w : 0.0f;
}

// Deck underside below the deck sample Y (R32: the deck mesh's walking surface
// is local y = 0, so the mesh's minimum Y is the underside).
[[nodiscard]] float DeckUndersideOffset(const StructureInputs& in) noexcept {
    if (in.primaryBounds && Finite(in.primaryBounds->minimum.y)) return std::min(in.primaryBounds->minimum.y, 0.0f);
    return -SupportDepth(in);
}

// Z extent of the deck mesh a scale refers to: the primary mesh bounds, else the registry's
// primarySpanLengthMeters (GetStructureInputs measures it on the same mesh). Native end pieces and
// curved sections use the secondary mesh (+0x7B8, :8798, :9115): sections and End spans take its
// extent (SectionLength, PlanSpans).
[[nodiscard]] std::optional<float> MeshLength(const StructureInputs& in) noexcept {
    if (in.primaryBounds) {
        const float z = in.primaryBounds->maximum.z - in.primaryBounds->minimum.z;
        if (Finite(z) && z > 0.1f) return z;
    }
    if (in.primarySpanLengthMeters && Finite(*in.primarySpanLengthMeters) && *in.primarySpanLengthMeters > 0.1f)
        return *in.primarySpanLengthMeters;
    return std::nullopt;
}

// Z extent of a curved section: native scales each section by the bounds of the mesh it places, the
// secondary (140552090.c:8798-8805). Dividing by the primary's (often ~40 m) shrank sections 5-15x into
// plates across the deck (live 2026-10-21). Without secondary bounds, MeshLength.
[[nodiscard]] std::optional<float> SectionLength(const StructureInputs& in) noexcept {
    if (in.secondaryBounds) {
        const float z = in.secondaryBounds->maximum.z - in.secondaryBounds->minimum.z;
        if (Finite(z) && z > 0.1f) return z;
    }
    return MeshLength(in);
}

// Straight joint spacing: $PILLAR_SPACING, else the primary span, else the
// primary mesh Z extent.
[[nodiscard]] std::optional<float> StraightSpan(const StructureInputs& in) noexcept {
    if (in.pillarSpacingMeters && Finite(*in.pillarSpacingMeters) && *in.pillarSpacingMeters > 0.1f)
        return *in.pillarSpacingMeters;
    if (in.primarySpanLengthMeters && Finite(*in.primarySpanLengthMeters) && *in.primarySpanLengthMeters > 0.1f)
        return *in.primarySpanLengthMeters;
    if (in.primaryBounds) {
        const float z = in.primaryBounds->maximum.z - in.primaryBounds->minimum.z;
        if (Finite(z) && z > 0.1f) return z;
    }
    return std::nullopt;
}

[[nodiscard]] std::optional<float> PillarDistance(const StructureInputs& in) noexcept {
    if (in.pillarDistanceMeters && Finite(*in.pillarDistanceMeters) && *in.pillarDistanceMeters > 0.1f)
        return *in.pillarDistanceMeters;
    return std::nullopt;
}

[[nodiscard]] bool UsesCadence(const StructureInputs& in) noexcept {
    return !PillarDistance(in) && in.curvedAlignment && in.pillarSampleCadence &&
        in.pillarSampleCadence->resetCountdown > 0;
}

// Planner rule 2's base clearance (before the per-end DM-29 test).
[[nodiscard]] float BaseEndClearance(const StructureInputs& in, const float length) noexcept {
    if (in.pillarEndClearanceMeters && Finite(*in.pillarEndClearanceMeters))
        return std::max(0.0f, *in.pillarEndClearanceMeters);
    if (!in.nativeConditionalEndExclusion || in.curvedAlignment) return 0.0f;
    if (in.primarySpanLengthMeters && *in.primarySpanLengthMeters > length) return 0.0f;
    return std::max(0.0f, in.nativeConditionalEndExclusionMeters);
}

// ---------------------------------------------------------------- course

struct Course final {
    std::vector<Vec3> samples;
    std::vector<float> stations;   // plan-view (network_model.h)
    std::vector<float> arcs;       // 3D arc length per sample (straight forms, 1405622F0's chord metric)
    float length{};
    float arcLength{};

    [[nodiscard]] std::optional<StationPoint> At(const float station) const noexcept {
        return PointAtStation(samples, stations, std::clamp(station, 0.0f, length));
    }

    // Plan-view station of a 3D arc length (linear within a sample gap).
    [[nodiscard]] float StationAtArc(const float arc) const noexcept {
        if (arcs.size() < 2 || arcs.size() != stations.size()) return 0.0f;
        const float d = std::clamp(arc, 0.0f, arcLength);
        const auto upper = std::upper_bound(arcs.begin(), arcs.end(), d);
        std::size_t i = upper == arcs.begin() ? 0 : static_cast<std::size_t>(upper - arcs.begin()) - 1;
        if (i >= arcs.size() - 1) i = arcs.size() - 2;
        const float gap = arcs[i + 1] - arcs[i];
        const float t = gap > 0.0f ? std::clamp((d - arcs[i]) / gap, 0.0f, 1.0f) : 0.0f;
        return stations[i] + (stations[i + 1] - stations[i]) * t;
    }
};

[[nodiscard]] Course MakeCourse(std::vector<Vec3> samples) {
    Course c;
    c.stations = CumulativeStations(samples);
    c.arcs.reserve(samples.size());
    float total = 0.0f;
    for (std::size_t i = 0; i < samples.size(); ++i) {
        if (i) total += Distance3(samples[i - 1], samples[i]);
        c.arcs.push_back(total);
    }
    c.samples = std::move(samples);
    c.length = c.stations.empty() ? 0.0f : c.stations.back();
    c.arcLength = total;
    return c;
}

// ---------------------------------------------------------------- the pier footprint (Martijn 2026-11-13)
//
// "Use the real pier shape": a pier blocks by its plan box, the pillar mesh's x extent across the course and its z extent
// along it (the record faces the course tangent, structure_records PillarRecord), centred on the station. It replaces the
// disc of the largest horizontal extent, which made road_bridge_concrete_989's 12.4 m wide, 1.4 m thick pier block like a
// 12.4 m round one along the bridge too (18 m from a highway carriageway's centre line instead of about 12 m). Without
// mesh bounds the disc of the native radius stays. Distances are measured from the footprint's edge (0 inside or when
// they meet), so a test is `distance < the other half width + clearance`.

struct PlanPoint final {
    float x{}, z{};
};

struct Footprint final {
    bool box{};                          // false: the disc of `radius` around `centre`
    PlanPoint centre;
    float radius{};
    std::array<PlanPoint, 4> corners{};  // convex, in order around the box
};

[[nodiscard]] Vec3 PlanVec(const PlanPoint& p) noexcept { return Vec3{p.x, 0.0f, p.z}; }

[[nodiscard]] bool InsideFootprintBox(const Footprint& f, const float x, const float z) noexcept {
    bool positive = false, negative = false;
    for (std::size_t k = 0; k < 4; ++k) {
        const PlanPoint& a = f.corners[k];
        const PlanPoint& b = f.corners[(k + 1) % 4];
        const float cross = (b.x - a.x) * (z - a.z) - (b.z - a.z) * (x - a.x);
        positive = positive || cross > 0.0f;
        negative = negative || cross < 0.0f;
    }
    return !(positive && negative);
}

[[nodiscard]] float FootprintPointDistance(const Footprint& f, const float x, const float z) noexcept {
    if (!f.box) return std::max(0.0f, std::hypot(x - f.centre.x, z - f.centre.z) - f.radius);
    if (InsideFootprintBox(f, x, z)) return 0.0f;
    float best = std::numeric_limits<float>::max();
    for (std::size_t k = 0; k < 4; ++k)
        best = std::min(best, ClosestOnSegment(x, z, PlanVec(f.corners[k]), PlanVec(f.corners[(k + 1) % 4])).distance);
    return best;
}

// Plan segments a-b and c-d cross at a point inside both (touching is left to the vertex distances).
[[nodiscard]] bool SegmentsCross(const Vec3& a, const Vec3& b, const Vec3& c, const Vec3& d) noexcept {
    const auto orient = [](const Vec3& p, const Vec3& q, const Vec3& r) noexcept {
        return (q.x - p.x) * (r.z - p.z) - (q.z - p.z) * (r.x - p.x);
    };
    const float d1 = orient(c, d, a), d2 = orient(c, d, b), d3 = orient(a, b, c), d4 = orient(a, b, d);
    return ((d1 > 0.0f && d2 < 0.0f) || (d1 < 0.0f && d2 > 0.0f)) && ((d3 > 0.0f && d4 < 0.0f) || (d3 < 0.0f && d4 > 0.0f));
}

[[nodiscard]] float FootprintSegmentDistance(const Footprint& f, const Vec3& a, const Vec3& b) noexcept {
    if (!f.box) return std::max(0.0f, ClosestOnSegment(f.centre.x, f.centre.z, a, b).distance - f.radius);
    if (InsideFootprintBox(f, a.x, a.z) || InsideFootprintBox(f, b.x, b.z)) return 0.0f;
    float best = std::numeric_limits<float>::max();
    for (std::size_t k = 0; k < 4; ++k) {
        const Vec3 c = PlanVec(f.corners[k]), d = PlanVec(f.corners[(k + 1) % 4]);
        if (SegmentsCross(a, b, c, d)) return 0.0f;
        best = std::min({best, ClosestOnSegment(c.x, c.z, a, b).distance, ClosestOnSegment(a.x, a.z, c, d).distance,
            ClosestOnSegment(b.x, b.z, c, d).distance});
    }
    return best;
}

[[nodiscard]] float FootprintBoxDistance(const Footprint& f, const BuildingObstacle& box) noexcept {
    if (!f.box) return std::max(0.0f, PointBoxDistance(f.centre.x, f.centre.z, box) - f.radius);
    float best = std::numeric_limits<float>::max();
    for (std::size_t k = 0; k < 4; ++k) {
        const Vec3 c = PlanVec(f.corners[k]), d = PlanVec(f.corners[(k + 1) % 4]);
        if (SegmentHitsBox(c, d, box)) return 0.0f;   // an edge enters the box (a corner inside it too)
        best = std::min(best, PointBoxDistance(c.x, c.z, box));
    }
    const float bx[4] = {box.minX, box.maxX, box.maxX, box.minX};
    const float bz[4] = {box.minZ, box.minZ, box.maxZ, box.maxZ};
    for (std::size_t k = 0; k < 4; ++k) best = std::min(best, FootprintPointDistance(f, bx[k], bz[k]));   // 0: the box lies inside
    return best;
}

[[nodiscard]] float FootprintPolylineDistance(const Footprint& f, const std::span<const Vec3> line) noexcept {
    if (line.size() == 1) return FootprintPointDistance(f, line[0].x, line[0].z);
    float best = std::numeric_limits<float>::max();
    for (std::size_t i = 0; i + 1 < line.size(); ++i) best = std::min(best, FootprintSegmentDistance(f, line[i], line[i + 1]));
    return best;
}

// ---------------------------------------------------------------- the station test (planner rule 3)

struct StationContext final {
    const StructureRequest* request{};
    const StructureInputs* inputs{};
    const ObstacleSnapshot* world{};
    const TerrainSource* terrain{};
    const Course* course{};
    PlannerConstants k{};
    float radius{};
    std::optional<MeshBounds> pier;   // the pillar mesh box (PierFootprint); nullopt: the disc of `radius`
    float clearance{};
    float supportDepth{};
    float deckHalfWidth{};
    bool zonesOnly{};          // Regenerate: no world probes (emission never probes the world)
};

// The pier's footprint at `at`, facing `tangent` (the record's direction): local +z along the course, local +x across it
// on the native lateral side (dz, -dx).
[[nodiscard]] Footprint PierFootprint(const StationContext& ctx, const Vec3& at, const Vec3& tangent) noexcept {
    Footprint f;
    f.centre = {at.x, at.z};
    f.radius = ctx.radius;
    const float length = std::hypot(tangent.x, tangent.z);
    if (!ctx.pier || !(length > 1e-6f)) return f;
    const float tx = tangent.x / length, tz = tangent.z / length;
    const float nx = tz, nz = -tx;
    const MeshBounds& b = *ctx.pier;
    const float xs[4] = {b.minimum.x, b.maximum.x, b.maximum.x, b.minimum.x};
    const float zs[4] = {b.minimum.z, b.minimum.z, b.maximum.z, b.maximum.z};
    for (std::size_t k = 0; k < 4; ++k)
        f.corners[k] = {at.x + nx * xs[k] + tx * zs[k], at.z + nz * xs[k] + tz * zs[k]};
    f.box = true;
    return f;
}

struct Blocked final {
    bool blocked{};
    std::uint64_t obstacle{};
};

[[nodiscard]] bool InZone(const StructureRequest& r, const float s) noexcept {
    for (const StationZone& z : r.zones) {
        const float lo = std::min(z.fromMeters, z.toMeters), hi = std::max(z.fromMeters, z.toMeters);
        if (s >= lo - Epsilon && s <= hi + Epsilon) return true;
    }
    return false;
}

// StationZone::carried: the host carries this stretch, so no station of this piece belongs there.
[[nodiscard]] bool InCarriedZone(const StructureRequest& r, const float s) noexcept {
    for (const StationZone& z : r.zones) {
        if (!z.carried) continue;
        const float lo = std::min(z.fromMeters, z.toMeters), hi = std::max(z.fromMeters, z.toMeters);
        if (s >= lo - Epsilon && s <= hi + Epsilon) return true;
    }
    return false;
}

[[nodiscard]] bool InSweptArea(const StationContext& ctx, const Footprint& pier) noexcept {
    for (const SwitchNode& node : ctx.request->switches) {
        const auto& line = node.divergingSamples;
        for (std::size_t i = 0; i + 1 < line.size(); ++i) {
            const float segment = PlanDistance(line[i], line[i + 1]);
            const int steps = std::max(1, static_cast<int>(std::ceil(segment / SweptSampleStepMeters)));
            for (int k = 0; k <= steps; ++k) {
                const Vec3 q = line[i] + (line[i + 1] - line[i]) * (static_cast<float>(k) / static_cast<float>(steps));
                // Only the part that has left the host deck is swept area; the
                // part over the host deck is the host's own support.
                if (DistanceToPolyline(q.x, q.z, ctx.course->samples) <= ctx.deckHalfWidth) continue;
                if (FootprintPointDistance(pier, q.x, q.z) < node.divergingHalfWidthMeters) return true;
            }
        }
    }
    return false;
}

[[nodiscard]] Blocked TestStation(const StationContext& ctx, const float station) noexcept {
    if (InZone(*ctx.request, station)) return {true, 0};
    if (ctx.zonesOnly) return {};
    const auto point = ctx.course->At(station);
    if (!point) return {true, 0};
    const Vec3 p = point->position;
    const float foot = std::max(ctx.terrain->TerrainHeight(p.x, p.z), ctx.k.pillarFootFloorMeters);
    const float top = p.y - ctx.supportDepth;
    const Footprint pier = PierFootprint(ctx, p, point->tangent);
    if (InSweptArea(ctx, pier)) return {true, 0};
    // Corridors: smallest id among the blockers, so the answer is order-free.
    std::optional<std::uint64_t> hit;
    for (const CorridorObstacle& o : ctx.world->corridors) {
        if (hit && o.id >= *hit) continue;
        const float reach = o.halfWidthMeters + ctx.clearance;
        for (std::size_t i = 0; i + 1 < o.samples.size(); ++i) {
            if (FootprintSegmentDistance(pier, o.samples[i], o.samples[i + 1]) >= reach) continue;
            const Closest c = ClosestOnSegment(p.x, p.z, o.samples[i], o.samples[i + 1]);
            const float y = o.samples[i].y + (o.samples[i + 1].y - o.samples[i].y) * c.t;
            if (y <= top + HeightToleranceMeters && y + o.heightAboveMeters >= foot - HeightToleranceMeters) {
                hit = o.id;
                break;
            }
        }
    }
    for (const BuildingObstacle& b : ctx.world->buildings) {
        if (hit && b.building >= *hit) continue;
        if (FootprintBoxDistance(pier, b) >= ctx.clearance) continue;
        if (b.baseY <= top + HeightToleranceMeters && b.topY >= foot - HeightToleranceMeters) hit = b.building;
    }
    if (hit) return {true, *hit};
    return {};
}

// ---------------------------------------------------------------- end heights (DM-30, DM-33)

// `chord`: the family's deck is the chord between its end heights (HasChordDeck).
[[nodiscard]] bool FreeElevated(const bool chord, const PlannerConstants& k, const EndAttachment& end, const float y,
    const Vec3& position, const TerrainSource& terrain) noexcept {
    if (!chord || end.kind != EndKind::Free) return false;
    if (y - end.groundSurfaceY > k.freeElevatedMeters) return true;
    return terrain.TerrainHeight(position.x, position.z) < k.waterLevelMeters;
}

[[nodiscard]] float EndStation(const std::size_t end, const float length) noexcept { return end == 0 ? 0.0f : length; }

}  // namespace

// ---------------------------------------------------------------- public

std::optional<PlannerConstants> LoadPlannerConstants() noexcept {
    constexpr const char* Site = "structure_plan";
    PlannerConstants k;
    const auto water = constants::RequireFloat(constants::Key::WATER_LEVEL, Site);
    const auto elevated = constants::RequireFloat(constants::Key::STRUCTURE_FREE_ELEVATED_HEIGHT, Site);
    const auto floor = constants::RequireFloat(constants::Key::PILLAR_FOOT_FLOOR, Site);
    const auto stack = constants::RequireInt(constants::Key::PILLAR_STACK_LIMIT, Site);
    const auto step = constants::RequireFloat(constants::Key::PILLAR_MOVE_STEP, Site);
    const auto window = constants::RequireFloat(constants::Key::PILLAR_MOVE_WINDOW_FACTOR, Site);
    const auto separation = constants::RequireFloat(constants::Key::PILLAR_MIN_SEPARATION, Site);
    const auto stretch = constants::RequireFloat(constants::Key::BRIDGE_CURVED_SECTION_STRETCH, Site);
    const auto countdown = constants::RequireInt(constants::Key::BRIDGE_CURVED_PENULTIMATE_PILLAR_COUNTDOWN, Site);
    if (!water || !elevated || !floor || !stack || !step || !window || !separation || !stretch || !countdown)
        return std::nullopt;
    // A step or a stack limit that cannot move or hold anything would loop or plan nothing.
    if (!(*step > 0.0f)) {
        constants::Report(constants::Key::PILLAR_MOVE_STEP, "not_positive", Site);
        return std::nullopt;
    }
    if (*stack < 1) {
        constants::Report(constants::Key::PILLAR_STACK_LIMIT, "not_positive", Site);
        return std::nullopt;
    }
    k.waterLevelMeters = *water;
    k.freeElevatedMeters = *elevated;
    k.pillarFootFloorMeters = *floor;
    k.maximumStackPieces = static_cast<std::uint32_t>(*stack);
    k.moveStepMeters = *step;
    k.moveWindowFactor = *window;
    k.minimumStationSeparationMeters = *separation;
    k.curvedSectionStretch = *stretch;
    k.penultimatePillarCountdown = *countdown;
    return k;
}

std::optional<bool> HasChordDeck(const std::int32_t manager) noexcept {
    using constants::Key;
    std::optional<Key> key;
    switch (manager) {
    case 0: key = Key::ROAD_BRIDGE_CHORD_DECK; break;
    case 1: key = Key::RAIL_BRIDGE_CHORD_DECK; break;
    case 4: key = Key::FOOTPATH_BRIDGE_CHORD_DECK; break;
    case 6: key = Key::CONVEYOR_CHORD_DECK; break;
    case 7: key = Key::INDUSTRIAL_PIPE_CHORD_DECK; break;
    case 0xE: key = Key::HEATING_CHORD_DECK; break;
    case 0x10: key = Key::WATER_CHORD_DECK; break;
    default: return false;   // terrain-following families: no chord deck, no key
    }
    const auto value = constants::RequireSwitch(*key, "structure_plan");
    if (!value) return std::nullopt;
    return *value;
}

std::vector<float> StructurePlan::Stations() const {
    std::vector<float> out;
    out.reserve(pillars.size());
    for (const PillarPlan& p : pillars) out.push_back(p.stationMeters);
    return out;
}

DeckProfile ResolveDeckProfile(const StructureRequest& request, const TerrainSource& terrain) {
    DeckProfile out;
    out.samples = request.course.samples;
    if (!request.inputs) {
        out.refusal = MakeRefusal(ReasonDefinitionMissing, TextDefinitionMissing, -1, 5, 0, -1.0f);
        return out;
    }
    const auto& s = request.course.samples;
    if (s.size() < 2 || !std::all_of(s.begin(), s.end(), [](const Vec3& v) { return Finite(v); })) {
        out.refusal = Internal();
        return out;
    }
    const std::vector<float> stations = CumulativeStations(s);
    const float length = stations.back();
    if (!(length > Epsilon)) {
        out.refusal = Internal();
        return out;
    }
    const StructureInputs& in = *request.inputs;
    const auto chordDeck = HasChordDeck(request.manager);
    const auto k = LoadPlannerConstants();
    if (!chordDeck || !k) {
        out.refusal = MissingConstant();
        return out;
    }
    const bool chord = *chordDeck;
    const float offset = request.familyHeightOffsetMeters;
    const float minHeight = Finite(in.minHeight) ? std::max(0.0f, in.minHeight) : 0.0f;
    const float maxHeight = std::max(minHeight, Finite(in.maximumEndHeightMeters) ? in.maximumEndHeightMeters
                                                                                  : DefaultMaximumEndHeightMeters);

    std::array<float, 2> y{s.front().y, s.back().y};
    // Chord anchors (sample indices): Place mode lays the chord between samples `first` and `last`.
    std::size_t first = 0, last = s.size() - 1;
    std::array<float, 2> landing{};   // applied level landings (EndAttachment::levelLandingMeters), plan metres per end
    if (chord && request.mode == PlanMode::Place) {
        // Managed rule 14 first, for both ends, so 0x45A is the one reason shown.
        for (std::size_t e = 0; e < 2; ++e) {
            const EndAttachment& end = request.ends[e];
            if (end.kind == EndKind::BuildingConnector && end.connectorOccupied) {
                out.refusal = MakeRefusal(ReasonConnectorOccupied, TextUnsupported, 3, 14, 0, EndStation(e, length));
                return out;
            }
        }
        for (std::size_t e = 0; e < 2; ++e) {
            const EndAttachment& end = request.ends[e];
            switch (end.kind) {
            case EndKind::Free: {
                const float requested = end.requestedHeightMeters.value_or(minHeight);
                const float h = std::clamp(Finite(requested) ? requested : minHeight, minHeight, maxHeight);
                y[e] = end.groundSurfaceY + h + offset;
                break;
            }
            case EndKind::NetworkPiece:
            case EndKind::StructureContinuation:
                y[e] = end.attachedY;
                break;
            case EndKind::BuildingConnector:
                y[e] = end.attachedY + offset;  // connector +0x0C plus +0x24; never clamped
                break;
            }
        }
        // A zone touching an end (from == 0 or to == L: a ramp's merge part that LevelMergeParts
        // levelled onto the host deck, managed rule 1, planner rule 8) keeps its input Y, its end
        // included; the chord runs from the zone's inner boundary sample (P8B_CONTRACT.md §2 item 1).
        for (const StationZone& zone : request.zones) {
            const float lo = std::min(zone.fromMeters, zone.toMeters), hi = std::max(zone.fromMeters, zone.toMeters);
            if (!Finite(lo) || !Finite(hi)) continue;
            if (lo <= ZoneEndToleranceMeters) {
                std::size_t i = 0;
                while (i + 1 < s.size() && stations[i + 1] <= hi + Epsilon) ++i;
                first = std::max(first, i);
            }
            if (hi >= length - ZoneEndToleranceMeters) {
                std::size_t i = s.size() - 1;
                while (i > 0 && stations[i - 1] >= lo - Epsilon) --i;
                last = std::min(last, i);
            }
        }
        if (first > 0 || first >= last) y[0] = s.front().y;
        if (last + 1 < s.size() || first >= last) y[1] = s.back().y;
        // Level landings (user 2026-11-13: the junction on a bridge must be flat, the bridge comes in level across it,
        // then slopes): an end that no zone touches and that asks for a landing holds its resolved height over the
        // first levelLandingMeters of plan arc; the chord starts at that boundary. The landings shrink (down to 0, never
        // a refusal) until the remaining chord is within the grade limit, or, with no limit known, at least half the span
        // when the two heights differ; they also never overlap.
        if (first < last) {
            const float spanLength = stations[last] - stations[first];
            const std::array<bool, 2> open{first == 0, last + 1 == s.size()};
            for (std::size_t e = 0; e < 2; ++e) {
                const float asked = request.ends[e].levelLandingMeters;
                if (open[e] && Finite(asked) && asked > 0.0f) out.landingRequestedMeters[e] = landing[e] = asked;
            }
            const float sum = landing[0] + landing[1];
            if (sum > 0.0f) {
                const float rise = std::fabs((last + 1 < s.size() ? s[last].y : y[1]) - (first > 0 ? s[first].y : y[0]));
                const float limit = Finite(in.maximumGradePercent) && in.maximumGradePercent > 0.0f
                    ? in.maximumGradePercent / 100.0f : 0.0f;
                float remain = 0.0f;
                if (rise > HeightToleranceMeters) remain = limit > 0.0f ? rise / limit : spanLength * 0.5f;
                const float cap = std::max(0.0f, spanLength - remain);
                const float factor = sum > cap ? cap / sum : 1.0f;
                for (float& l : landing) l *= factor;
            }
            out.landingMeters = landing;
        }
    }
    for (std::size_t e = 0; e < 2; ++e) {
        const EndAttachment& end = request.ends[e];
        ResolvedEnd& r = out.ends[e];
        r.kind = end.kind;
        r.y = y[e];
        r.heightMeters = y[e] - end.groundSurfaceY - offset;
        r.exempt = chord && end.kind == EndKind::BuildingConnector;
        r.runEnd = end.kind != EndKind::StructureContinuation;
        r.freeElevated = FreeElevated(chord, *k, end, y[e], e == 0 ? s.front() : s.back(), terrain);
    }
    // Managed rule 13: placements and conversions; loaded or regenerated
    // bridges are not re-validated. A free end is clamped on placement and
    // refused on conversion (the course is kept).
    if (chord && minHeight > 0.0f && (request.mode == PlanMode::Place || request.mode == PlanMode::Convert)) {
        for (std::size_t e = 0; e < 2; ++e) {
            const ResolvedEnd& r = out.ends[e];
            if (r.exempt) continue;
            if (request.mode == PlanMode::Place && r.kind == EndKind::Free) continue;
            if (r.heightMeters < minHeight - HeightToleranceMeters) {
                out.refusal = MakeRefusal(ReasonBridgeMinHeight, TextBridgeMinHeight, 3, 13, 0, EndStation(e, length));
                return out;
            }
        }
    }
    if (chord && request.mode == PlanMode::Place && first < last) {
        const float ya = first > 0 ? s[first].y : y[0];
        const float yb = last + 1 < s.size() ? s[last].y : y[1];
        const float from = stations[first];
        const float span = stations[last] - from;
        if (span > Epsilon) {
            // The chord runs between the landings' inner boundaries; a sample inside a landing keeps that end's height.
            const float startAt = from + landing[0], endAt = stations[last] - landing[1];
            const float run = endAt - startAt;
            for (std::size_t i = first; i <= last; ++i) {
                const float at = stations[i];
                if (landing[0] > 0.0f && at <= startAt) out.samples[i].y = ya;
                else if (landing[1] > 0.0f && at >= endAt) out.samples[i].y = yb;
                else if (landing[0] > 0.0f || landing[1] > 0.0f)
                    out.samples[i].y = run > Epsilon ? ya + (yb - ya) * std::clamp((at - startAt) / run, 0.0f, 1.0f) : ya;
                else out.samples[i].y = ya + (yb - ya) * ((at - from) / span);
            }
        }
    }
    return out;
}

std::pair<std::vector<float>, std::vector<float>> SplitStations(const std::span<const float> stations,
    const float splitStation) {
    std::pair<std::vector<float>, std::vector<float>> out;
    for (const float s : stations) {
        if (!Finite(s)) continue;
        if (s <= splitStation) out.first.push_back(s);
        else out.second.push_back(s - splitStation);
    }
    std::sort(out.first.begin(), out.first.end());
    std::sort(out.second.begin(), out.second.end());
    return out;
}

Structure ToStructureDecision(const StructurePlan& plan) {
    Structure s;
    s.kind = StructureKind::Bridge;
    s.planRule = plan.planRule;
    s.pillarStations = plan.Stations();
    return s;
}

std::uint64_t PlanFingerprint(const StructurePlan& plan) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'S');
    h = id_hash::Mix(h, plan.valid ? 1u : 0u);
    h = id_hash::Mix(h, plan.refusal ? plan.refusal->textId : 0u);
    h = id_hash::Mix(h, plan.planRule);
    for (const ResolvedEnd& e : plan.ends) {
        h = id_hash::Mix(h, static_cast<std::uint64_t>(QuantizeCentimetres(e.y)));
        h = id_hash::Mix(h, (e.endPillar ? 1u : 0u) | (e.exempt ? 2u : 0u) | (e.freeElevated ? 4u : 0u));
    }
    for (const PillarPlan& p : plan.pillars) {
        h = id_hash::Mix(h, static_cast<std::uint64_t>(QuantizeCentimetres(p.stationMeters)));
        h = id_hash::Mix(h, static_cast<std::uint64_t>(p.role));
        h = id_hash::Mix(h, p.pieceCount);
        h = id_hash::Mix(h, static_cast<std::uint64_t>(QuantizeCentimetres(p.footY)));
    }
    for (const DeckSpan& d : plan.spans) {
        h = id_hash::Mix(h, static_cast<std::uint64_t>(QuantizeCentimetres(d.fromMeters)));
        h = id_hash::Mix(h, static_cast<std::uint64_t>(QuantizeCentimetres(d.toMeters)));
        h = id_hash::Mix(h, static_cast<std::uint64_t>(d.role));
    }
    for (const RecordRef& r : plan.records)
        h = id_hash::Mix(h, (static_cast<std::uint64_t>(r.tag) << 56) | (static_cast<std::uint64_t>(r.kind) << 48) |
            (static_cast<std::uint64_t>(r.index) << 16) | r.piece);
    return id_hash::Finish(h);
}

namespace {

// ---------------------------------------------------------------- candidates (planner rule 1)

struct Candidate final {
    float station{};
    bool shifted{};
};

// Native curved countdown (R31, 140562DF8, 140552090.c:8731-8873) over the N samples, both end
// points included: sections i = -1..N-1 (-1 and N-1 have no length); the pillar test runs at
// the start sample of section i (i = -1: end point A, station 0): c < 1, or the penultimate
// section (i == N-2, c < BRIDGE_CURVED_PENULTIMATE_PILLAR_COUNTDOWN) for managers other than 0, never for managers 2
// and 0xF (:8812-8815); a pillar resets the countdown (:8861-8868).
[[nodiscard]] std::vector<Candidate> CadenceCandidates(const std::int32_t manager, const SampleCadence& cadence,
    const Course& course, const PlannerConstants& k) {
    std::vector<Candidate> out;
    const int count = static_cast<int>(course.samples.size());
    int c = static_cast<int>(cadence.initialCountdown);
    for (int i = -1; i <= count - 1; ++i) {
        const bool penultimate = c < k.penultimatePillarCountdown && i == count - 2 && manager != 0;
        if (manager != 2 && manager != 0xF && (c < 1 || penultimate)) {
            out.push_back({i < 0 ? 0.0f : course.stations[static_cast<std::size_t>(i)], false});
            c = static_cast<int>(cadence.resetCountdown);
        }
        --c;
    }
    return out;
}

// Planner rule 1, straight forms and $PILLAR_DISTANCE: remainder/2 + k * spacing of 3D arc,
// k = 0..n, as 1405622F0's joints r/2 + k*L along the 3D chord (140552090.c:8908-8911; the
// pillar test i < n at :9020 runs for i = -1..n-1, R67 §3 item 5).
[[nodiscard]] std::vector<Candidate> SpacedCandidates(const Course& course, const float spacing,
    const StructureRequest& r) {
    std::vector<Candidate> out;
    const float length = course.length;
    // A continued end keeps the neighbour's spacing (§3.3.6 Continue row), in plan metres like
    // the stored stations it continues.
    for (std::size_t e = 0; e < 2; ++e) {
        const EndAttachment& end = r.ends[e];
        if (end.kind != EndKind::StructureContinuation || !end.neighbourStationBackMeters) continue;
        const float back = std::max(0.0f, *end.neighbourStationBackMeters);
        for (int k = 1;; ++k) {
            const float d = static_cast<float>(k) * spacing - back;
            if (d >= length - Epsilon) break;
            if (d <= Epsilon) continue;
            out.push_back({e == 0 ? d : length - d, false});
        }
        std::sort(out.begin(), out.end(), [](const Candidate& a, const Candidate& b) { return a.station < b.station; });
        return out;
    }
    const float total = course.arcLength;
    const int n = static_cast<int>(std::floor(total / spacing + Epsilon));
    const float remainder = std::max(0.0f, total - static_cast<float>(n) * spacing);
    for (int k = 0; k <= n; ++k)
        out.push_back({course.StationAtArc(remainder * 0.5f + static_cast<float>(k) * spacing), false});
    return out;
}

// Planner rule 2: shift into [lo, hi]; drop when the window is empty or a
// shifted candidate lands on another.
[[nodiscard]] std::vector<Candidate> ApplyEndClearance(std::vector<Candidate> in, const float lo, const float hi,
    const float minimumSeparation) {
    std::vector<Candidate> out;
    if (lo > hi + Epsilon) return out;
    for (Candidate c : in) {
        if (c.station < lo) { c.station = lo; c.shifted = true; }
        if (c.station > hi) { c.station = hi; c.shifted = true; }
        out.push_back(c);
    }
    std::stable_sort(out.begin(), out.end(), [](const Candidate& a, const Candidate& b) { return a.station < b.station; });
    std::vector<Candidate> kept;
    for (const Candidate& c : out) {
        if (!kept.empty() && c.station - kept.back().station < minimumSeparation) {
            if (kept.back().shifted && !c.shifted) kept.back() = c;
            continue;
        }
        kept.push_back(c);
    }
    return kept;
}

[[nodiscard]] bool NearAccepted(const std::vector<PillarPlan>& accepted, const float s,
    const float minimumSeparation) noexcept {
    for (const PillarPlan& p : accepted)
        if (std::fabs(p.stationMeters - s) < minimumSeparation) return true;
    return false;
}

// ---------------------------------------------------------------- stacks (planner rules 5, 6)

[[nodiscard]] std::optional<PillarPlan> MakePillar(const StationContext& ctx, const float station, const PillarRole role,
    const float movedBy) {
    const auto point = ctx.course->At(station);
    if (!point) return std::nullopt;
    PillarPlan p;
    p.stationMeters = station;
    p.role = role;
    p.deckPoint = point->position;
    p.tangent = point->tangent;
    p.footY = std::max(ctx.terrain->TerrainHeight(p.deckPoint.x, p.deckPoint.z), ctx.k.pillarFootFloorMeters);
    p.topY = p.deckPoint.y - ctx.supportDepth;
    p.pieceHeightMeters = PillarStep(*ctx.inputs);
    p.movedByMeters = movedBy;
    const float height = p.topY - p.footY;
    if (!(height > 0.0f)) {
        p.pieceCount = 0;
        return p;
    }
    if (ctx.inputs->stretchedPillars) {
        // Segment +0x130 (:9063-9108): one piece, unscaled while the stack height fits the
        // piece, else stretched in Y by h / pieceH + 3 (pieceH the full Y extent).
        const float full = PillarFullHeight(*ctx.inputs);
        p.pieceCount = 1;
        p.stretched = true;
        p.stretchScale = full > 0.0f && height > full ? height / full + StretchedPillarExtraScale : 1.0f;
        return p;
    }
    if (p.pieceHeightMeters <= 0.0f) {
        // Unknown bounds: one piece the generator sizes.
        p.pieceCount = 1;
        p.stretched = true;
        p.stretchScale = 1.0f;
        return p;
    }
    const double needed = std::ceil(static_cast<double>(height) / static_cast<double>(p.pieceHeightMeters) - 1e-6);
    p.pieceCount = static_cast<std::uint32_t>(std::clamp(needed, 1.0, static_cast<double>(ctx.k.maximumStackPieces)));
    p.reachesFoot = needed <= static_cast<double>(ctx.k.maximumStackPieces);
    return p;
}

// ---------------------------------------------------------------- spans and record order

// Straight forms (1405622F0, 140552090.c:8893-9155) along the 3D arc: n = floor(len / L) pieces of
// the joint spacing L, the remainder split into end pieces at the run ends. Curved forms
// (140562DF8): one section per sample gap. scaleAlong = 3D piece length / Z extent of the placed mesh
// (sections: the secondary, x BRIDGE_CURVED_SECTION_STRETCH, :8804; End spans: the secondary, :9115-9139,
// 1 without its bounds).
[[nodiscard]] std::vector<DeckSpan> PlanSpans(const StructureInputs& in, const Course& course,
    const std::array<ResolvedEnd, 2>& ends, const float curvedStretch) {
    std::vector<DeckSpan> spans;
    const float length = course.length;
    if (in.curvedAlignment) {
        const std::optional<float> section = SectionLength(in);
        for (std::size_t i = 0; i + 1 < course.stations.size(); ++i) {
            const float a = course.stations[i], b = course.stations[i + 1];
            if (b - a <= Epsilon) continue;
            const float gap = course.arcs[i + 1] - course.arcs[i];
            spans.push_back({a, b, DeckRole::Section, section ? curvedStretch * gap / *section : 1.0f});
        }
        return spans;
    }
    const std::optional<float> mesh = MeshLength(in);
    const std::optional<float> spacing = StraightSpan(in);
    if (!spacing) {
        spans.push_back({0.0f, length, DeckRole::Primary, 1.0f});
        return spans;
    }
    const float span = *spacing;
    const float unit = mesh ? *mesh : span;
    const float total = course.arcLength;
    const int endCount = in.hasEndPiece ? (ends[0].runEnd ? 1 : 0) + (ends[1].runEnd ? 1 : 0) : 0;
    if (endCount == 0) {
        const int m = std::max(1, static_cast<int>(std::lround(total / span)));
        const float piece = total / static_cast<float>(m);
        float from = 0.0f;
        for (int k = 0; k < m; ++k) {
            const float to = k + 1 == m ? length : course.StationAtArc(piece * static_cast<float>(k + 1));
            spans.push_back({from, to, DeckRole::Primary, piece / unit});
            from = to;
        }
        return spans;
    }
    const int n = static_cast<int>(std::floor(total / span + Epsilon));
    const float remainder = std::max(0.0f, total - static_cast<float>(n) * span);
    const float endPiece = remainder / static_cast<float>(endCount);
    const bool ends0 = ends[0].runEnd && endPiece > 0.01f;
    const bool ends1 = ends[1].runEnd && endPiece > 0.01f;
    const auto endScale = [&in](const float piece) {
        if (!in.secondaryBounds) return 1.0f;
        const float z = in.secondaryBounds->maximum.z - in.secondaryBounds->minimum.z;
        return Finite(z) && z > 0.1f ? piece / z : 1.0f;
    };
    // Without a usable end piece the remainder goes to the primaries.
    const float primary = (ends0 || ends1 || n == 0) ? span : total / static_cast<float>(n);
    float arc = 0.0f;
    float from = 0.0f;
    if (ends0) {
        arc = endPiece;
        from = course.StationAtArc(arc);
        spans.push_back({0.0f, from, DeckRole::End, endScale(endPiece)});
    }
    for (int k = 0; k < n; ++k) {
        const bool last = k + 1 == n && !ends1;
        const float to = last ? length : course.StationAtArc(arc + primary);
        spans.push_back({from, to, DeckRole::Primary, (last ? std::max(0.0f, total - arc) : primary) / unit});
        arc += primary;
        from = to;
    }
    if (ends1) spans.push_back({from, length, DeckRole::End, endScale(endPiece)});
    if (spans.empty()) spans.push_back({0.0f, length, DeckRole::End, endScale(total)});
    return spans;
}

// §3.5.7 Order: ascending station; a stack goes before (straight) or after
// (curved) the deck piece whose interval holds its station. Straight follows
// native: the stack precedes the piece that ends at its joint.
[[nodiscard]] std::vector<RecordRef> OrderRecords(const std::vector<DeckSpan>& spans,
    const std::vector<PillarPlan>& pillars, const bool curved) {
    std::vector<RecordRef> records;
    if (spans.empty()) return records;
    std::vector<std::vector<std::uint32_t>> owned(spans.size());
    for (std::uint32_t i = 0; i < pillars.size(); ++i) {
        const float s = pillars[i].stationMeters;
        std::size_t j = spans.size() - 1;
        if (curved) {
            for (std::size_t k = spans.size(); k-- > 0;)
                if (s >= spans[k].fromMeters - Epsilon) { j = k; break; }
        } else {
            for (std::size_t k = 0; k < spans.size(); ++k)
                if (s <= spans[k].toMeters + Epsilon) { j = k; break; }
        }
        owned[j].push_back(i);
    }
    const auto emitPillar = [&](const std::uint32_t i) {
        for (std::uint32_t piece = 0; piece < pillars[i].pieceCount; ++piece)
            records.push_back({1, RecordKind::PillarPiece, i, piece});
    };
    for (std::uint32_t j = 0; j < spans.size(); ++j) {
        const RecordKind kind = spans[j].role == DeckRole::End ? RecordKind::DeckEnd
            : spans[j].role == DeckRole::Section ? RecordKind::DeckSection : RecordKind::DeckPrimary;
        if (!curved) for (const std::uint32_t i : owned[j]) emitPillar(i);
        records.push_back({0, kind, j, 0});
        if (curved) for (const std::uint32_t i : owned[j]) emitPillar(i);
    }
    return records;
}

// ---------------------------------------------------------------- managed rule 11 (DM-31)

struct BuildingVerdict final {
    std::optional<Refusal> refusal;
    std::uint32_t crossed{};
};

[[nodiscard]] BuildingVerdict CheckBuildings(const StructureRequest& r, const StructureInputs& in, const Course& course,
    const ObstacleSnapshot& world, const float halfWidth) {
    BuildingVerdict out;
    std::set<std::uint64_t> bound;
    for (const EndAttachment& e : r.ends)
        if (e.kind == EndKind::BuildingConnector) bound.insert(e.building);
    const float underside = DeckUndersideOffset(in);
    const float margin = PlacementClearance(in);
    std::set<std::uint64_t> crossed;
    std::optional<std::pair<float, std::uint64_t>> worst;  // (station, building) of the first failure
    std::optional<Refusal> failure;
    for (const BuildingObstacle& b : world.buildings) {
        if (bound.contains(b.building)) continue;
        for (std::size_t i = 0; i + 1 < course.samples.size(); ++i) {
            const Vec3& a = course.samples[i];
            const Vec3& c = course.samples[i + 1];
            if (SegmentBoxDistance(a, c, b) >= halfWidth) continue;
            crossed.insert(b.building);
            // Lowest deck underside over the stretch inside the footprint.
            const float segment = PlanDistance(a, c);
            const int steps = std::max(1, static_cast<int>(std::ceil(segment / BuildingSampleStepMeters)));
            std::optional<std::pair<float, float>> low;  // (y, station)
            for (int k = 0; k <= steps; ++k) {
                const float t = static_cast<float>(k) / static_cast<float>(steps);
                const Vec3 q = a + (c - a) * t;
                if (PointBoxDistance(q.x, q.z, b) >= halfWidth) continue;
                if (!low || q.y < low->first) low = std::pair{q.y, course.stations[i] + segment * t};
            }
            if (!low) low = std::pair{std::min(a.y, c.y), course.stations[i]};
            const bool clears = in.overBuildingsAllowed && low->first + underside >= b.topY + margin;
            if (clears) continue;
            const std::pair key{low->second, b.building};
            if (!worst || key < *worst) {
                worst = key;
                failure = in.overBuildingsAllowed
                    ? MakeRefusal(ReasonBuildingClearance, TextBuildingInWay, 6, 11, 0, key.first, b.building)
                    : MakeRefusal(ReasonBuildingFootprint, TextBuildingInWay, 6, 11, 0, key.first, b.building);
            }
            break;
        }
    }
    out.refusal = failure;
    out.crossed = static_cast<std::uint32_t>(crossed.size());
    return out;
}

[[nodiscard]] std::optional<float> SearchFree(const StationContext& ctx, const float candidate, const float window,
    const float lo, const float hi, const std::vector<PillarPlan>& accepted) {
    const auto free = [&](const float s) {
        return s >= lo - Epsilon && s <= hi + Epsilon && !NearAccepted(accepted, s, ctx.k.minimumStationSeparationMeters) &&
            !TestStation(ctx, s).blocked;
    };
    if (free(candidate)) return candidate;
    const int steps = static_cast<int>(std::floor(window / ctx.k.moveStepMeters + Epsilon));
    for (int d = 1; d <= steps; ++d) {
        const float step = static_cast<float>(d) * ctx.k.moveStepMeters;
        if (free(candidate + step)) return candidate + step;   // native retried + first
        if (free(candidate - step)) return candidate - step;
    }
    return std::nullopt;
}

[[nodiscard]] StructurePlan Fail(StructurePlan plan, const Refusal& refusal) {
    plan.valid = false;
    plan.refusal = refusal;
    plan.pillars.clear();
    plan.spans.clear();
    plan.records.clear();
    plan.fingerprint = PlanFingerprint(plan);
    return plan;
}

// ---------------------------------------------------------------- planning stages
//
// PlanStructure = Prepare + a station search (replan: end pillars, switch supports, candidates,
// rules 3/4; stored: the stored stations) + Finish (the build from stations: spans, record order,
// rule 7, fingerprint). PlanParallelStructures reuses the same stages with a row search of its own.

// One request's prepared state. Not movable: ctx points into it.
struct Work final {
    Work() = default;
    Work(const Work&) = delete;
    Work& operator=(const Work&) = delete;

    StructurePlan plan;
    Course course;
    StationContext ctx;
    bool replan{};
    float window{};          // planner rule 4 window, copy metres
    float baseClearance{};
    std::array<float, 2> clearance{};

    [[nodiscard]] float Lo() const noexcept { return clearance[0]; }
    [[nodiscard]] float Hi() const noexcept { return course.length - clearance[1]; }
};

// Deck profile, course, context, managed rule 11 (edits only) and the planner rule 2 clearances.
// A returned refusal is for the caller to Fail with (plan.ends and deckSamples are already set).
[[nodiscard]] std::optional<Refusal> Prepare(const StructureRequest& request, const ObstacleSnapshot& world,
    const TerrainSource& terrain, Work& w) {
    StructurePlan& plan = w.plan;
    plan.key = request.key;
    DeckProfile profile = ResolveDeckProfile(request, terrain);
    plan.deckSamples = profile.samples;
    plan.ends = profile.ends;
    if (profile.refusal) return profile.refusal;
    const StructureInputs& in = *request.inputs;
    w.course = MakeCourse(std::move(profile.samples));
    const float length = w.course.length;
    w.replan = request.mode == PlanMode::Place || request.mode == PlanMode::Convert;
    plan.planRule = w.replan ? CurrentPlanRule : request.storedPlanRule;

    StationContext& ctx = w.ctx;
    ctx.request = &request;
    ctx.inputs = &in;
    ctx.world = &world;
    ctx.terrain = &terrain;
    ctx.course = &w.course;
    const auto k = LoadPlannerConstants();
    if (!k) return MissingConstant();
    ctx.k = *k;
    ctx.radius = PillarRadius(request.manager, in);
    if (in.pillarBounds && Finite(in.pillarBounds->minimum.x) && Finite(in.pillarBounds->maximum.x) &&
        Finite(in.pillarBounds->minimum.z) && Finite(in.pillarBounds->maximum.z) &&
        in.pillarBounds->maximum.x > in.pillarBounds->minimum.x && in.pillarBounds->maximum.z > in.pillarBounds->minimum.z)
        ctx.pier = *in.pillarBounds;
    ctx.clearance = PlacementClearance(in);
    ctx.supportDepth = SupportDepth(in);
    ctx.deckHalfWidth = DeckHalfWidth(request);

    // Managed rule 11 (DM-31): edits only; regeneration never probes.
    if (w.replan) {
        const BuildingVerdict verdict = CheckBuildings(request, in, w.course, world, ctx.deckHalfWidth);
        if (verdict.refusal) return verdict.refusal;
        plan.overBuildings = verdict.crossed;
    }

    // Pillar distance for the planner rule 4 window.
    float distance = 0.0f;
    if (const auto d = PillarDistance(in)) distance = *d;
    else if (UsesCadence(in))
        distance = static_cast<float>(in.pillarSampleCadence->resetCountdown) *
            (length / static_cast<float>(w.course.samples.size() - 1));
    else if (const auto s = StraightSpan(in)) distance = *s;
    // Explicit stations: no cadence distance, so the rule 4 window scales with the piece.
    if (!request.regularStations.empty() && !(distance > 0.0f)) distance = length;
    w.window = distance * ctx.k.moveWindowFactor;

    w.baseClearance = BaseEndClearance(in, length);
    for (std::size_t e = 0; e < 2; ++e) {
        const ResolvedEnd& end = plan.ends[e];
        // Planner rule 2 since DM-29: only ends that rest on the ground or connect.
        w.clearance[e] = end.runEnd && !end.freeElevated ? w.baseClearance : 0.0f;
        plan.ends[e].clearanceMeters = w.clearance[e];
    }
    return std::nullopt;
}

// Planner rule 11: fixed end pillars at free elevated ends above water (user 2026-10-22: on land a free end stays open,
// so continuing the bridge from it is never blocked by its own end pillar). `extraBlocked` adds a caller test (the
// parallel tool's rule 10 against the other copies' decks).
[[nodiscard]] std::optional<Refusal> PlaceEndPillars(Work& w, std::vector<PillarPlan>& pillars,
    const std::function<bool(float)>& extraBlocked = {}) {
    for (std::size_t e = 0; e < 2; ++e) {
        if (!w.plan.ends[e].freeElevated) continue;
        if (!w.ctx.terrain || w.course.samples.empty()) continue;
        const Vec3& at = e == 0 ? w.course.samples.front() : w.course.samples.back();
        if (!(w.ctx.terrain->TerrainHeight(at.x, at.z) < w.ctx.k.waterLevelMeters)) continue;
        const float s = EndStation(e, w.course.length);
        const Blocked b = TestStation(w.ctx, s);
        if (b.blocked || (extraBlocked && extraBlocked(s)))
            return MakeRefusal(ReasonStructureSupport, TextPillarBlocked, 6, 8, 11, s, b.obstacle);
        if (NearAccepted(pillars, s, w.ctx.k.minimumStationSeparationMeters)) continue;
        if (auto p = MakePillar(w.ctx, s, PillarRole::EndPillar, 0.0f)) {
            pillars.push_back(*p);
            w.plan.ends[e].endPillar = true;
        }
    }
    return std::nullopt;
}

[[nodiscard]] std::vector<SwitchNode> SortedSwitches(const StructureRequest& request) {
    std::vector<SwitchNode> nodes = request.switches;
    std::sort(nodes.begin(), nodes.end(),
        [](const SwitchNode& a, const SwitchNode& b) { return a.stationMeters < b.stationMeters; });
    return nodes;
}

// Planner rule 12: a support at or near each switch node.
[[nodiscard]] std::optional<Refusal> PlaceSwitchSupports(Work& w, const std::vector<SwitchNode>& nodes,
    std::vector<PillarPlan>& pillars) {
    for (const SwitchNode& node : nodes) {
        const float at = std::clamp(node.stationMeters, 0.0f, w.course.length);
        const auto found = SearchFree(w.ctx, at, w.baseClearance, 0.0f, w.course.length, pillars);
        if (!found) return MakeRefusal(ReasonStructureSupport, TextPillarBlocked, 6, 8, 12, at);
        if (auto p = MakePillar(w.ctx, *found, PillarRole::SwitchSupport, *found - at)) pillars.push_back(*p);
        ++w.plan.switches;
    }
    return std::nullopt;
}

// Planner rules 1 and 2 over [lo, hi].
[[nodiscard]] std::vector<Candidate> RegularCandidates(const Work& w, const StructureRequest& request,
    const float lo, const float hi) {
    const StructureInputs& in = *request.inputs;
    std::vector<Candidate> candidates;
    if (!request.regularStations.empty()) {
        for (const float s : request.regularStations)
            if (Finite(s) && s >= 0.0f && s <= w.course.length + Epsilon)
                candidates.push_back({std::min(s, w.course.length), false});
    } else if (const auto d = PillarDistance(in)) candidates = SpacedCandidates(w.course, *d, request);
    else if (UsesCadence(in)) candidates = CadenceCandidates(request.manager, *in.pillarSampleCadence, w.course, w.ctx.k);
    else if (const auto s = StraightSpan(in)) candidates = SpacedCandidates(w.course, *s, request);
    return ApplyEndClearance(std::move(candidates), lo, hi, w.ctx.k.minimumStationSeparationMeters);
}

// Stored stations (Regenerate / PostRemoval) never move, except out of a zone this ChangeSet
// adds (a new junction's cut-back on a split, §3.3.6).
[[nodiscard]] std::optional<Refusal> PlaceStoredStations(Work& w, const StructureRequest& request,
    std::vector<PillarPlan>& pillars) {
    const float length = w.course.length;
    StationContext zones = w.ctx;
    zones.zonesOnly = true;
    std::vector<float> stored;
    for (const float s : request.storedStations)
        if (Finite(s) && s >= -Epsilon && s <= length + Epsilon) stored.push_back(std::clamp(s, 0.0f, length));
    std::sort(stored.begin(), stored.end());
    for (const float s : stored) {
        float at = s;
        if (InCarriedZone(request, s)) continue;   // the host carries it (StationZone::carried)
        if (InZone(request, s)) {
            const auto found = SearchFree(zones, s, w.window, 0.0f, length, pillars);
            if (!found) return MakeRefusal(ReasonStructureSupport, TextPillarBlocked, 6, 8, 4, s);
            at = *found;
            ++w.plan.movedStations;
        } else if (NearAccepted(pillars, s, w.ctx.k.minimumStationSeparationMeters)) {
            continue;
        }
        if (auto p = MakePillar(w.ctx, at, PillarRole::Stored, at - s)) pillars.push_back(*p);
    }
    for (std::size_t e = 0; e < 2; ++e) {
        ResolvedEnd& end = w.plan.ends[e];
        if (!end.freeElevated) continue;
        const float s = EndStation(e, length);
        if (NearAccepted(pillars, s, w.ctx.k.minimumStationSeparationMeters)) {
            end.endPillar = true;
            continue;
        }
        // I23 exceptions: an imported free end, a free end left by a demolished building,
        // a new free end whose pillar cannot stand, and a new free end on an imported piece
        // (planRule 0, P8B_CONTRACT.md "Changed since PLAN" item 6).
        if (request.mode == PlanMode::PostRemoval && request.ends[e].newFreeEnd &&
            request.storedPlanRule != ImportedPlanRule && !TestStation(w.ctx, s).blocked) {
            if (auto p = MakePillar(w.ctx, s, PillarRole::EndPillar, 0.0f)) {
                pillars.push_back(*p);
                end.endPillar = true;
                continue;
            }
        }
        end.endPillarSkipped = true;
    }
    return std::nullopt;
}

// Martijn 2026-11-11: a span (not an inside track) of a definition with $PILLARS_INSIDE_BUILDINGS_ONLY gets no pillar
// at all. A span is one segment door to door (builder rule span_end_not_building), so no switch sits on it either.
[[nodiscard]] bool SuppressSpanPillars(const StructureRequest& r) noexcept {
    return r.inputs && r.inputs->pillarsInsideBuildingsOnly && !r.insideTrack;
}

// The build from stations: order, census, planner rule 7, spans, records, fingerprint.
[[nodiscard]] StructurePlan Finish(Work& w, const StructureRequest& request, std::vector<PillarPlan> pillars) {
    StructurePlan& plan = w.plan;
    const StructureInputs& in = *request.inputs;
    std::sort(pillars.begin(), pillars.end(),
        [](const PillarPlan& a, const PillarPlan& b) { return a.stationMeters < b.stationMeters; });
    for (const ResolvedEnd& e : plan.ends) plan.endPillars += e.endPillar ? 1u : 0u;

    // Planner rule 7, a consistency check for placements only. Native's test
    // (1404FCAF0:11308-11333): both ends more than 3 m above the terrain,
    // neither connected, no tag-1 record.
    // Not for a suppressed span: its ends are buildings, and the builder refuses any other end with its own token.
    if (w.replan && !SuppressSpanPillars(request)) {
        plan.supportRuleEvaluated = true;
        const auto raised = [&](const std::size_t e) {
            const Vec3& p = e == 0 ? w.course.samples.front() : w.course.samples.back();
            return plan.ends[e].kind == EndKind::Free &&
                plan.ends[e].y - w.ctx.terrain->TerrainHeight(p.x, p.z) > w.ctx.k.freeElevatedMeters;
        };
        const bool bothFree = raised(0) && raised(1);
        const bool anyPillar = std::any_of(pillars.begin(), pillars.end(),
            [](const PillarPlan& p) { return p.pieceCount > 0; });
        if (bothFree && !anyPillar)
            return Fail(std::move(plan), MakeRefusal(ReasonStructureSupport, TextUnsupported, 3, 8, 7, 0.0f));
    }

    plan.pillars = std::move(pillars);
    plan.spans = PlanSpans(in, w.course, plan.ends, w.ctx.k.curvedSectionStretch);
    plan.records = OrderRecords(plan.spans, plan.pillars, in.curvedAlignment);
    plan.valid = true;
    plan.fingerprint = PlanFingerprint(plan);
    return std::move(plan);
}

}  // namespace

StructurePlan PlanStructure(const StructureRequest& request, const ObstacleSnapshot& world,
    const TerrainSource& terrain) {
    Work w;
    if (const auto refusal = Prepare(request, world, terrain, w)) return Fail(std::move(w.plan), *refusal);

    // Skips end pillars (rule 11), switch supports (rule 12), the candidate search and stored stations, so no
    // 'pillar blocked' refusal arises for pillars that are never drawn. Covers every mode and split half.
    if (SuppressSpanPillars(request)) return Finish(w, request, {});

    std::vector<PillarPlan> pillars;
    if (w.replan) {
        if (const auto r = PlaceEndPillars(w, pillars)) return Fail(std::move(w.plan), *r);
        const std::vector<SwitchNode> nodes = SortedSwitches(request);
        if (const auto r = PlaceSwitchSupports(w, nodes, pillars)) return Fail(std::move(w.plan), *r);
        // Planner rules 1, then 2.
        std::vector<Candidate> candidates = RegularCandidates(w, request, w.Lo(), w.Hi());
        // A switch node is a support point: no regular station within its clearance.
        std::erase_if(candidates, [&](const Candidate& c) {
            for (const SwitchNode& node : nodes)
                if (std::fabs(c.station - node.stationMeters) <
                    std::max(w.baseClearance, w.ctx.k.minimumStationSeparationMeters))
                    return true;
            return false;
        });
        // Planner rules 3 and 4.
        for (const Candidate& c : candidates) {
            // A lane merge's contact stretch rests on the host's deck and pillars (StationZone::carried): no pillar of
            // this piece there, and none moved out of it (user 2026-10-27: a ramp off a bridge was refused "Can't build
            // bridge pillars" for a pillar its own widening never needed).
            if (InCarriedZone(request, c.station)) continue;
            if (NearAccepted(pillars, c.station, w.ctx.k.minimumStationSeparationMeters)) continue;
            const auto found = SearchFree(w.ctx, c.station, w.window, w.Lo(), w.Hi(), pillars);
            if (!found) {
                // Martijn 2026-11-13 "skip blocked pillars": a regular station with no free position within the rule-4
                // window is left out, as native leaves out a blocked support on a curved bridge, instead of refusing
                // the piece. End pillars (rule 11) and switch supports (rule 12) stay required, and rule 7 still refuses
                // a piece whose two raised free ends keep no pillar at all.
                ++w.plan.skippedStations;
                continue;
            }
            const float moved = *found - c.station;
            if (std::fabs(moved) > Epsilon) ++w.plan.movedStations;
            if (auto p = MakePillar(w.ctx, *found, PillarRole::Regular, moved)) pillars.push_back(*p);
        }
    } else if (const auto r = PlaceStoredStations(w, request, pillars)) {
        return Fail(std::move(w.plan), *r);
    }
    return Finish(w, request, std::move(pillars));
}

std::vector<float> RegularStations(const StructureRequest& request, const TerrainSource& terrain) noexcept {
    try {
        if (!request.inputs) return {};
        Work w;
        const ObstacleSnapshot none;
        if (Prepare(request, none, terrain, w)) return {};
        std::vector<float> stations;
        for (const Candidate& c : RegularCandidates(w, request, w.Lo(), w.Hi())) stations.push_back(c.station);
        return stations;
    } catch (...) {
        return {};
    }
}

// ---------------------------------------------------------------- parallel (P9-P, PLAN §3.17)

namespace {

struct CopyState final {
    const ParallelCopyRequest* source{};
    std::unique_ptr<Work> work;
    float length{};
    float scale{1.0f};
    bool reversed{};
    float deckHalfWidth{};
    std::vector<PillarPlan> fixed;     // end pillars and switch supports

    [[nodiscard]] float ToCopy(const float drawn) const noexcept {
        const float s = reversed ? length - drawn * scale : drawn * scale;
        return std::clamp(s, 0.0f, length);
    }
    [[nodiscard]] float ToDrawn(const float copyStation) const noexcept {
        return reversed ? (length - copyStation) / scale : copyStation / scale;
    }
};

// Planner rule 10 between copies: a pillar footprint within half width + clearance of another
// copy's deck blocks, whatever the deck height (parallel copies share one level).
[[nodiscard]] bool NeighbourBlocked(const std::vector<CopyState>& copies, const std::size_t self,
    const float copyStation) noexcept {
    const CopyState& me = copies[self];
    const auto point = me.work->course.At(copyStation);
    if (!point) return true;
    const Footprint pier = PierFootprint(me.work->ctx, point->position, point->tangent);
    for (std::size_t j = 0; j < copies.size(); ++j) {
        if (j == self) continue;
        const std::vector<Vec3>& deck = copies[j].work->plan.deckSamples;
        if (deck.size() < 2) continue;
        if (FootprintPolylineDistance(pier, deck) < copies[j].deckHalfWidth + me.work->ctx.clearance) return true;
    }
    return false;
}

[[nodiscard]] ParallelPlans ParallelFailure(const Refusal& refusal, const std::uint32_t copy) {
    ParallelPlans out;
    out.refusal = refusal;
    out.failedCopy = copy;
    return out;
}

}  // namespace

ParallelPlans PlanParallelStructures(const std::span<const ParallelCopyRequest> requests,
    const float drawnLengthMeters, const ObstacleSnapshot& world, const TerrainSource& terrain) {
    if (requests.empty()) return ParallelFailure(Internal(), 0);
    if (requests.size() == 1) {
        StructurePlan plan = PlanStructure(requests[0].request, world, terrain);
        if (!plan.valid) return ParallelFailure(plan.refusal ? *plan.refusal : Internal(), 0);
        ParallelPlans out;
        for (const PillarPlan& p : plan.pillars) {
            if (p.role != PillarRole::Regular) continue;
            ++out.rows;
            if (std::fabs(p.movedByMeters) > Epsilon) ++out.movedRows;
        }
        out.plans.push_back(std::move(plan));
        return out;
    }
    if (!Finite(drawnLengthMeters) || !(drawnLengthMeters > Epsilon)) return ParallelFailure(Internal(), 0);

    // Step 1: every copy's deck profile (a refusal marks that copy), course and context.
    std::vector<CopyState> copies(requests.size());
    for (std::size_t i = 0; i < requests.size(); ++i) {
        CopyState& c = copies[i];
        const auto index = static_cast<std::uint32_t>(i);
        c.source = &requests[i];
        c.scale = requests[i].drawnScale;
        c.reversed = requests[i].reversed;
        if (!Finite(c.scale) || !(c.scale > 1e-3f)) return ParallelFailure(Internal(), index);
        c.work = std::make_unique<Work>();
        if (const auto refusal = Prepare(requests[i].request, world, terrain, *c.work)) return ParallelFailure(*refusal, index);
        if (!c.work->replan) return ParallelFailure(Internal(), index);
        c.length = c.work->course.length;
        c.deckHalfWidth = DeckHalfWidth(requests[i].request);
    }

    // Martijn 2026-11-11: all copies share one definition; a suppressed span set has no pillars to row up.
    if (SuppressSpanPillars(requests[0].request)) {
        ParallelPlans out;
        out.plans.reserve(copies.size());
        for (std::size_t i = 0; i < copies.size(); ++i) {
            StructurePlan plan = Finish(*copies[i].work, copies[i].source->request, {});
            if (!plan.valid) return ParallelFailure(plan.refusal ? *plan.refusal : Internal(), static_cast<std::uint32_t>(i));
            out.plans.push_back(std::move(plan));
        }
        return out;
    }

    // Reference: the longest copy, the lowest index on a tie. Its candidates are the rows.
    std::size_t ref = 0;
    for (std::size_t i = 1; i < copies.size(); ++i)
        if (copies[i].length > copies[ref].length + Epsilon) ref = i;
    const CopyState& reference = copies[ref];
    float minScale = copies.front().scale;
    for (const CopyState& c : copies) minScale = std::min(minScale, c.scale);

    // Step 2, rule 2: the drawn end clearance is the maximum over the copies.
    std::array<float, 2> drawnClearance{};
    for (const CopyState& c : copies)
        for (std::size_t e = 0; e < 2; ++e) {
            const std::size_t drawnEnd = c.reversed ? 1 - e : e;
            drawnClearance[drawnEnd] = std::max(drawnClearance[drawnEnd], c.work->clearance[e] / c.scale);
        }
    const float drawnLo = drawnClearance[0];
    const float drawnHi = drawnLengthMeters - drawnClearance[1];

    // Rule 11 (DM-29): end pillars stay per copy at its own free elevated ends; rule 12 supports.
    for (std::size_t i = 0; i < copies.size(); ++i) {
        CopyState& c = copies[i];
        const auto index = static_cast<std::uint32_t>(i);
        const std::function<bool(float)> neighbour = [&copies, i](const float s) { return NeighbourBlocked(copies, i, s); };
        if (const auto r = PlaceEndPillars(*c.work, c.fixed, neighbour)) return ParallelFailure(*r, index);
        if (const auto r = PlaceSwitchSupports(*c.work, SortedSwitches(c.source->request), c.fixed))
            return ParallelFailure(*r, index);
    }

    // The reference copy's candidates, mapped to drawn stations, are the rows.
    const float refLo = reference.reversed ? reference.length - drawnHi * reference.scale : drawnLo * reference.scale;
    const float refHi = reference.reversed ? reference.length - drawnLo * reference.scale : drawnHi * reference.scale;
    std::vector<float> candidates;
    for (const Candidate& c : RegularCandidates(*reference.work, reference.source->request, refLo, refHi))
        candidates.push_back(reference.ToDrawn(c.station));
    std::sort(candidates.begin(), candidates.end());

    // Rules 3, 4 and 10: a row moves as a whole (s, s +- step, s +- 2 step, ... inside the
    // reference copy's window, which binds every shorter copy of the same definition).
    const PlannerConstants& k = reference.work->ctx.k;
    const float stepDrawn = k.moveStepMeters / reference.scale;
    const float windowDrawn = reference.work->window / reference.scale;
    const int steps = static_cast<int>(std::floor(windowDrawn / stepDrawn + Epsilon));
    std::vector<float> rows, rowCandidates;
    const auto freeAt = [&](const float s) {
        if (s < drawnLo - Epsilon || s > drawnHi + Epsilon) return false;
        for (const float r : rows)
            if (std::fabs(s - r) * minScale < k.minimumStationSeparationMeters) return false;
        for (std::size_t i = 0; i < copies.size(); ++i) {
            const CopyState& c = copies[i];
            const float at = c.ToCopy(s);
            if (NearAccepted(c.fixed, at, k.minimumStationSeparationMeters)) return false;
            if (TestStation(c.work->ctx, at).blocked || NeighbourBlocked(copies, i, at)) return false;
        }
        return true;
    };
    std::uint32_t skippedRows = 0;
    for (const float s : candidates) {
        bool adjacent = false;
        for (const CopyState& c : copies)
            adjacent = adjacent || NearAccepted(c.fixed, c.ToCopy(s), k.minimumStationSeparationMeters);
        if (adjacent) continue;
        std::optional<float> found;
        if (freeAt(s)) found = s;
        for (int d = 1; !found && d <= steps; ++d) {
            const float step = static_cast<float>(d) * stepDrawn;
            if (freeAt(s + step)) found = s + step;
            else if (freeAt(s - step)) found = s - step;
        }
        if (!found) {   // Martijn 2026-11-13 "skip blocked pillars": the row is left out in every copy
            ++skippedRows;
            continue;
        }
        rows.push_back(*found);
        rowCandidates.push_back(s);
    }

    // Build each copy from its mapped stations.
    ParallelPlans out;
    out.rows = static_cast<std::uint32_t>(rows.size());
    out.skippedRows = skippedRows;
    for (std::size_t r = 0; r < rows.size(); ++r)
        if (std::fabs(rows[r] - rowCandidates[r]) * reference.scale > Epsilon) ++out.movedRows;
    out.plans.reserve(copies.size());
    for (std::size_t i = 0; i < copies.size(); ++i) {
        CopyState& c = copies[i];
        Work& w = *c.work;
        std::vector<PillarPlan> pillars = c.fixed;
        for (std::size_t r = 0; r < rows.size(); ++r) {
            const float at = c.ToCopy(rows[r]);
            const float moved = at - c.ToCopy(rowCandidates[r]);
            if (std::fabs(moved) > Epsilon) ++w.plan.movedStations;
            if (auto p = MakePillar(w.ctx, at, PillarRole::Regular, moved)) pillars.push_back(*p);
        }
        w.plan.skippedStations = skippedRows;
        StructurePlan plan = Finish(w, c.source->request, std::move(pillars));
        if (!plan.valid) return ParallelFailure(plan.refusal ? *plan.refusal : Internal(), static_cast<std::uint32_t>(i));
        out.plans.push_back(std::move(plan));
    }
    return out;
}

std::vector<StructurePlan> PlanChangeSetStructures(const std::span<const StructureRequest> requests,
    const std::span<const CorridorObstacle> changeSetRoads, const ObstacleSnapshot& world,
    const TerrainSource& terrain) {
    // Pass 1: every deck profile, so each structure sees the others' decks.
    std::vector<std::optional<CorridorObstacle>> decks(requests.size());
    for (std::size_t i = 0; i < requests.size(); ++i) {
        const DeckProfile profile = ResolveDeckProfile(requests[i], terrain);
        if (profile.refusal) continue;
        CorridorObstacle deck;
        deck.id = requests[i].key;
        deck.manager = requests[i].manager;
        deck.source = ObstacleSource::ChangeSet;
        deck.samples = profile.samples;
        deck.halfWidthMeters = DeckHalfWidth(requests[i]);
        decks[i] = std::move(deck);
    }
    std::vector<StructurePlan> out;
    out.reserve(requests.size());
    for (std::size_t i = 0; i < requests.size(); ++i) {
        ObstacleSnapshot augmented = world;
        for (const CorridorObstacle& road : changeSetRoads) {
            augmented.corridors.push_back(road);
            augmented.corridors.back().source = ObstacleSource::ChangeSet;
        }
        for (std::size_t j = 0; j < requests.size(); ++j)
            if (j != i && decks[j]) augmented.corridors.push_back(*decks[j]);
        out.push_back(PlanStructure(requests[i], augmented, terrain));
    }
    return out;
}

}  // namespace wo_infrastructure::builder::road_builder::structure_plan
