#pragma once
#include "road_preview.h"
#include "terrain_scene.h"
#include "../InjectorUpdater/src/json.h"
#include <memory>
#include <map>
struct ID3D11Texture2D;
namespace native_viewer {
class EngineHost;
class EnhancedVisuals;
class NativeShadow;
ModelInstanceState road_model_instance(const RoadPreviewAccessory& accessory);
// Managed by C3D for the lifetime of the current viewer device.
struct SheetMaterial {
    void* native{};
    std::array<std::filesystem::path, 3> paths;
    std::array<ID3D11Texture2D*, 3> textures{};
    // Authored diffuse RGBA, specular RGBA, ambient RGBA and specular power.
    std::array<std::wstring, 4> settings;
    updater::Json material_data;
};
class RoadLayer {
public:
    RoadLayer(const std::filesystem::path& staging_directory, const EnhancedVisuals& visuals);
    ~RoadLayer();
    void initialize(EngineHost& host);
    // Releases native resources; CPU layers survive a device/window rebuild.
    void shutdown() noexcept;
    SheetMaterial load_sheet_material(const std::filesystem::path& material, bool model_sheet = false);
    void* load_sheet_line(const std::filesystem::path& texture);
    void replace(const std::vector<RoadPreviewLayer>& layers,
                 const std::map<std::filesystem::path, void*>& loaded_materials = {});
    void clear();
    void draw(NativeShadow* shadows=nullptr,TerrainScene* scene=nullptr);
    void draw_early(NativeShadow* shadows=nullptr,TerrainScene* scene=nullptr);
    void draw_late(NativeShadow* shadows=nullptr,TerrainScene* scene=nullptr);
    const std::vector<RoadPreviewLayer>& layers() const noexcept;
    PickResult pick(SceneVector origin, SceneVector direction, RayClipRange clip) const;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
    void draw_pass(bool before_structures,NativeShadow* shadows,TerrainScene* scene);
};
}
