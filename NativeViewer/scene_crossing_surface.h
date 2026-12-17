#pragma once

#include "road_preview.h"

namespace native_viewer {

// Stations are signed arc lengths from the respective midpoints. The angle
// is the railway tangent minus the road tangent at their intersection.
void fit_crossing_surface(RoadPreviewData& road, float road_station, RoadPreviewData& rail, float rail_station,
                          float road_curve = 0, float rail_curve = 0, float angle_degrees = 90);

} // namespace native_viewer
