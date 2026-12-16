#pragma once
#include "../InjectorUpdater/src/json.h"
#include "shader_profile.h"
#include <filesystem>
#include <functional>
#include <string_view>

namespace native_viewer {
class TerrainScene;
class EngineHost;
struct SceneVector;
inline constexpr std::string_view surface_sheet_era = "mid";
updater::Json vector_json(const SceneVector& v);
updater::Json capture_graphics(const EngineHost& host, void* post, void* terrain,
                               const updater::Json& post_metadata);
void write_capture_json(const std::filesystem::path& path, const updater::Json& value);

updater::Json capture_frame_metadata(const TerrainScene& scene, const std::filesystem::path& image = {});
void record_sheet_frame(updater::Json& frames, const TerrainScene& scene, unsigned row, unsigned column,
                       std::wstring_view pose, const std::filesystem::path& image = {},
                       const updater::Json* streetlights = nullptr, const updater::Json* road_layout = nullptr);
void save_capture_with_metadata(const std::filesystem::path& image, const updater::Json& metadata,
                                const std::function<void()>& save_image);
void save_sheet_with_metadata(const std::filesystem::path& sheet, const updater::Json& material, updater::Json frames,
                              const std::function<void()>& save_images, const std::filesystem::path& model,
                              ModelShaderProfile profile, updater::Json vehicle = updater::Json::Null());
}
