#pragma once
// RA (RA_CONTRACT.md §1.1): the registry values the builder reads where it read a native manager field or used a native
// fallback, and the one error line for a value the registry lacks (user rule 2026-10-15, ORCHESTRATION.md §6).
// Owner: RA-R. registry_authority.cpp is live (the registry store, any thread); registry_authority_core.cpp is pure
// (WorldOverhaulRoadBuilderCore). This header includes no registry, Windows or native header.
#include "builder/core/builder_types.h"
#include <cstddef>
#include <cstdint>
#include <optional>
#include <string>
#include <string_view>
namespace wo_infrastructure::builder::builder_core::registry_authority {
// GetPlacementLimits(identity).placementClearanceMeters of the exact definition (the resolved registry value, its
// NativePlacement base included: RA decision D3), when finite and > 0. nullopt: no current registry, no exact
// definition, absent, <= 0 or not finite. Proposal sites refuse `clearance_missing`; other sites ReportMissing it.
[[nodiscard]] std::optional<float> PlacementClearance(const PieceIdentity& identity) noexcept;
// The registry half width of a piece's corridor, the first finite value > 0 of: AirportDefinitionData::widthMeters / 2;
// parallel_snap::HalfWidth(definition) (road, road bridge, footpath and foot bridge layout; rail $TRACK_WIDTH / 2;
// water/sewage $PLACEMENT_WIDTH / 2; electricity and heating mesh bounds); GetRoadProfile(...).halfWidthMeters
// (tunnels); PlacementClearance (families without a width token). nullopt: none (`half_width_missing`).
[[nodiscard]] std::optional<float> HalfWidth(const PieceIdentity& identity) noexcept;
// FIX_ROUND_2.md C9 (6.12b live, 2026-10-20): the game has no native type for a ROAD (0) or FOOTPATH (4) segment whose
// identity the registry lacks (a removed or disabled custom definition), and its generators index per-type tables with
// it (a missing bridge type's pillar mesh crashed C3D_MESH::GetEntireMeshBoudingBox inside 140552090). True when the
// current registry exists and has no road-family rejects (C9.5: a config error is not a missing type), main != -1 (a
// remnant is the game's own) and the identity has no exact definition with a form: C9's Missing status.
[[nodiscard]] bool NativeTypeMissing(const PieceIdentity& identity) noexcept;
// Live 2026-10-21 (rail removal tool on a maglev bridge blueprint): the rail (1) generator indexes the manager's native
// per-type mesh tables (manager +0x768/+0x7B8/+0x808, four entries for the base-game bridge subtypes) with the segment's
// subtype, and a registry-only rail definition has no slot (sub 5 read garbage in GetEntireMeshBoudingBox). True when the
// identity is a rail one (manager 1, main != -1) with an exact registry definition that is not a base-game replacement
// (!isNative). Same family of defect as NativeTypeMissing, for a definition that exists but has no native mesh slot.
[[nodiscard]] bool NativeMeshUnavailable(const PieceIdentity& identity) noexcept;
// Severity 2, once per (identity, token): MissingLine(identity, token, site). `token` and `site` are static strings.
// Any thread; one leaf mutex, never held across a call out. After MemoCapacity distinct pairs it writes
// `builder registry missing: memo_full` once and nothing more.
void ReportMissing(const PieceIdentity& identity, const char* token, const char* site) noexcept;

// ---- RB (RB_CONTRACT.md §1.2): the registry facts that replace every main/subtype rule ----------------------------
// The builder decides nothing from a piece's main type or subtype except the initial registry lookup (user 2026-10-15).
enum class Form : std::uint8_t { Ground = 0, Bridge = 1, Tunnel = 2 };   // = wo_infrastructure::registry::InfrastructureForm
struct Facts final {
    PieceIdentity identity{};
    Form form{Form::Ground};               // GetDefinitionForm
    bool underground{};                    // electricity/heating underground assets, industrial pipe underground,
                                           // water/sewage, or form Tunnel
    bool metro{};                          // rail class placement mode METRO (rails, rail bridges)
    bool mud{};                            // road/footpath subcategory MUD, or airport surface class MUD
    bool runway{};                         // airport kind RUNWAY (false: taxiway, or not an airport)
    bool sewage{};                         // water/sewage network kind SEWAGE
    bool narrowRoad{};                     // road or road bridge whose layout has exactly one vehicle lane and it
                                           // runs both ways (the native one-lane road, D1)
    bool instant{};                        // $INSTANT_CONSTRUCTION
    bool isNative{};
    std::int32_t fenceStyle{-1};           // fences: 0 MESH, 1 PANEL ($FENCE_STYLE); -1 for other families
    float crossingHeightToleranceMeters{}; // GetStructureInputs properties ($CROSSING_HEIGHT_TOLERANCE); 0 without
    float trackVerticalOffsetMeters{};     // GetStructureInputs ($TRACK_VERTICAL_OFFSET, rail bridges); 0 without
    // Martijn 2026-11-11: a rail bridge that spans building to building. pillarsInsideBuildingsOnly =
    // $PILLARS_INSIDE_BUILDINGS_ONLY; maxSpanMeters = $MAX_SPAN_LENGTH (3D course length, 0 = no limit, not the primary
    // mesh length); minHeightMeters = $MIN_HEIGHT of the structure (0 = none). All 0/false for other definitions.
    bool pillarsInsideBuildingsOnly{};
    float maxSpanMeters{};
    float minHeightMeters{};
    std::wstring upgradeCategory;          // MODIFY_TOOL: rail class $UPGRADE_CATEGORY (REGULAR, MONORAIL, MAGLEV, METRO ...); empty for other families
};
// Value copy of the current registry generation. nullopt: no current registry or no exact definition (a native segment
// of a manager without registry definitions, 2, 3 and 0xB, has none: callers treat it as a ground piece of no family).
[[nodiscard]] std::optional<Facts> FactsOf(const PieceIdentity& identity) noexcept;
// The family's mud definition, the target of a demolition remnant (the game writes main -1; user 2026-10-15): the
// definition of `manager` whose subcategory is MUD (roads 0, footpaths 4). nullopt: the family has none.
[[nodiscard]] std::optional<PieceIdentity> MudDefinition(std::int32_t manager) noexcept;
// The course sample distance and vertical offset of a definition: registry `$SAMPLE_DISTANCE` / `$VERTICAL_OFFSET` of
// roads, footpaths, airports, factory connections, conveyors, industrial pipes and cableways; rail and rail bridge
// classes: class `$SAMPLE_DISTANCE`, height `$RAIL_BASE_HEIGHT` + `$RAIL_PROFILE_HEIGHT`; road and foot bridges and
// tunnels (no token): the builder constants ROAD_ / FOOTPATH_STRUCTURE_SAMPLE_DISTANCE and _VERTICAL_OFFSET.
// Electricity, heating and water/sewage keep their family readers. nullopt: missing (refuse `course_parameters_missing`).
struct Course final {
    float stepMeters{};
    float heightOffsetMeters{};
};
[[nodiscard]] std::optional<Course> CourseOf(const PieceIdentity& identity) noexcept;
// The registry holds finite local bounds for `mesh` (GetMeshBounds: a definition-local asset or a catalogue asset loaded
// with bounds). The generators size their records from them, so a proposal whose model has none refuses
// `model_bounds_missing` before anything is emitted. False for a null mesh or no current registry.
[[nodiscard]] bool MeshBoundsPresent(const void* mesh) noexcept;

// ---- pure (registry_authority_core.cpp) ----
inline constexpr std::size_t MemoCapacity = 512;
// value when finite and > 0, else nullopt.
[[nodiscard]] std::optional<float> Positive(std::optional<float> value) noexcept;
// `builder registry missing: token=<token> identity=<manager>:<main>:<sub> site=<site>`.
[[nodiscard]] std::string MissingLine(const PieceIdentity& identity, std::string_view token, std::string_view site);
}
