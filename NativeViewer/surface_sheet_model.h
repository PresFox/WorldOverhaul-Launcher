#pragma once
#include "capture_metadata.h"
#include <filesystem>
#include <functional>

namespace native_viewer {
class EngineHost;
class TerrainScene;
class SurfaceSheetImage;

// The mesh uses the full C3D material. The sheet identifies its first submaterial above the views.
updater::Json capture_surface_sheet_model(const std::filesystem::path& model, void* material, ModelShaderProfile profile,
    EngineHost& engine, TerrainScene& scene, const std::function<void(float)>& draw_scene,
    SurfaceSheetImage& sheet);
}
