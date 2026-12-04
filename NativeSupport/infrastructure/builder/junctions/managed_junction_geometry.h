#pragma once

#include "builder/junctions/managed_junction.h"
#include "builder/roads/managed_road_cuts.h"
#include "builder/roads/managed_piece_refit.h"

#include <array>
#include <cstdint>
#include <algorithm>
#include <span>
#include <string>
#include <unordered_map>
#include <utility>
#include <vector>

namespace wo_infrastructure::rendering::junction_priority_visuals { struct Sign; }
namespace wo_infrastructure::rendering::junction_signals { struct Instance; }

namespace wo_infrastructure::builder::segment_ownership {

struct ManagedJunctionRibbon final {
    ManagedJunctionId junctionId{NoManagedJunction};
    ManagedJunctionMovementId movementId{};
    WorldSegmentId sourceSegmentId{};
    std::uint32_t sourceDefinitionLaneIndex{NoLaneIndex};
    WorldSegmentId destinationSegmentId{};
    std::uint32_t destinationDefinitionLaneIndex{NoLaneIndex};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    float widthMeters{};
    std::vector<ManagedFloat3> centerline;
};

struct ManagedJunctionDividerRibbon final {
    ManagedJunctionId junctionId{NoManagedJunction};
    WorldSegmentId sourceSegmentId{};
    std::uint32_t sourceDefinitionLaneIndex{NoLaneIndex};
    WorldSegmentId destinationSegmentId{};
    std::uint32_t destinationDefinitionLaneIndex{NoLaneIndex};
    float widthMeters{};
    std::vector<ManagedFloat3> centerline;
};

// Junction-owned central fill follows approach profiles and movement corridors
// at the same cutback used by the
// movement graph. Rounded samples between approaches form curb/road returns.
struct ManagedJunctionSurface final {
    ManagedJunctionId junctionId{NoManagedJunction};
    WorldSegmentId sourceSegmentId{};
    std::uint32_t sourceDefinitionLaneIndex{NoLaneIndex};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    ManagedFloat3 center;
    // Oriented union contours: positive X/Z area fills, negative area cuts a
    // hole. Preserve winding even when a hole touches an outer contour.
    std::vector<std::vector<ManagedFloat3>> contours;
    // Triangulated native vertices, including generated contour intersections.
    std::vector<ManagedFloat3> boundary;
    // Clockwise triangle list indexing boundary. Junction outlines can be
    // concave, so an averaged-center fan is not a valid general triangulation.
    std::vector<std::uint32_t> triangleIndices;
};

struct ManagedJunctionBounds final {
    ManagedJunctionId junctionId{NoManagedJunction};
    ManagedFloat3 minimum;
    ManagedFloat3 maximum;
};

// Only the added road is replaced. Paired edge samples run from its cutback
// to the receiving lane edge; overlays use the unexpanded lane centreline.
struct ManagedJunctionApproachSurface final {
    ManagedJunctionId junctionId{};
    ManagedJunctionApproachId approachId{};
    WorldSegmentId sourceSegmentId{};
    WorldSegmentId existingSegmentId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    ManagedEndpointSide segmentSide{ManagedEndpointSide::External};
    float cutStation{};
    ManagedLaneCapability capabilities{ManagedLaneCapability::None};
    bool hasContinuation{};
    std::vector<ManagedFloat3> left;
    std::vector<ManagedFloat3> right;
    std::vector<ManagedFloat3> overlayCenterline;
    // Exact receiving strip edge, ordered from left.back() to right.back().
    // Intermediate knots replace the last straight mouth edge on curves.
    std::vector<ManagedFloat3> mouthBoundary;
    // Bridge merge inner-corner paving, a world-space triangle list. The same
    // footprint masks interior edge lines and detached railing pieces.
    std::vector<ManagedFloat3> mergeFillTriangles;
};

struct ManagedJunctionGeometry final {
    std::uint64_t junctionRevision{};
    std::vector<ManagedJunctionRibbon> ribbons;
    std::vector<ManagedJunctionDividerRibbon> dividerRibbons;
    std::vector<ManagedJunctionSurface> surfaces;
    std::vector<ManagedJunctionBounds> bounds;
    std::vector<ManagedJunctionApproachSurface> approachSurfaces;
};

// Interior roles are persisted with the junction, so road ownership does not
// depend on vector order, current width, material pointers or reloaded IDs.
[[nodiscard]] const ManagedJunctionApproach* ExistingJunctionRoad(
    const ManagedJunction& junction) noexcept;
// One approach whose mouth could not be built and was left out of the junction's
// paving (render only: the routing graph and the junction's movements are untouched).
struct ManagedJunctionApproachSkip final {
    ManagedJunctionId junctionId{};
    ManagedJunctionApproachId approachId{};
    WorldSegmentId segmentId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    float x{}, z{};
    std::string reason;
};
// With `skipped` null a failing approach fails the call (the old behaviour). With it, the
// approach's partial output is dropped, the skip is recorded and the other approaches
// keep their surfaces; only junction-level and configuration causes still fail the call.
[[nodiscard]] bool BuildManagedJunctionApproachSurfaces(
    const ManagedJunction& junction,
    std::vector<ManagedJunctionApproachSurface>& output,
    std::span<const ManagedJunctionPolicySegment> segments = {},
    std::vector<ManagedJunctionApproachSkip>* skipped = nullptr) noexcept;

// Rebuild only outer carriageway lines along the approach's curved edge.
// Non-edge/non-owned lines produce an empty layer. Failure leaves output intact.
[[nodiscard]] bool BuildManagedJunctionApproachLine(
    const ManagedJunctionApproachSurface&, const ManagedSegmentContent&,
    const geometry_probe::RoadProbeLayer&, geometry_probe::RoadProbeLayer&) noexcept;

struct ManagedRoadCutLayer final {
    // Immutable replacement meshes may be retained by successive snapshots.
    // One native resource owner survives until the final draw/snapshot releases it.
    std::shared_ptr<const ManagedNativeResource> geometry;
    std::uint32_t elementCount{};
    bool useOriginal{};
};

// A native bridge piece drawn shortened instead of whole (P13 classifiers):
// a narrowed deck span keeps local X [keepLo, keepHi], a trimmed side wall
// local Z (a wall spanning a whole opening has two entries). The object is
// also in excludedObjects, so a refit that fails its self-check draws nothing.
struct ManagedRefitObject final {
    ManagedRepeatedObjectId objectId{};
    ManagedPieceAxis axis{ManagedPieceAxis::X};
    float keepLo{}, keepHi{};
};

struct ManagedRoadCutRenderContent final {
    WorldSegmentId segmentId{};
    ManagedSegmentContentPtr source;
    std::vector<ManagedRoadCut> cuts;
    std::vector<ManagedRoadSeam> seams;
    bool seamOnly{};
    // Aligned with source->renderLayers; even a wholly removed layer retains
    // its slot with zero elements. Uncut resources remain owned by source.
    std::vector<ManagedRoadCutLayer> layers;
    std::vector<ManagedRepeatedObjectId> excludedObjects;
    // Emitted on the game thread through c3d_nodes::EmitClonedRefit.
    std::vector<ManagedRefitObject> refitObjects;
    // Renderer diagnostic only (bridge_critic U4), never used for drawing:
    // the road's computed line cut ranges and the ranges its line layers were
    // actually cut with (bridge edge lines follow the mouth-aligned cuts).
    // Sorted, duplicates removed.
    std::vector<std::array<float, 2>> lineCutRanges;
    std::vector<std::array<float, 2>> appliedLineRanges;
};

struct ManagedJunctionRenderLayer final : ManagedRenderLayer {
    WorldSegmentId ownerSegment{};
    WorldSegmentId otherSegment{};
    ManagedJunctionId junctionId{};
    std::shared_ptr<const void> geometryOwner;
};

struct ManagedJunctionRenderSelection final {
    WorldSegmentId segment{};
    std::int32_t state{-1};
};

// Return selections.size() when this render call contains neither owner.
inline std::size_t SelectManagedJunctionRenderOwner(const ManagedJunctionRenderLayer& layer,
    std::span<const ManagedJunctionRenderSelection> selections) noexcept {
    auto selected = selections.size();
    for (std::size_t i = 0; i < selections.size(); ++i) {
        const auto& value = selections[i];
        if (!value.segment || (value.segment != layer.ownerSegment && value.segment != layer.otherSegment)) continue;
        if (selected == selections.size() || (selections[selected].state <= 0 && value.state > 0)) selected = i;
    }
    return selected;
}

// A render snapshot owns the records; this index only stores their positions.
// Preserve collection order when a batch names both owners of a shared ribbon.
struct ManagedRenderSegmentIndex final {
    std::unordered_map<WorldSegmentId, std::vector<std::size_t>> records;
    void Add(WorldSegmentId segment, std::size_t index) {
        if (segment) records[segment].push_back(index);
    }
    [[nodiscard]] std::vector<std::size_t> Select(
        std::span<const ManagedJunctionRenderSelection> selections) const {
        std::vector<std::size_t> result;
        SelectInto(selections, result);
        return result;
    }
    // Select into a caller-owned buffer, so a per-frame caller keeps its capacity.
    void SelectInto(std::span<const ManagedJunctionRenderSelection> selections, std::vector<std::size_t>& result) const {
        result.clear();
        for (const auto& selection : selections) {
            const auto found = records.find(selection.segment);
            if (found != records.end())
                result.insert(result.end(), found->second.begin(), found->second.end());
        }
        std::sort(result.begin(), result.end());
        result.erase(std::unique(result.begin(), result.end()), result.end());
    }
};

// `find(segment)` gives the segment's position in `selections`, or selections.size() when it is not there.
template <typename Find>
std::size_t SelectManagedJunctionRenderOwnerBy(const ManagedJunctionRenderLayer& layer,
    std::span<const ManagedJunctionRenderSelection> selections, const Find& find) noexcept {
    auto selected = selections.size();
    for (const auto segment : {layer.ownerSegment, layer.otherSegment}) {
        if (!segment) continue;
        const std::size_t index = find(segment);
        if (index >= selections.size()) continue;
        if (selected == selections.size() ||
            (selections[selected].state <= 0 && selections[index].state > 0) ||
            ((selections[selected].state > 0) == (selections[index].state > 0) && index < selected))
            selected = index;
    }
    return selected;
}

using ManagedRenderSelectionIndex = std::unordered_map<WorldSegmentId, std::size_t>;
inline std::size_t SelectManagedJunctionRenderOwner(const ManagedJunctionRenderLayer& layer,
    std::span<const ManagedJunctionRenderSelection> selections,
    const ManagedRenderSelectionIndex& indices) noexcept {
    return SelectManagedJunctionRenderOwnerBy(layer, selections, [&](WorldSegmentId segment) {
        const auto found = indices.find(segment);
        return found == indices.end() ? selections.size() : found->second;
    });
}

struct ManagedJunctionRenderMeshes final {
    std::vector<ManagedJunctionRenderLayer> renderLayers;
    std::vector<ManagedJunctionBounds> bounds;
    std::vector<ManagedRoadCutRenderContent> roadCuts;
};

struct ManagedJunctionRenderContent final {
    std::uint64_t junctionRevision{};
    std::shared_ptr<const ManagedJunctionRenderMeshes> meshes;
    std::shared_ptr<const std::vector<ManagedJunctionRenderLayer>> markings;
    std::shared_ptr<const std::vector<rendering::junction_priority_visuals::Sign>> prioritySigns;
    std::shared_ptr<const std::vector<rendering::junction_signals::Instance>> signalInstances;
    // Pins the registry owning the borrowed marking materials and sign meshes
    // until the last render snapshot has released them.
    std::shared_ptr<const void> markingAssets;
    std::vector<ManagedSegmentContentPtr> markingSources;
};

using ManagedJunctionRenderContentPtr =
    std::shared_ptr<const ManagedJunctionRenderContent>;

// Finishing/retrying surface uploads must preserve the already published paint,
// signs, signals and their resource owners while graph-dependent paint waits.
inline ManagedJunctionRenderContentPtr ReplaceManagedJunctionRenderMeshes(
    const ManagedJunctionRenderContent& published,
    std::shared_ptr<const ManagedJunctionRenderMeshes> meshes) {
    auto next=std::make_shared<ManagedJunctionRenderContent>(published);
    next->meshes=std::move(meshes);
    return next;
}

// Builds one physical corridor for each unordered compatible lane-port pair.
// The corridor copies the movement curve verbatim, so rendering and graph
// traversal cannot independently derive different junction geometry.
// A junction the isolating mode of BuildManagedJunctionGeometry could not draw completely.
// dropped: the whole junction is absent from the output (otherwise it is drawn without the
// listed approaches). benign: dropped only because it has nothing to draw (no surface),
// not a defect. `reason` is a short token; the skipped approaches carry the detail.
struct ManagedJunctionGeometryFailure final {
    ManagedJunctionId junctionId{};
    bool dropped{};
    bool benign{};
    std::string reason;
    std::vector<ManagedJunctionApproachSkip> skippedApproaches;
};

// With `failures` null, any junction that cannot be built fails the call (the old
// behaviour). With it, each junction is built and validated alone: a good junction is
// merged into `output`, a bad one is dropped and recorded, and the call succeeds.
[[nodiscard]] bool BuildManagedJunctionGeometry(
    const ManagedJunctionNetwork& network,
    ManagedJunctionGeometry& output,
    std::span<const ManagedJunctionPolicySegment> segments = {},
    std::vector<ManagedJunctionGeometryFailure>* failures = nullptr) noexcept;

[[nodiscard]] bool ValidateManagedJunctionGeometry(
    const ManagedJunctionGeometry& geometry) noexcept;

[[nodiscard]] bool TriangulateManagedJunctionSurface(
    ManagedJunctionSurface& surface) noexcept;

}  // namespace wo_infrastructure::builder::segment_ownership
