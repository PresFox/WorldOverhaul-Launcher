#pragma once
#include "scene_file.h"
#include "road_preview.h"
#include "../InjectorUpdater/src/json.h"

namespace native_viewer {
struct MixedScene {
    SceneFile file;
    RoadPreviewData network;
    std::vector<ModelInstanceState> buildings;
};
MixedScene prepare_mixed_scene(const std::filesystem::path& file,const std::filesystem::path& game,
                               const std::filesystem::path& content);
updater::Json scene_summary(const SceneFile&,const TerrainScene&);
}
