#pragma once

#include "builder/junctions/managed_junction.h"
#include "builder/roads/road_geometry_probe.h"
#include <array>
#include <cstddef>
#include <cstdint>
#include <limits>
#include <cmath>
#include <optional>
#include <span>

namespace wo_infrastructure::builder::segment_ownership {
struct ManagedJunctionApproachSurface;

// Registry outer lines are inset by their own width; internal boundary lines
// sit exactly on the lane edge. Match that authored band, not a fixed epsilon.
[[nodiscard]] inline bool IsManagedRoadEdgeLine(float center, float width, float edge) noexcept {
    return width > 0 && std::abs(center-edge) <= width + 0.0001f;
}

// Distances belong to the original road's horizontal sample sequence. They
// are derived render stations, never inserted into native/managed samples.
struct ManagedRoadCut final {
    ManagedJunctionId junctionId{};
    ManagedJunctionApproachId approachId{};
    std::uint32_t definitionLaneIndex{NoLaneIndex};
    float beginMeters{};
    float endMeters{};
    float minimumLateral{-std::numeric_limits<float>::infinity()};
    float maximumLateral{std::numeric_limits<float>::infinity()};
    float longitudinalPerLateral{};
    bool receivingOpening{};
    float halfWidthPerLateral{};
    float halfWidthLateralOrigin{};
    // Physical receiving frame, used by native bridge side nodes. A centred
    // single lane has no authored offset to establish a left/right convention.
    ManagedFloat3 receivingOrigin{}, receivingLateral{};
    // Lane-merge branch trim over the taper overlap: also covers the bridge
    // end cap (negative / past-the-end stations, ExtendBridgeSurface) and the
    // native bridge deck pieces (structure spans) inside the overlap.
    bool laneMergeTrim{};
    // Lane-merge branch trim with a known host frame: receivingOrigin /
    // receivingLateral are then the host centreline point at the join and the
    // unit lateral toward the branch, and the edges are the host's pavement
    // and driving edges on that side. Native pieces inside the trim are kept
    // where they stand clear of the host (IsManagedLaneMergeTrimmedBridgePiece
    // with content); without it every native piece in range is hidden.
    bool laneMergeHostFrame{};
    float hostPavementEdgeMeters{};
    float hostDrivingEdgeMeters{};
    // Lane-merge host railing opening on an interior (unsplit) host: the
    // station where the opening starts (join + laneMergeRailingBeginMeters,
    // no_split G1). NaN on every other cut, split-hub hosts included.
    float laneMergeJoinMeters{std::numeric_limits<float>::quiet_NaN()};
};

// A shared end plane for an ordinary continuation. Only CPU vertices at the
// original endpoint station move; no junction surface, cut or extra UV span.
struct ManagedRoadSeam final {
    ManagedEndpointSide side{ManagedEndpointSide::External};
    float stationMeters{};
    ManagedFloat3 sourceCenter;
    ManagedFloat3 sourceLateral;
    ManagedFloat3 sharedCenter;
    ManagedFloat3 sharedMiter;
    [[nodiscard]] bool operator==(const ManagedRoadSeam& other) const noexcept;
};

[[nodiscard]] bool BuildManagedRoadSeams(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId, const ManagedSegmentContent& content,
    std::vector<ManagedRoadSeam>& output) noexcept;

// On failure output is unchanged and changed is false. UVs, indices, material,
// texture phase and layer height relative to the profile are preserved.
[[nodiscard]] bool ApplyManagedRoadSeams(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedRoadSeam> seams, geometry_probe::RoadProbeLayer& output,
    bool& changed) noexcept;

// An interior arm (InteriorBefore/After) whose station is out of range for
// this content is skipped and counted in skippedInteriorArms (no_split G3);
// any other invalid arm still fails the whole road.
[[nodiscard]] bool BuildManagedRoadCuts(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId, const ManagedSegmentContent& content,
    std::vector<ManagedRoadCut>& output, std::size_t* skippedInteriorArms = nullptr) noexcept;

// Preserve receiving carriageways and internal lines. Cut only the connected
// outer edge, roadside surfaces, and a permitted opposite-arm divider opening.
[[nodiscard]] bool BuildManagedRoadRenderCuts(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId, const ManagedSegmentContent& content,
    geometry_probe::RoadProbeLayerKind kind,
    std::vector<ManagedRoadCut>& output) noexcept;

// Repeatables use their placement station and lateral position; roadside and
// centre openings have independent eligibility. Bridge side walls follow
// ClassifyLaneMergeRailingPiece: true only for Remove (a Trim keeps the piece).
[[nodiscard]] bool IsManagedRoadObjectCut(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, std::span<const ManagedRoadCut> cuts) noexcept;

// Native bridge pieces (deck spans, imported side walls) of a lane-merge
// branch whose span centre lies inside the taper overlap trim. They would
// otherwise show a bare deck over the host road once the branch sidewalks
// are trimmed there. Other pieces keep their existing policy.
[[nodiscard]] bool IsManagedLaneMergeTrimmedBridgePiece(
    const ManagedRepeatedObject& object, std::span<const ManagedRoadCut> cuts) noexcept;
// Runtime form: a native piece without a measured span is judged by the
// station of its node origin (extrapolated past the road ends). With the host
// frame on the trim (laneMergeHostFrame), only what stands between the branch
// and the host goes: the inner side wall (host side of the branch centreline),
// an outer wall standing on the host carriageway, deck spans and pillars whose
// origin lies inside the host pavement, and native accessories (end barriers,
// lamps) in range. The outer wall and the structure clear of the host stay.
// A deck span with a native frame is judged by its footprint instead
// (ClassifyLaneMergeDeck): true only for Hide, false for Keep and Narrow.
[[nodiscard]] bool IsManagedLaneMergeTrimmedBridgePiece(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, std::span<const ManagedRoadCut> cuts) noexcept;

// Lane-merge deck footprint (bridge_D A2). The clamp E is the host pavement
// edge plus ROAD_MERGE_DECK_NARROW_OFFSET; whether the host slab edge fits better is open.
enum class ManagedLaneMergeDeckTrimKind : std::uint8_t { Keep, Hide, Narrow };
// Narrow keeps the local X range [xMin, xMax] of the piece's native frame.
struct ManagedLaneMergeDeckTrim final {
    ManagedLaneMergeDeckTrimKind kind{ManagedLaneMergeDeckTrimKind::Keep};
    float xMin{}, xMax{};
};
// Every branch trim cut (laneMergeTrim) with a host frame whose station range
// [begin-5, end+5] overlaps the deck's span is solved in the deck's frame:
// lateral(x, z) = E at local minZ and maxZ, the innermost solution bounds the
// kept X range on the branch side, and several cuts intersect their ranges.
// Kept lateral width < 0.25 m -> Hide; the whole box -> Keep. A cut whose
// lateral is not along the deck's X (|g| < 0.5|X|), a trim without a host
// frame, and any object that is not a framed deck span (no nativeFrame,
// pillars, walls, accessories) keep the origin rule of
// IsManagedLaneMergeTrimmedBridgePiece (Hide or Keep, never Narrow).
[[nodiscard]] ManagedLaneMergeDeckTrim ClassifyLaneMergeDeck(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, std::span<const ManagedRoadCut> cuts) noexcept;

// Exact host railing opening (lead default, bridge_critic U3). A side wall
// with a native frame, cut by lane-merge railing openings (finite
// laneMergeJoinMeters), keeps the parts of its local Z range outside the
// openings: Trim with one or two kept intervals; parts shorter than 0.25 m
// are dropped, nothing kept -> Remove. Any other overlapping opening, or a
// wall without a native frame, keeps the any-overlap rule (Remove). No
// overlapping opening -> Keep. More than two kept parts -> Remove.
enum class ManagedRailingTrimKind : std::uint8_t { Keep, Remove, Trim };
struct ManagedRailingTrim final {
    ManagedRailingTrimKind kind{ManagedRailingTrimKind::Keep};
    std::uint8_t count{};
    std::array<std::array<float,2>,2> keep{};  // local Z [lo, hi], ascending
};
[[nodiscard]] ManagedRailingTrim ClassifyLaneMergeRailingPiece(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, std::span<const ManagedRoadCut> railingCuts) noexcept;
// World origin of a bridge piece: the import-time native origin, else
// worldPosition for side walls and managed placements. A cloned native
// deck/pillar/accessory node without a recorded origin has none
// (its worldPosition was never written).
[[nodiscard]] std::optional<ManagedFloat3> ManagedBridgePieceOrigin(
    const ManagedRepeatedObject& object) noexcept;
// Station of a piece's node origin along the road centreline, extrapolated
// past either end (bridge end pieces overhang the axis).
[[nodiscard]] std::optional<float> ManagedBridgePieceStation(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object) noexcept;

[[nodiscard]] bool BuildManagedRoadObjectCuts(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId, const ManagedSegmentContent& content,
    std::vector<ManagedRoadCut>& output) noexcept;

// Only actual ramp branches open receiving bridge sides. Reuses the existing
// physical opening policy, independently of traffic direction or permissions.
// Lane-merge contacts continued across through nodes add their host ranges
// (never a branch trim: those are receiving openings too, bridge_critic K5).
[[nodiscard]] bool BuildManagedBridgeRailingCuts(const ManagedJunctionNetwork& network,
    WorldSegmentId segmentId, const ManagedSegmentContent& content,
    std::span<const WorldSegmentId> rampSegments, std::vector<ManagedRoadCut>& output) noexcept;

// Preserve original quad interpolation, UV phase and winding. Multiple cuts
// produce ordered non-junction ranges, including cuts inside a dashed stripe.
// An empty result is valid when the junction owns the whole layer.
[[nodiscard]] bool CutManagedRoadLayer(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedRoadCut> cuts, geometry_probe::RoadProbeLayer& output) noexcept;

// Receiving edge lines follow the generated mouth, including either half of
// a split receiver. Other cuts and internal markings retain their policy.
[[nodiscard]] bool AlignManagedRoadLineCuts(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedJunctionApproachSurface> surfaces,
    std::span<const ManagedRoadCut> cuts, std::vector<ManagedRoadCut>& output) noexcept;

// Suppress an edge stripe covered by another incident paved surface. Accepts
// either UV direction and preserves the original stripe phase and quad data.
[[nodiscard]] bool ClipManagedRoadLinePaving(const geometry_probe::RoadProbeLayer& source,
    std::span<const ManagedFloat3> triangles, geometry_probe::RoadProbeLayer& output) noexcept;
[[nodiscard]] bool ManagedSpanTouchesPaving(ManagedFloat3 a, ManagedFloat3 b,
    std::span<const ManagedFloat3> triangles, float margin) noexcept;
[[nodiscard]] bool ManagedBridgeSideTouchesPaving(const ManagedSegmentContent& content,
    const ManagedRepeatedObject& object, std::span<const ManagedFloat3> triangles) noexcept;

}  // namespace wo_infrastructure::builder::segment_ownership
