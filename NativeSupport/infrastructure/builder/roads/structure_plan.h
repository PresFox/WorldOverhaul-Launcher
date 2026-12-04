#pragma once

// Managed pillar and span planner for the bridges of every chord-deck family
// (PLAN.md P8b; §3.3.3 planner rules 1-12, managed rules 8, 11, 13 and 14;
// §3.3.1 end heights DM-30 and DM-33; §3.11; §10.1 item 10 and I23).
//
// Contract block for P8b (worker A owns this file; workers B and C read it).
// Pure C++20: no Windows, native, C3D or registry linkage, no logging. The
// planner is a pure function of the request, the obstacle snapshot and the
// terrain source (planner rule 9); outputs are in station order and never
// depend on obstacle order.
//
// Geometry and helpers are reused from network_model.h (P3): Vec3, PlanUnit,
// LateralOf, CumulativeStations, PointAtStation, QuantizeCentimetres and the
// id_hash mixer; stations are plan-view arc lengths in metres from end A.
// Only header-inline parts of network_model.h are used, so the planner links
// without network_model.cpp.
//
// Registry inputs are plain value copies, named and unit-matched to
// inew/registry_queries.h (StructureInputs, StructureProperties via
// StructureInputs::properties, PlacementLimits::placementClearanceMeters) and
// inew/infrastructure_registry.h (MeshLocalBounds from GetMeshBounds). The
// adapter that copies them is outside this library (P8b worker B).
//
// Implementation defaults chosen here (not user decisions; listed for review):
// - Free elevated end: end Y more than STRUCTURE_FREE_ELEVATED_HEIGHT above the ground-query surface at
//   the end, or terrain below WATER_LEVEL at the end (§3.3.3 planner rule 11).
// - The chord is linear in plan-view arc length (native samples follow the
//   chord, 1404FCAF0:5793-5803; the parameterisation is not traced).
// - Planner rule 2 shifts a candidate that lies inside an end clearance to
//   the clearance boundary, as native shifts pillars inward
//   (140552090:8953-8963, Supported inference); a shifted candidate that
//   lands within MinimumStationSeparationMeters of another is dropped.
// - $PLACEMENT_CLEARANCE is counted once between a pillar footprint and an
//   obstacle corridor (the plan's wording adds it to both).
// - Straight native-parity candidates are the joints r/2 + k*L for
//   k = 0..n-1 (native omits the far joint, R67 §3 item 5).
// - Deck pieces: straight forms repeat the span length; run ends take an end
//   piece holding the remainder (half each when both ends are run ends);
//   without an end mesh the primaries are scaled to fit. Curved forms take one
//   section per sample interval (the curved fit is the generator's).
// - A pillar stack's top is deck Y minus the support depth (supportDepthMeters,
//   else deckVerticalOffsetMeters, else the native 0.5 m of mgr+0x948).

#include "builder/roads/network_model.h"

#include <array>
#include <cstdint>
#include <optional>
#include <span>
#include <utility>
#include <vector>

namespace wo_infrastructure::builder::road_builder::structure_plan {

// ---------------------------------------------------------------- constants

inline constexpr std::uint32_t CurrentPlanRule = 1;              // Structure::planRule; 0 = imported
inline constexpr std::uint32_t ImportedPlanRule = 0;
inline constexpr float StretchedPillarExtraScale = 3.0f;         // seg +0x130 mode (R31)
inline constexpr float DefaultSupportDepthMeters = 0.5f;         // mgr+0x948 default
inline constexpr float DefaultMaximumEndHeightMeters = 35.0f;    // native +0xF90 clamp
inline constexpr float HeightToleranceMeters = 0.001f;

// The planner's rule values (config/infrastructure/builder_constants.ini, builder_constants.h), read once per planning
// call. No value has a default here: a missing key makes the call refuse `builder_constant_missing`.
struct PlannerConstants final {
    float waterLevelMeters{};                        // WATER_LEVEL: terrain below it is water (free elevated end test)
    float freeElevatedMeters{};                      // STRUCTURE_FREE_ELEVATED_HEIGHT: planner rule 11 / native 0x45A
    float pillarFootFloorMeters{};                   // PILLAR_FOOT_FLOOR: planner rule 5, 140552090:9021-9031
    std::uint32_t maximumStackPieces{};              // PILLAR_STACK_LIMIT: planner rule 6
    float moveStepMeters{};                          // PILLAR_MOVE_STEP: planner rule 4
    float moveWindowFactor{};                        // PILLAR_MOVE_WINDOW_FACTOR: the window is this x the pillar distance
    float minimumStationSeparationMeters{};          // PILLAR_MIN_SEPARATION
    float curvedSectionStretch{};                    // BRIDGE_CURVED_SECTION_STRETCH: 140562DF8 :8804
    std::int32_t penultimatePillarCountdown{};       // BRIDGE_CURVED_PENULTIMATE_PILLAR_COUNTDOWN
};
// nullopt: a key is missing (the helper reported it); the caller refuses with constants::MissingToken.
[[nodiscard]] std::optional<PlannerConstants> LoadPlannerConstants() noexcept;
// Native probe radii used when the pillar mesh bounds are unknown (rule 3).
inline constexpr float NativeRoadPillarRadiusMeters = 5.0f;
inline constexpr float NativeFootpathPillarRadiusMeters = 2.0f;
inline constexpr float NativeCurvedPillarRadiusMeters = 3.0f;

// Text ids and native classes (+0x318 / +0x31C), §3.3.3.
inline constexpr std::uint32_t TextPillarBlocked = 0x481;        // class 6
inline constexpr std::uint32_t TextUnsupported = 0x45A;          // class 3
inline constexpr std::uint32_t TextBuildingInWay = 0x455;        // class 6
inline constexpr std::uint32_t TextBridgeMinHeight = 9400005;    // proposed custom string
inline constexpr std::uint32_t TextDefinitionMissing = 9400003;

// Reason tokens (the `builder refused: reason=` census).
inline constexpr const char* ReasonStructureSupport = "structure_support";
inline constexpr const char* ReasonBuildingFootprint = "building_footprint";  // 2D 0x455; name not fixed by the plan
inline constexpr const char* ReasonBuildingClearance = "building_clearance";
inline constexpr const char* ReasonBridgeMinHeight = "bridge_min_height";
inline constexpr const char* ReasonConnectorOccupied = "connector_occupied";
inline constexpr const char* ReasonDefinitionMissing = "definition_missing";
inline constexpr const char* ReasonInvalidInput = "invalid_input";           // internal, never user-facing

// ---------------------------------------------------------------- families

// Whether the deck of a family's bridge is the chord between its end heights: the family's `<FAMILY>_BRIDGE_CHORD_DECK`
// switch (roads 0, rails 1, footpaths 4, conveyors 6, industrial pipes 7, heating 0xE, water and sewage 0x10). The
// other families (2, 3, 5, 8, 9, 0xB-0xD, 0xF) follow the terrain, take no end height and never have a free elevated
// end (§3.3.1, §3.11): false. nullopt: the family's key is missing (reported).
[[nodiscard]] std::optional<bool> HasChordDeck(std::int32_t manager) noexcept;

// ---------------------------------------------------------------- registry mirror

struct MeshBounds final {                 // wo_infrastructure::registry::MeshLocalBounds (model-local metres)
    Vec3 minimum;
    Vec3 maximum;
};

struct SampleCadence final {              // StructureInputs::SampleCadence (sample counts)
    std::uint32_t initialCountdown{};
    std::uint32_t resetCountdown{};
};

// One definition's planner inputs. Field names follow StructureProperties
// (pillar*, deck*, meshWidthFactor, maximumEndHeightMeters, minHeight,
// overBuildingsAllowed) and StructureInputs (the rest).
struct StructureInputs final {
    // StructureProperties
    std::optional<float> pillarDistanceMeters;        // $PILLAR_DISTANCE
    // Martijn 2026-11-11: a span between two buildings draws no pillars of its own (the player builds them as
    // buildings); inside tracks (StructureRequest::insideTrack) keep theirs. $PILLARS_INSIDE_BUILDINGS_ONLY.
    bool pillarsInsideBuildingsOnly{};
    std::optional<float> maxSpanLengthMeters;         // $MAX_SPAN_LENGTH, 3D course length (builder rule, not the planner's)
    std::optional<float> pillarSpacingMeters;         // $PILLAR_SPACING
    std::optional<float> pillarEndClearanceMeters;    // $PILLAR_END_CLEARANCE
    std::optional<float> deckVerticalOffsetMeters;    // $DECK_VERTICAL_OFFSET
    std::optional<float> meshWidthFactor;             // $MESH_WIDTH_FACTOR
    float maximumEndHeightMeters{DefaultMaximumEndHeightMeters};  // $MAX_END_HEIGHT
    float minHeight{};                                // $MIN_HEIGHT; 0 = none
    bool overBuildingsAllowed{};                      // $OVER_BUILDINGS_ALLOWED
    // StructureInputs
    std::optional<float> primarySpanLengthMeters;
    std::optional<float> supportDepthMeters;
    std::optional<SampleCadence> pillarSampleCadence;
    bool nativeConditionalEndExclusion{};
    float nativeConditionalEndExclusionMeters{};
    float nativeObstructionRetryMeters{};
    bool curvedAlignment{};
    bool allowSplitAndMerge{};
    bool hasEndPiece{true};                           // StructureInputs::secondary != null
    // PlacementLimits
    std::optional<float> placementClearanceMeters;    // $PLACEMENT_CLEARANCE
    // GetMeshBounds
    std::optional<MeshBounds> pillarBounds;           // StructureInputs::pillar
    std::optional<MeshBounds> primaryBounds;          // StructureInputs::primary (deck underside = minimum.y)
    std::optional<MeshBounds> secondaryBounds;        // StructureInputs::secondary (curved sections: its Z extent)
    // One stretched pillar piece (segment +0x130): the conveyor transport family's CONVEYOR_AGGREGATE/BULK_SINGLE_PILLAR
    // switch, decided by structure_world::DefinitionOf; rail and every other family write none.
    bool stretchedPillars{};
    // GetStructureInputs trackVerticalOffsetMeters ($TRACK_VERTICAL_OFFSET of a rail bridge); 0 for every other family.
    // structure_records adds it to the Y of every deck record.
    float trackVerticalOffsetMeters{};
    // The registry's chord grade limit in percent ($BRIDGE_MAXIMUM_GRADE / PlacementLimits::maximumEndpointSlopePercent);
    // 0 = unknown. Only the level landings read it (they shrink to keep the remaining chord within it).
    float maximumGradePercent{};
};

// ---------------------------------------------------------------- world snapshot

// Raw terrain heightmap (C3D_TERRAIN), read directly by the structure rules
// (§3.14): pillar feet and the water test. Never the ground query.
class TerrainSource {
public:
    virtual ~TerrainSource() = default;
    [[nodiscard]] virtual float TerrainHeight(float x, float z) const noexcept = 0;
};

enum class ObstacleSource : std::uint8_t { World = 0, ChangeSet = 1 };

// The corridor of a road, footpath, rail, pipe or conveyor (planner rule 3,
// first two bullets), with that segment's own half width.
struct CorridorObstacle final {
    std::uint64_t id{};                    // diagnostics only
    std::int32_t manager{-1};
    ObstacleSource source{ObstacleSource::World};
    std::vector<Vec3> samples;             // centreline with Y
    float halfWidthMeters{};
    float heightAboveMeters{};             // vertical extent above the sample Y
};

// A building's world box (R68: fragment +0x20..+0x37, axis-aligned).
struct BuildingObstacle final {
    std::uint64_t building{};              // stable building identity (R20)
    float minX{}, minZ{}, maxX{}, maxZ{};
    float baseY{};
    float topY{};                          // fragment +0x30
};

struct ObstacleSnapshot final {
    std::vector<CorridorObstacle> corridors;
    std::vector<BuildingObstacle> buildings;
};

// ---------------------------------------------------------------- request

enum class PlanMode : std::uint8_t {
    Place = 0,        // new placement, or an edit that re-plans this bridge's own pillars
    Convert = 1,      // OD-23: re-plan under the new definition; course kept, ends never raised
    Regenerate = 2,   // stored stations kept (split halves, run-end change, import, neighbour regeneration)
    PostRemoval = 3,  // Regenerate plus an end pillar at each new free elevated end where placeable
};

enum class EndKind : std::uint8_t {
    Free = 0,                 // DeadEnd free point (also an end whose building was demolished)
    NetworkPiece = 1,         // a ground piece, junction, parallel reference or a deck station of another bridge
    StructureContinuation = 2,  // end to end with another bridge piece of the same run: not a run end
    BuildingConnector = 3,    // bound to a live, free building connector record (DM-33)
};

struct EndAttachment final {
    EndKind kind{EndKind::Free};
    float groundSurfaceY{};                // ground-query base at the end (water raised, never below 0)
    std::optional<float> requestedHeightMeters;  // Free, Place: player-set h; nullopt = new placement
    float attachedY{};                     // NetworkPiece / StructureContinuation: the piece's end Y;
                                           // BuildingConnector: connector record Y (+0x0C)
    bool connectorOccupied{};              // BuildingConnector end point already carries a piece (rule 14)
    std::uint64_t building{};              // BuildingConnector: excluded from managed rule 11
    std::uint32_t connector{};
    // StructureContinuation: distance from the joint back to the neighbour's
    // nearest stored station (0 = a pillar at the joint); continues the spacing.
    std::optional<float> neighbourStationBackMeters;
    bool newFreeEnd{};                     // PostRemoval: this free end was created by the removal
    // Level landing (user 2026-11-13: the junction on a bridge must be flat): Place mode, chord deck, 0 = none. Every
    // sample within this many metres of the end (plan stations) takes the end's resolved height and the chord runs from
    // the landing's inner boundary. Ignored where a StationZone already covers this end; shrunk (down to 0) when the
    // remaining chord would exceed StructureInputs::maximumGradePercent. Never a refusal.
    float levelLandingMeters{};
};

// A blocked interval on the bridge itself: a junction cut-back zone, a
// lane-merge contact zone or a ramp's merge part (planner rules 3 and 8).
struct StationZone final {
    float fromMeters{};
    float toMeters{};
    // The host's own deck and pillars carry this stretch (a lane-merge contact zone: the ramp is a widening of the host,
    // user 2026-10-27). A regular or stored station inside it is dropped instead of moved out or refused (rules 3/4).
    // Junction cut-back zones stay uncarried: a pillar there moves out.
    bool carried{};
};

// A rail switch node on this bridge (planner rule 12, DM-32).
struct SwitchNode final {
    float stationMeters{};
    std::vector<Vec3> divergingSamples;    // the diverging track from the node outward
    float divergingHalfWidthMeters{};
};

struct StructureCourse final {
    std::vector<Vec3> samples;             // native samples A -> B (Place: Y replaced by the chord)
    float halfWidthMeters{};               // registry RoadProfileView::halfWidthMeters (before meshWidthFactor)
};

struct StructureRequest final {
    std::uint64_t key{};                   // road key or ChangeSet temp key (ordering, diagnostics)
    std::int32_t manager{-1};
    PlanMode mode{PlanMode::Place};
    StructureCourse course;
    std::optional<StructureInputs> inputs; // nullopt = GetStructureInputs found no definition
    std::array<EndAttachment, 2> ends{};   // [A, B]
    float familyHeightOffsetMeters{};      // the definition's registry height offset (registry_authority::CourseOf)
    std::vector<StationZone> zones;
    std::vector<SwitchNode> switches;
    std::vector<float> storedStations;     // Regenerate / PostRemoval
    // True only for a building's inside track (rail_structure_emit SelectInsideBridge): it keeps its pillars even when
    // the definition draws none on spans (pillarsInsideBuildingsOnly).
    bool insideTrack{};
    // Place / Convert: explicit plan-view regular pillar stations (metres from A) replacing planner rule 1's
    // cadence; rule 2 clearance and rules 3/4 (shift, refusal) still apply. A bridged roundabout ring piece
    // asks for one at its arc midpoint (user 2026-10-20).
    std::vector<float> regularStations;
    std::uint32_t storedPlanRule{CurrentPlanRule};
};

// ---------------------------------------------------------------- plan

enum class PillarRole : std::uint8_t { Regular = 0, EndPillar = 1, SwitchSupport = 2, Stored = 3 };
enum class DeckRole : std::uint8_t { Primary = 0, End = 1, Section = 2 };
enum class RecordKind : std::uint8_t { DeckPrimary = 0, DeckEnd = 1, DeckSection = 2, PillarPiece = 3 };

struct Refusal final {
    const char* reason{};                  // static token
    std::uint32_t textId{};
    std::int32_t nativeClass{-1};
    std::uint32_t managedRule{};           // §3.3.3 managed rule (0 = internal)
    std::uint32_t plannerRule{};           // §3.3.3 planner rule (0 = none)
    float stationMeters{-1.0f};
    std::uint64_t obstacle{};              // corridor id or building identity
};

struct ResolvedEnd final {
    EndKind kind{EndKind::Free};
    float y{};                             // end sample Y
    float heightMeters{};                  // h = y - base - family offset
    bool exempt{};                         // DM-33 building-connection exemption
    bool runEnd{};                         // not a StructureContinuation
    bool freeElevated{};
    bool endPillar{};
    bool endPillarSkipped{};               // PostRemoval / imported: no end pillar here, logged
    float clearanceMeters{};               // planner rule 2 clearance applied at this end
};

struct PillarPlan final {
    float stationMeters{};
    PillarRole role{PillarRole::Regular};
    Vec3 deckPoint;                        // course point at the station (deck Y)
    Vec3 tangent;                          // horizontal unit, A -> B
    float footY{};                         // max(terrain, -1 m)
    float topY{};                          // deck Y - support depth
    float pieceHeightMeters{};             // 0 = unknown bounds
    std::uint32_t pieceCount{};            // tag-1 records of this stack
    bool reachesFoot{true};                // false when the 30-piece cap stopped it
    bool stretched{};
    float stretchScale{1.0f};
    float movedByMeters{};                 // planner rule 4 offset from the candidate
};

struct DeckSpan final {
    float fromMeters{};
    float toMeters{};
    DeckRole role{DeckRole::Primary};
    float scaleAlong{1.0f};                // length / mesh length (1 when unknown)
};

struct RecordRef final {                   // one native 0xD0 record, in native order
    std::uint8_t tag{};                    // 0 deck/end/section, 1 pillar piece
    RecordKind kind{RecordKind::DeckPrimary};
    std::uint32_t index{};                 // into spans or pillars
    std::uint32_t piece{};                 // stack piece, top first
};

struct StructurePlan final {
    std::uint64_t key{};
    bool valid{};
    std::optional<Refusal> refusal;
    std::uint32_t planRule{CurrentPlanRule};
    std::vector<Vec3> deckSamples;         // the course with the planned deck Y
    std::array<ResolvedEnd, 2> ends{};
    std::vector<PillarPlan> pillars;       // ascending station
    std::vector<DeckSpan> spans;           // ascending station
    std::vector<RecordRef> records;        // native order (§3.5.7 Order)
    // Census (`builder structure:` / `builder bridge heights:`).
    std::uint32_t movedStations{};
    // Regular stations left out: no free position within the rule-4 window (Martijn 2026-11-13 "skip blocked pillars").
    std::uint32_t skippedStations{};
    std::uint32_t endPillars{};
    std::uint32_t overBuildings{};
    std::uint32_t switches{};
    bool supportRuleEvaluated{};           // planner rule 7 ran (false for the I23 exceptions)
    std::uint64_t fingerprint{};           // PlanFingerprint

    [[nodiscard]] std::vector<float> Stations() const;
};

// ---------------------------------------------------------------- API

// One structure against the world. Never throws except std::bad_alloc.
[[nodiscard]] StructurePlan PlanStructure(const StructureRequest& request,
    const ObstacleSnapshot& world, const TerrainSource& terrain);

// Planner rules 1 and 2 over the course of `request` (the explicit regularStations, else the definition's pillar
// distance, cadence or span; then the end clearance), in any mode and without any obstacle test: the regular stations of
// a bridge whose pillars are drawn rather than planned (a building's inside track, user 2026-11-10). Empty when the
// request cannot be prepared.
[[nodiscard]] std::vector<float> RegularStations(const StructureRequest& request, const TerrainSource& terrain) noexcept;

// All structures of one ChangeSet together (§3.3.2): each plan also avoids
// the other requests' decks and the ChangeSet's own ground roads
// (changeSetRoads). Results in request order.
[[nodiscard]] std::vector<StructurePlan> PlanChangeSetStructures(std::span<const StructureRequest> requests,
    std::span<const CorridorObstacle> changeSetRoads, const ObstacleSnapshot& world,
    const TerrainSource& terrain);

// P9-P (P9P_CONTRACT.md §1.3; PLAN §3.17, OD-22, planner rules 10/11, DM-29): one structure per
// copy of a parallel gesture, pillar rows aligned across the copies. requests[i] is copy i; a drawn
// station s maps to copy station (reversed ? length_i - s*drawnScale : s*drawnScale). Each plan also
// avoids the other copies' decks (as PlanChangeSetStructures). A single request gives PlanStructure's
// plan. Never throws except std::bad_alloc.
struct ParallelCopyRequest final {
    StructureRequest request;
    float drawnScale{1.0f};
    bool reversed{};
};
struct ParallelPlans final {
    std::vector<StructurePlan> plans;          // request order; empty on refusal
    std::optional<Refusal> refusal;            // 0x481 managed rule 8, or a copy's own planner refusal
    std::uint32_t failedCopy{UINT32_MAX};
    std::uint32_t rows{};                      // aligned interior rows
    std::uint32_t movedRows{};
    std::uint32_t skippedRows{};               // rows no copy could place within the window (left out)
};
[[nodiscard]] ParallelPlans PlanParallelStructures(std::span<const ParallelCopyRequest> requests,
    float drawnLengthMeters, const ObstacleSnapshot& world, const TerrainSource& terrain);

// Deck Y of every sample for Place mode (the chord, DM-30); the input
// samples elsewhere. Exposed for the readout (§3.16).
struct DeckProfile final {
    std::vector<Vec3> samples;
    std::array<ResolvedEnd, 2> ends{};
    std::optional<Refusal> refusal;
    // EndAttachment::levelLandingMeters per end: asked for (finite, > 0, no zone at that end) and applied after the grade
    // guard and the span cap; applied < requested means the landing was shrunk. All 0 without a landing.
    std::array<float, 2> landingRequestedMeters{};
    std::array<float, 2> landingMeters{};
};
[[nodiscard]] DeckProfile ResolveDeckProfile(const StructureRequest& request, const TerrainSource& terrain);

// Split carry-over of stored stations (§3.3.6): [0, s] stays on R, (s, L]
// moves to R' at station - s. Exposed for decision_store.cpp.
[[nodiscard]] std::pair<std::vector<float>, std::vector<float>> SplitStations(
    std::span<const float> stations, float splitStation);

// Decision record for the store (Structure in network_model.h).
[[nodiscard]] Structure ToStructureDecision(const StructurePlan& plan);

// Stable hash over stations, roles, stacks, spans and record order.
[[nodiscard]] std::uint64_t PlanFingerprint(const StructurePlan& plan) noexcept;

}  // namespace wo_infrastructure::builder::road_builder::structure_plan
