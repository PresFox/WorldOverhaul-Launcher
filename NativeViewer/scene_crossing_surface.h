#pragma once

#include "road_preview.h"

namespace native_viewer {

// Fit two straight, centred ground sections in their own coordinates before
// rotating/translating them. The signed local Z stations meet at a right angle.
void fit_crossing_surface(RoadPreviewData& road, float road_station, RoadPreviewData& rail, float rail_station);

} // namespace native_viewer
