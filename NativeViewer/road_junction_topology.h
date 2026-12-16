#pragma once

#include "road_preview.h"
#include "builder/core/registry.h"
#include "builder/junctions/managed_junction.h"
#include "builder/roads/junction_derivation.h"
#include "builder/roads/road_geometry_probe.h"

#include <memory>
#include <vector>

namespace native_viewer {
inline constexpr std::uint64_t preview_main_road_id=1;
inline constexpr std::uint64_t preview_t_side_road_id=2;
inline constexpr std::uint64_t preview_cross_left_road_id=3;
inline constexpr std::uint64_t preview_cross_right_road_id=4;
inline constexpr std::uint64_t preview_t_junction_id=101;
inline constexpr std::uint64_t preview_cross_junction_id=102;

struct RoadJunctionPiece {
    std::uint64_t id{};
    wo_infrastructure::builder::geometry_probe::RoadGeometryProbeBatch probe;
    std::shared_ptr<wo_infrastructure::builder::segment_ownership::ManagedSegmentContent> content;
};

struct RoadJunctionTopology {
    std::vector<RoadJunctionPiece> pieces;
    wo_infrastructure::builder::segment_ownership::ManagedJunctionNetwork junctions;
    wo_infrastructure::builder::road_builder::NetworkDecisions decisions;
    wo_infrastructure::builder::road_builder::ContentSnapshot source_content;
    wo_infrastructure::builder::road_builder::derivation::DerivedNetwork derived;

    [[nodiscard]] std::vector<wo_infrastructure::builder::segment_ownership::ManagedSegmentSnapshot>
        snapshots() const;
};

// All definitions have already passed the normal catalogue parser and asset
// binding. Material handles are borrowed from that same descriptor generation.
// The caller keeps its builder-constant provider installed throughout this call.
// A failed production derivation/build throws; the caller retains the old scene.
[[nodiscard]] RoadJunctionTopology build_road_junction_topology(
    const wo_infrastructure::registry::InfrastructureDefinition& main,
    const wo_infrastructure::registry::InfrastructureDefinition& t_side,
    const wo_infrastructure::registry::InfrastructureDefinition& cross_side,
    float length=200.0f,std::uint64_t generation=1,bool catalogue_overview=false,
    RoadPreviewScene scene=RoadPreviewScene::Editor);
}
