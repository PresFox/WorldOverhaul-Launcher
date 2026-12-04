#pragma once
#include "capture_metadata.h"
#include <filesystem>
#include <functional>

namespace native_viewer {
class EngineHost;
class TerrainScene;
class SurfaceSheetImage;

// Material is the same one-submaterial C3D object used for the source map strip.
updater::Json capture_surface_sheet_model(const std::filesystem::path& model, void* material,
    EngineHost& engine, TerrainScene& scene, const std::function<void(float)>& draw_scene,
    SurfaceSheetImage& sheet);
}
