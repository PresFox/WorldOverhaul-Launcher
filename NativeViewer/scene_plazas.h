#pragma once
#include <filesystem>

namespace native_viewer {
struct RoadPreviewData;
struct SceneFile;
class TerrainScene;

// Ground roads and paths must already be in the network, so paving can stop at their edges.
void append_scene_plazas(RoadPreviewData& network, const SceneFile& file,
    const std::filesystem::path& mod, const TerrainScene& scene);
}
