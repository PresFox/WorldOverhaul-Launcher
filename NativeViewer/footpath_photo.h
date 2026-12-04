#pragma once
#include "road_preview.h"
#include "terrain_scene.h"
#include <span>

namespace native_viewer {
struct FootpathPhoto {
    CameraState camera;
    SceneVector section_start,section_end;
};

FootpathPhoto compose_footpath_photo(const ModelBounds& surface,std::span<const RoadPreviewEditTarget> targets,
                                   unsigned viewport_height,unsigned crop_size);
}
