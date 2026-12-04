#pragma once

#include "road_preview.h"
#include "rail_preview_assets.h"

namespace native_viewer {

// The preview supplies the same stored course height used by the track generator,
// before TRACK_VERTICAL_OFFSET. Structure records remain on that course.
void append_rail_structures(RoadPreviewData& result,
    const wo_infrastructure::registry::InfrastructureDefinition& definition,
    const wo_infrastructure::registry::RailClassDefinition& rail_class,
    const RailPreviewAssetLookup& assets, float course_height, float length);

}
