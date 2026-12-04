// P8b: a StructurePlan as native 0xD0 structure records (P8B_CONTRACT.md §1.7, §2 item 2).
// Owner: P8b worker A. Pure C++20, no logging.
//
// Record convention, read from 140552090 GenerateInfrastructureSegmentGeometry (FUNCTIONS.md;
// ra/MANAGED_BRIDGE_STRUCTURE_RESEARCH.md). L-G1 confirms it live.
// - Straight block 1405622F0 (140552090.c:8893-9155): pieces along the 3D chord A -> B. Each node
//   sits at the piece's midpoint (fVar44 + piece/2, :9111-9112), rotation = the chord's yaw and
//   pitch with roll 0 (C3DVec3GetRotationXY, :8913-8922), scale (1, 1, s) (:9133, :9139). Primary
//   pieces use mesh +0x768, the two end pieces mesh +0x7B8 (:9113-9116).
// - The A end piece (i = -1) is rotated B -> A only when mgr+0x258 == 0 (:9132, F6b R-A3; the
//   condition is `== 0 && i == -1`, every other manager and every other piece uses A -> B,
//   local_5be0). P8b assumed managers 0 and 4; the decompile reads roads only, so
//   BuildOptions::manager == 0 reverses and a footpath (4) or rail (1) caller does not. The builder constant
//   ROAD_BRIDGE_REVERSE_START_END_PIECE is that rule's switch.
// - Curved block 140562DF8 (:8731-8873): one section per sample gap, node at the gap's midpoint
//   (:8775-8779), direction = the gap's 3D direction, roll 0 (:8766-8771), mesh +0x7B8 (:8798),
//   scale (1, 1, 1.25 x gap / mesh Z) (:8802-8805). The plan's scaleAlong carries the Z scale.
// - Pillar stacks (straight :9034-9108, curved :8842-8860): mesh +0x808, rotation (0, yaw, 0) =
//   the deck's horizontal direction, first node at deck Y - mgr+0x948 (the plan's topY), each next
//   node lower by the mesh's minimum Y (the plan's pieceHeightMeters), top first, scale 1. Stretched
//   mode (segment +0x130, :9063-9093): one node at the top, scale (1, stretchScale, 1).
// - Width scale is 1 as in every native block (:8803, :9133, :9139). StructureInputs::meshWidthFactor
//   is the registry's footprint factor (0.6, 0.52, 0 for footbridges by default,
//   registry_queries.cpp:291-303), not a deck scale, so it is not applied.
// - R11: the rail `$TRACK_VERTICAL_OFFSET` (StructureInputs::trackVerticalOffsetMeters) is NOT a record offset:
//   it lifts the track layers (rails, sleepers, ballast) in the rail generator (rail_generator.cpp Rings), as
//   the old stable did. The deck and pillar records stay on the plan's deck samples.
// - F6b: the pitch-free sections of manager 0xF (:8772-8774, segment +0x12C == 0xF, the manager
//   type): the section rotation pair is zeroed. Implemented as direction.y = 0 (pitch 0, plan
//   direction kept); native's 8-byte store may also clear the yaw (Unresolved, inert for the chord
//   families because 0xF never reaches a chord plan). Straight blocks do not read it.
// - The metro +0.2 of G:3896 (main 10 with +0x128) is a ribbon offset of the generator, not a
//   structure-record offset: BuildOptions::metro is carried for the caller and changes no record.

#include "builder/roads/structure_records.h"

#include "builder/core/builder_constants.h"

#include <algorithm>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <limits>
#include <optional>
#include <span>
#include <vector>

namespace wo_infrastructure::builder::road_builder::structure_records {

namespace sp = structure_plan;

namespace {

[[nodiscard]] bool Finite(const Vec3& v) noexcept {
    return std::isfinite(v.x) && std::isfinite(v.y) && std::isfinite(v.z);
}

// Unit 3D direction, or nullopt below 1e-6 m.
[[nodiscard]] std::optional<Vec3> Unit3(const Vec3 d) noexcept {
    const float length = std::sqrt(d.x * d.x + d.y * d.y + d.z * d.z);
    if (!(length > 1e-6f) || !std::isfinite(length)) return std::nullopt;
    return Vec3{d.x / length, d.y / length, d.z / length};
}

[[nodiscard]] Vec3 Midpoint(const Vec3& a, const Vec3& b) noexcept { return a + (b - a) * 0.5f; }

[[nodiscard]] bool WellFormed(const sp::StructurePlan& plan) noexcept {
    if (plan.deckSamples.size() < 2) return false;
    for (const Vec3& s : plan.deckSamples)
        if (!Finite(s)) return false;
    for (const sp::RecordRef& r : plan.records) {
        if (r.kind == sp::RecordKind::PillarPiece) {
            if (r.tag != 1 || r.index >= plan.pillars.size() || r.piece >= plan.pillars[r.index].pieceCount) return false;
        } else if (r.tag != 0 || r.index >= plan.spans.size()) {
            return false;
        }
    }
    return true;
}

// Deck piece of a span: node at the midpoint of its end points on the deck, direction A -> B in
// 3D. Degenerate spans fall back to the horizontal course tangent.
constexpr std::int32_t RoadManager = 0;       // mgr+0x258 == 0: the only A-end reversal (G:9132)
constexpr std::int32_t PitchFreeManager = 0xF;   // segment +0x12C == 0xF (G:8772-8774)

// `reverseStartEnd`: ROAD_BRIDGE_REVERSE_START_END_PIECE (read once per Build).
[[nodiscard]] std::optional<Record> DeckRecord(const sp::StructurePlan& plan, const std::span<const float> stations,
    const sp::RecordRef& ref, const BuildOptions& options, const sp::StructureInputs& /*inputs*/,
    const bool reverseStartEnd) {
    const sp::DeckSpan& span = plan.spans[ref.index];
    const float length = stations.back();
    const auto a = PointAtStation(plan.deckSamples, stations, std::clamp(span.fromMeters, 0.0f, length));
    const auto b = PointAtStation(plan.deckSamples, stations, std::clamp(span.toMeters, 0.0f, length));
    if (!a || !b) return std::nullopt;
    Record record;
    record.tag = 0;
    record.mesh = ref.kind == sp::RecordKind::DeckPrimary ? Mesh::Primary : Mesh::Secondary;
    record.position = Midpoint(a->position, b->position);
    record.direction = Unit3(b->position - a->position).value_or(a->tangent);
    // 1405622F0's A end piece faces B -> A only for mgr+0x258 == 0 (:9132-9137); only the End span at end A.
    if (reverseStartEnd && options.manager == RoadManager && ref.kind == sp::RecordKind::DeckEnd &&
        span.fromMeters <= StationEpsilonMeters)
        record.direction = record.direction * -1.0f;
    // Curved sections of manager 0xF carry no pitch (:8772-8774).
    if (options.manager == PitchFreeManager && ref.kind == sp::RecordKind::DeckSection)
        record.direction = PlanUnit(record.direction).value_or(record.direction);
    const float along = std::isfinite(span.scaleAlong) && span.scaleAlong > 0.0f ? span.scaleAlong : 1.0f;
    record.scale = {1.0f, 1.0f, along};
    return record;
}

[[nodiscard]] Record PillarRecord(const sp::PillarPlan& pillar, const sp::RecordRef& ref) noexcept {
    Record record;
    record.tag = 1;
    record.mesh = Mesh::Pillar;
    const float drop = pillar.stretched ? 0.0f : static_cast<float>(ref.piece) * pillar.pieceHeightMeters;
    record.position = {pillar.deckPoint.x, pillar.topY - drop, pillar.deckPoint.z};
    record.direction = PlanUnit(pillar.tangent).value_or(Vec3{0.0f, 0.0f, 1.0f});
    if (pillar.stretched && std::isfinite(pillar.stretchScale) && pillar.stretchScale > 0.0f)
        record.scale = {1.0f, pillar.stretchScale, 1.0f};
    return record;
}

// Quantised value for the fingerprint; non-finite values map to INT64_MIN.
[[nodiscard]] std::uint64_t Quantize(const float value, const double unit) noexcept {
    if (!std::isfinite(value)) return static_cast<std::uint64_t>(std::numeric_limits<std::int64_t>::min());
    const double q = std::clamp(static_cast<double>(value) / unit, -1e15, 1e15);
    return static_cast<std::uint64_t>(static_cast<std::int64_t>(std::llround(q)));
}

[[nodiscard]] std::uint64_t MixVec(std::uint64_t h, const Vec3& v, const double unit) noexcept {
    h = id_hash::Mix(h, Quantize(v.x, unit));
    h = id_hash::Mix(h, Quantize(v.y, unit));
    return id_hash::Mix(h, Quantize(v.z, unit));
}

}  // namespace

std::vector<Record> Build(const sp::StructurePlan& plan, const sp::StructureInputs& inputs) {
    return Build(plan, inputs, BuildOptions{});
}

std::vector<Record> Build(const sp::StructurePlan& plan, const sp::StructureInputs& inputs,
    const BuildOptions& options) {
    // inputs: the definition's track Y offset (the width scale stays 1, see the file comment); the plan already
    // carries every other value the records need.
    std::vector<Record> out;
    if (!plan.valid || !WellFormed(plan)) return out;
    const auto reverse = builder_core::constants::RequireSwitch(
        builder_core::constants::Key::ROAD_BRIDGE_REVERSE_START_END_PIECE, "structure_records");
    if (!reverse) return out;
    const std::vector<float> stations = CumulativeStations(plan.deckSamples);
    out.reserve(plan.records.size());
    for (std::uint32_t i = 0; i < plan.records.size(); ++i) {
        const sp::RecordRef& ref = plan.records[i];
        if (ref.kind == sp::RecordKind::PillarPiece) {
            Record record = PillarRecord(plan.pillars[ref.index], ref);
            record.ref = i;
            out.push_back(record);
            continue;
        }
        auto record = DeckRecord(plan, stations, ref, options, inputs, *reverse);
        if (!record) return {};
        record->ref = i;
        out.push_back(*record);
    }
    return out;
}

TagCounts Count(const std::span<const Record> records) noexcept {
    TagCounts counts;
    for (const Record& r : records) {
        if (r.tag == 1) ++counts.tag1;
        else ++counts.tag0;
    }
    return counts;
}

std::uint64_t Fingerprint(const std::span<const Record> records) noexcept {
    std::uint64_t h = id_hash::Mix(id_hash::Offset, 'R');
    h = id_hash::Mix(h, records.size());
    for (const Record& r : records) {
        h = id_hash::Mix(h, (static_cast<std::uint64_t>(r.tag) << 8) | static_cast<std::uint64_t>(r.mesh));
        h = MixVec(h, r.position, 0.001);
        h = MixVec(h, r.direction, 1e-4);
        h = MixVec(h, r.scale, 1e-4);
    }
    return id_hash::Finish(h);
}

Structure Decision(const sp::StructurePlan& plan, const std::span<const Record> records) {
    Structure s = sp::ToStructureDecision(plan);
    s.recordsFp = Fingerprint(records);
    return s;
}

}  // namespace wo_infrastructure::builder::road_builder::structure_records
