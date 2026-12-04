#pragma once
#include "rendering/c3d_geometry_runtime.h"
#include "builder/junctions/managed_junction_geometry.h"
#include "router/network/managed_traffic_graph.h"
#include "builder/core/registry.h"
#include <array>
#include <cstdint>
#include <optional>
#include <span>
#include <unordered_map>
#include <utility>
#include <vector>
namespace wo_infrastructure::rendering::road_markings
{
using namespace builder::segment_ownership;
enum class Kind
{
    Arrow,
    Crossing,
    Repeated,
    Yield,
    StopLine
};
// Dead-end lane guidance. Markings only: lane connections and movements are
// never changed. With enabled=false Build produces the historical output.
// - An arriving vehicle lane without any vehicle movement gets a merge arrow
//   toward the nearest same-direction lane on that approach that continues;
//   a missing merge material omits only that arrow.
// - Without such a neighbour it gets a transverse lane-end line (stop-line
//   atlas crop) unless a signal stop line already closes it.
// - A departing vehicle lane that no movement feeds gets arrows[1] (straight)
//   just past the junction, showing its travel direction.
// Lane continuations/transitions receive these marks too, never turn arrows.
// A lane-merge ramp lane (merge_arrows) is painted at its clear point, where
// paint on the ramp lane first lies wholly beyond the host driving edge: a
// right-way merge gets its merge arrow there (tip on the clear point), a
// wrong-way ramp its lane-end band. The clear point may lie on a chain piece
// beyond the branch road (ManagedJunctionApproach::laneMergeChain); such paint
// keeps the junction and branch approach ids. Stubs (reachesEnd) and ramps
// without a measured host frame get no ramp paint.
struct LaneGuidance
{
    bool enabled{};
    void *mergeLeft{};
    void *mergeRight{};
    void *laneEnd{};
};
struct Materials
{
    std::array<void *, 8> arrows{};
    void *crossing{};
    void *oneWay{};
    float interval{};
    void *stopLine{};
    LaneGuidance guidance{};
};
struct Decal
{
    Kind kind{};
    WorldSegmentId segment{};
    std::uint32_t lane{};
    ManagedJunctionId junction{};
    void *material{};
    std::vector<c3d_geometry::NativeInfrastructureVertex> vertices;
    ManagedJunctionApproachId approach{};
    // LaneGuidance paint. Reserved against repeats like junction paint, but a
    // guidance arrow does not suppress the rest of its segment's repeated
    // one-way arrows; like every arrow it keeps its own lane clear
    // (DirectionArrowMarkerClearance()). With guidance enabled every arrow
    // of a lane-merge junction (host straight/split arrows and the ramp merge
    // arrow) is guidance, so an unsplit host keeps its other repeats.
    bool guidance{};
};
// Repeated one-way direction arrows are omitted within this distance
// (builder constant ROAD_MARKING_ARROW_MARKER_CLEARANCE) of a
// junction marker arrow (any Kind::Arrow decal, guidance and lane-merge
// arrows included), measured between the two painted symbols along the lane.
// The distance continues across road connections (continuations/transitions)
// into the lanes their movements continue into; other junctions end it.
// nullopt: the constant is missing (reported once); a caller needing it builds no repeats.
[[nodiscard]] std::optional<float> DirectionArrowMarkerClearance() noexcept;
struct CrossingFootprint {
    ManagedJunctionId junction{};
    WorldSegmentId segment{};
    double minimumX{},minimumZ{},maximumX{},maximumZ{};
};
struct BuildScope {
    std::span<const ManagedJunctionId> selectedJunctions;
    std::span<const WorldSegmentId> selectedSegments;
    // Retained paint outside the dirty closure. Crossing contours mask local
    // paint; retained arrows/stop lines also reserve unchanged road footprints.
    // Dirty old paint must be omitted; replacements are appended locally.
    std::span<const Decal> retainedCrossings;
    // Bounds before other crossing masks hide paint. Required for restoring a
    // completely covered crossing when its previous occluder changes/removes.
    std::vector<CrossingFootprint>* crossingFootprints{};
};
// InvalidMovement: a junction movement with a missing port or a non-finite
// centreline (reported by the crossing pass; the junction's other paint stays).
enum class FailureReason { InvalidLane, InvalidMovement, MissingMaterial, Geometry };
struct BuildFailure {
    ManagedJunctionId junction{};
    WorldSegmentId segment{};
    std::uint32_t lane{NoLaneIndex};
    Kind kind{};
    FailureReason reason{};
};
// Optional diagnostics/reference mode for repeated direction paint. Counters
// accumulate across calls; normal callers use indexed sampling without them.
struct RepeatedSamplingWork {
    std::uint64_t preparedLanes{}, preparedSegments{}, rangeComparisons{};
    std::uint64_t visitedSegments{}, endpointSamples{}, endpointSegments{};
};
struct RepeatedSamplingOptions {
    bool denseReference{};
    RepeatedSamplingWork* work{};
};
// Current lanes of the snapshots by (segment, definition lane index). Usable
// adds the graph builder's lane admission: the first snapshot of a road id,
// with content and finite geometry on every non-divider lane; a non-divider
// lane owning its lane id (lowest segment id, then first lane), >= 2 samples,
// finite width > 0, finite speed >= 0 and some capability. Borrows the
// snapshots' content, which must outlive the lookup.
class LaneLookup
{
public:
    LaneLookup() = default;
    explicit LaneLookup(std::span<const ManagedSegmentSnapshot> segments);
    [[nodiscard]] const ManagedLane *Find(WorldSegmentId, std::uint32_t definitionLaneIndex) const noexcept;
    [[nodiscard]] const ManagedLane *Usable(WorldSegmentId, std::uint32_t definitionLaneIndex) const noexcept;

private:
    struct Road
    {
        const ManagedSegmentContent *content{};
        bool admitted{};
    };
    std::unordered_map<WorldSegmentId, Road> roads_;
    std::unordered_map<WorldLaneId, std::pair<WorldSegmentId, const ManagedLane *>> owners_;
};
// Junction paint reads the junction's own movements and the current lanes,
// never the published routing graph (P2): a movement counts for the
// capabilities whose edges the graph builder would publish (its capability
// set, both port lanes present, Usable and carrying the capability; road,
// tram and trolley also need the from port to Enter and the to port to Exit
// by TravelAtSide(current lane direction, approach side), a lane without a
// direction has no vehicle travel; pedestrians ignore travel), and only with
// non-empty supported and allowed categories. Junction-level graph failures
// do not apply: a junction the graph dead-ended keeps its paint.
[[nodiscard]] ManagedLaneCapability MovementCapabilities(const ManagedJunction &, const ManagedJunctionMovement &,
                                                         const LaneLookup &) noexcept;
// Arrow artwork bits of the vehicle movements leaving one port: Left 2,
// Right 4, Continue/Merge/Diverge 1.
unsigned ArrowMask(const ManagedJunction &, ManagedJunctionApproachId, std::uint32_t definitionLaneIndex,
                   const LaneLookup &);
// Material names the runtime resolves for LaneGuidance merge arrows.
inline constexpr const wchar_t *MergeLeftMarking = L"merge_left";
inline constexpr const wchar_t *MergeRightMarking = L"merge_right";
std::vector<float> RepeatStations(const ManagedLane &, float interval);
// Local preview geometry only: no graph build/publication or junction state.
// The caller supplies the $DISABLE_ONE_WAY_ARROWS decision rather than this pure
// geometry layer reading settings; false omits the one-way repeats only.
bool BuildOneWayPreview(WorldSegmentId, const ManagedSegmentContentPtr&, void* material,
    float interval, std::vector<Decal>&,
    const RepeatedSamplingOptions* sampling = nullptr, bool drawOneWayArrows = true) noexcept;
// Local crosswalk preview over an explicitly supplied pedestrian path. Reuses
// production lane clipping, stripe coordinates and surface elevation, without
// inventing junction approaches or changing graph state. The caller owns the
// road-wide permission decision; only vehicle lanes allowing markings are painted.
// Invalid geometry leaves output unchanged. A valid path crossing no lanes is empty.
bool BuildCrossingPreview(const ManagedSegmentSnapshot&, std::span<const ManagedFloat3> path,
    void* material, std::vector<Decal>&) noexcept;
// Lane direction tool drag preview: repeated one-way arrows over the sample
// range [fromSample,toSample] (either order) of each listed definition lane,
// about `interval` metres apart and wholly inside the range. They point in
// `direction` (AToB/BToA, the value the edit will write), not the lane's
// current policy. Pure geometry: no junction state, upload or settings.
bool BuildLaneSpanPreview(const ManagedSegmentSnapshot&, std::span<const std::uint32_t> laneIndices,
    std::uint32_t fromSample, std::uint32_t toSample, ManagedLaneDirection direction,
    void* material, float interval, std::vector<Decal>&) noexcept;
// Uses the same lane-ribbon slope, junction cuts and clipped decal upload
// format as arrows. Texture V may select one row in a larger registered atlas.
bool PrepareLaneMarking(Decal &, const ManagedSegmentSnapshot &, const ManagedLane &,
                        float begin, float end, const ManagedJunctionNetwork &,
                        std::span<const Decal> obstacles, float width,
                        float vMinimum = 0, float vMaximum = 1) noexcept;
// Reserve mandatory paint before uploading automatic repeats. An overlapping
// repeat is omitted as one complete symbol; other decals remain unchanged.
bool SuppressRepeatedOverlaps(std::vector<Decal> &, std::span<const Decal> reserved) noexcept;
// drawOneWayArrows=false suppresses only the repeated one-way direction decals
// produced with Materials::oneWay. Turn arrows, crossings, stop lines, yield
// markings and every other decal are unaffected.
// Repeats skip a segment with any non-guidance junction arrow (lane-merge
// junction arrows are guidance), and elsewhere keep
// DirectionArrowMarkerClearance() from the built and retained
// (scope->retainedCrossings) arrows. No repeat lies between a lane-merge
// ramp's join and its clear point for repeat paint (the taper), on the branch
// road and on its laneMergeChain pieces; a stub ramp has none at all. A scoped
// build re-evaluates only the selected segments: the runtime selects the
// direct neighbours of changed paint, and repeats on roads two or more
// connections away are refreshed by its decision-7 marker-clearance pass
// (marker_clearance_dependents.h), not by this function.
// Turn arrows, dead-end guidance and crossings follow MovementCapabilities, so
// paint never waits for a routing revision.
bool Build(std::span<const ManagedSegmentSnapshot>, const ManagedJunctionNetwork &,
           const Materials &, std::vector<Decal> &,
           const BuildScope* scope = nullptr, std::vector<BuildFailure>* failures = nullptr,
           const RepeatedSamplingOptions* sampling = nullptr, bool drawOneWayArrows = true) noexcept;
} // namespace wo_infrastructure::rendering::road_markings
