#pragma once
#include "scene_file.h"
#include "scene_vegetation.h"
#include "road_preview.h"
#include "billboard_layer.h"
#include "../InjectorUpdater/src/json.h"

namespace native_viewer {
struct MixedScene {
    SceneFile file;
    RoadPreviewData network;
    std::vector<ModelInstanceState> buildings;
    std::vector<BillboardState> building_lights;
    SceneGrass grass;
};
MixedScene prepare_mixed_scene(SceneFile file,const std::filesystem::path& game,
                               const std::filesystem::path& content,const TerrainScene& scene);
updater::Json scene_summary(const SceneFile&,const TerrainScene&);
}
