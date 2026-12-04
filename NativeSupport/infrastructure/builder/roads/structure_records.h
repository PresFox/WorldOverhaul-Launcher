#pragma once
// P8b: a StructurePlan as native 0xD0 structure records (+0x2A8), in native order (PLAN.md
// §3.5.7, §3.10.4; P8B_CONTRACT.md §1.7). Pure C++20, no logging. Owner: worker A.
#include "builder/roads/network_model.h"
#include "builder/roads/structure_plan.h"
#include <cstdint>
#include <span>
#include <vector>
namespace wo_infrastructure::builder::road_builder::structure_records {
enum class Mesh : std::uint8_t { Primary = 0, Secondary = 1, Pillar = 2 };
struct Record final {
    std::uint8_t tag{};          // 0 deck, end or section; 1 pillar piece (RecordRef::tag)
    Mesh mesh{Mesh::Primary};
    Vec3 position;               // world node position, native origin convention per block
    Vec3 direction;              // unit; deck: along the deck in 3D (yaw and pitch); pillar: horizontal
    Vec3 scale{1.0f, 1.0f, 1.0f};
    std::uint32_t ref{};         // index into plan.records
};
// One Record per plan.records entry, same order; empty when !plan.valid. Decks as native's
// straight (1405622F0) and curved (140562DF8) blocks place them; stacks top first.
[[nodiscard]] std::vector<Record> Build(const structure_plan::StructurePlan& plan,
    const structure_plan::StructureInputs& inputs);
struct TagCounts final { std::uint32_t tag0{}, tag1{}; };
[[nodiscard]] TagCounts Count(std::span<const Record> records) noexcept;
// Stable hash over tag, mesh and position/direction/scale quantised to 1 mm / 1e-4.
[[nodiscard]] std::uint64_t Fingerprint(std::span<const Record> records) noexcept;
// structure_plan::ToStructureDecision(plan) with recordsFp = Fingerprint(records).
[[nodiscard]] Structure Decision(const structure_plan::StructurePlan& plan, std::span<const Record> records);
// F6b: the manager-specific record differences of 140552090 (R-A3). Build(plan, inputs) is
// Build(plan, inputs, BuildOptions{}) and stays the road reading. The rail `$TRACK_VERTICAL_OFFSET`
// (StructureInputs::trackVerticalOffsetMeters) moves no record: the rail generator lifts the track layers (R11).
// An empty result for a well-formed plan means a builder constant is missing (ROAD_BRIDGE_REVERSE_START_END_PIECE).
struct BuildOptions final {
    std::int32_t manager{0};   // native manager type (+0x258)
    bool metro{};              // segment +0x128
};
[[nodiscard]] std::vector<Record> Build(const structure_plan::StructurePlan& plan,
    const structure_plan::StructureInputs& inputs, const BuildOptions& options);
}
