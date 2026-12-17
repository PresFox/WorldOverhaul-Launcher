#pragma once

#include "road_preview.h"
#include "terrain_preset.h"
#include "rail_preview_assets.h"
#include "rail_preview_course.h"

namespace native_viewer {
struct SceneRailOptions;

// The preview supplies the same stored course height used by the track generator,
// before TRACK_VERTICAL_OFFSET. Structure records remain on that course.
void append_rail_structures(RoadPreviewData& result,
    const wo_infrastructure::registry::InfrastructureDefinition& definition,
    const wo_infrastructure::registry::RailClassDefinition& rail_class,
    const RailPreviewAssetLookup& assets, float course_height, float length,
    const RailPreviewCourse& course, TerrainPreset terrain = TerrainPreset::Flat,
    const SceneRailOptions* scene = nullptr);

}
