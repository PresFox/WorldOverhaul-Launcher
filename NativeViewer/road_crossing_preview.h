#pragma once
#include "road_preview.h"
#include "builder/roads/road_geometry_probe.h"
#include <span>

namespace native_viewer {
// Stations are signed local Z positions on the straight preview road. The
// caller supplies permission and an authored crossing DDS; no installed writes.
std::vector<RoadPreviewLayer> build_crossing_preview(
    const wo_infrastructure::registry::RoadDefinitionData& road,
    const wo_infrastructure::builder::geometry_probe::RoadGeometryProbeBatch& geometry,
    std::span<const float> stations, const std::filesystem::path& crossing_texture,
    std::vector<RoadPreviewData::CrossingPoint>* crossing_points = nullptr);

struct RoadDividerPassage {
    std::size_t crossing_index{};
    wo_infrastructure::builder::geometry_probe::RoadProbeLayer surface;
};
// Preview-only pedestrian paving. Uses the production footpath probe with the
// nearest sidewalk material (nearest ordinary lane if there is no sidewalk).
// The caller supplies permitted crossing stations; this grants no vehicle access.
std::vector<RoadDividerPassage> build_divider_passages(
    const wo_infrastructure::registry::RoadDefinitionData& road,
    const wo_infrastructure::builder::geometry_probe::RoadGeometryProbeBatch& geometry,
    std::span<const float> stations);
}
