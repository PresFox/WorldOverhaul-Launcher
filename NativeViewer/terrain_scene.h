#pragma once
#include "shader_profile.h"
#include "preview_clock.h"
#include "world_light_layout.h"
#include "terrain_preset.h"
#include "flow_settings.h"
#include "fog_policy.h"
#include <cstdint>
#include <memory>
#include <string>
#include <string_view>
#include <span>
#include <array>
#include <optional>
#include <vector>
#include <functional>
#include <filesystem>

struct ID3D11Resource;
namespace updater { class Json; }
namespace native_viewer {
// Default vertical camera field of view. CameraState::fov is expressed in degrees.
inline constexpr float viewer_vertical_fov_radians=0.7853981633974483f;
// 2 atan(tan(45° / 2) / 25), rounded for the scene editor's XML fields.
inline constexpr float camera_min_fov_degrees=1.89844f;
inline constexpr double camera_max_magnification=25.;
inline constexpr float camera_max_fov_degrees=120.f;
inline constexpr float camera_fov_radians(float degrees) noexcept {
    return degrees*0.01745329251994329577f;
}
class EngineHost;
class BillboardLayer;
class SceneGrass;
class SceneAudio;
struct SceneCamera;
class PreviewEffects;
class VehicleMotion;
struct PreviewBogieYaw;
struct FixtureScene;
struct Fixture;
struct FixtureAnchor;
using FixtureHostResolver = std::function<bool(const Fixture&, FixtureAnchor&)>;
struct BillboardState;
struct SceneCitizen;
class EnhancedVisuals;
class NativeShadow;
enum class GamePhase;
struct NativeClockLighting;
struct CameraState {
    float x{-15}, y{10}, z{15}, yaw{2.35619449f}, pitch{-0.12f};
    float fov{45.f};
};
struct EnvironmentState {
    bool terrain{true}, sky{true}, shadows{true};
    std::string weather{"day"};
};
struct WaterState {
    bool enabled{false};
    float level{0};
};
struct SceneVector { float x{},y{},z{}; };
struct BuildingTerrainHit { SceneVector position,normal; };
struct ParticleDepth {
    void* texture{};
    std::uint32_t width{}, height{};
};
struct RayClipRange { float near_distance{},far_distance{}; };
enum class SceneSeason { Grow, Harvest, Winter };
inline constexpr const char* scene_season_name(SceneSeason season) {
    switch (season) {
        case SceneSeason::Grow: return "grow";
        case SceneSeason::Harvest: return "harvest";
        case SceneSeason::Winter: return "winter";
    }
    return "unknown";
}
struct ModelBounds { SceneVector minimum, maximum; };
struct PrimitiveState {
    std::string id, type;
    SceneVector position{}, rotation{}, dimensions{1,1,1};
    std::array<float,4> color{1,1,0,1};
    bool visible{true}, pickable{true}, depth_test{true};
};
struct ModelInstanceState {
    std::string id, model, material;
    // Empty for ordinary props; otherwise grow, harvest and winter MTL paths.
    std::array<std::string,3> seasonal_materials;
    // Euler rotation in radians, applied X then Y then Z.
    SceneVector position{}, rotation{};
    bool mirror_x{};
    ModelShaderProfile shader_profile{ModelShaderProfile::Generic};
    float scale{1};
    // Native NMF node index; -1 draws the whole mesh. Axis scale multiplies
    // the existing uniform scale, preserving ordinary model instances.
    int mesh_part{-1};
    SceneVector axis_scale{1,1,1};
    // Editor snapshots replace their geometry on every cut or transform.
    bool transient_model{};
    // The building editor stages meshes in a private folder, away from their INI.
    std::string building_definition;
    bool static_vehicle{};
    bool guideway_slice{};
    // XML building night skin. An empty mesh path reuses the principal model.
    std::string emissive_model,emissive_material;
    // XML render configurations can have several meshes sharing one lamp list.
    std::string building_id,fixture_era{"default"};
};
struct PickResult {
    std::string kind{"empty"}, id;
    std::optional<SceneVector> position;
    // Visible, non-selectable geometry still blocks hits and can anchor camera orbit.
    std::optional<SceneVector> occluder_position;
};
// Scene ownership is independent of the window/device and of launcher UI.
class TerrainScene {
public:
    TerrainScene(const std::filesystem::path& staging_directory, const EnhancedVisuals& visuals);
    ~TerrainScene();
    TerrainScene(const TerrainScene&) = delete;
    TerrainScene& operator=(const TerrainScene&) = delete;
    void set_terrain_path(std::string logical_path);
    void set_viewport(std::uint32_t width, std::uint32_t height);
    void initialize(EngineHost& host);
    // Scale only the next rendered frame's native bright-pass input.
    void set_capture_adapted_luminance_multiplier(float multiplier);
    void render(float dt, const std::function<void()>& draw_content = {},
                const std::function<void()>& prepare_content = {},
                const std::function<void(unsigned)>& draw_shadow = {},
                const std::function<void()>& draw_before_structures = {}, bool footpath_icon = false,
                const std::function<void(const ParticleDepth&)>& draw_particles = {},
                bool include_photo_lights = false, std::string_view instance_prefix = {});
    // Isolated orthographic model pass for authoring a calibrated transparent plan.
    // Caller controls the square target, camera position, lighting and matte colour.
    void render_model_plan(float world_width, std::uint32_t background);
    NativeShadow* native_shadows() noexcept;
    void prepare_grass();
    void draw_grass(SceneGrass&,BillboardLayer&);
    ID3D11Resource* frame_device_resource() const;
    // Read the just-composed frame on the render thread before another scene update.
    updater::Json capture_lighting() const;
    void set_underground(bool enabled);
    bool underground() const noexcept;
    void* native_camera() const noexcept;
    PreviewClock& playback() noexcept;
    PreviewEffects& effects() noexcept;
    void set_vehicle_motion(std::unique_ptr<VehicleMotion>);
    void clear_vehicle_motion() noexcept;
    bool has_vehicle_motion() const noexcept;
    void sync_vehicle_motion();
    void set_scene_camera(const SceneCamera* camera);
    std::string scene_camera_id() const;
    void append_scene_audio(SceneAudio& audio) const;
    std::span<const char> mix_scene_audio(SceneAudio& audio) const;
    void set_vehicle_sound(const std::string& role,std::optional<float> volume,const std::string& vehicle);
    updater::Json vehicle_motion_status() const;
    updater::Json traffic_status() const;
    std::vector<BillboardState> vehicle_indicators() const;
    void set_citizens(std::span<const SceneCitizen>,const std::filesystem::path& media,
                      const std::filesystem::path& content,SceneSeason season);
    void clear_citizens() noexcept;
    updater::Json citizen_status() const;
    const PreviewTime& preview_time() const noexcept;
    void set_running_gear(float speed_kmh, std::span<const PreviewBogieYaw> bogies);
    void clear_running_gear() noexcept;
    updater::Json running_gear_status() const;
    void* native_terrain() const noexcept;
    void* native_quadtree() const noexcept;
    void* native_lighting() const noexcept;
    void move_camera(float forward, float right, float up, float yaw_delta, float pitch_delta);
    CameraState camera() const noexcept;
    bool audio_zoom() const noexcept { return audio_zoom_; }
    void set_audio_zoom(bool enabled) noexcept { audio_zoom_=enabled; }
    float far_clip() const noexcept;
    void set_camera(const CameraState& state);
    EnvironmentState environment() const;
    void set_environment(const EnvironmentState& state);
    // Optional native depth fog around a protected preview area. Preserved
    // across resize; disabled by default and independent of weather colour.
    void set_preview_fog(const PreviewFogState& state);
    void set_preview_fog(bool enabled,float length,float width);
    PreviewFogState preview_fog() const noexcept;
    // Both setters accept startup state before initialize. Explicit preset
    // selection applies its water default; set_water can then override it.
    TerrainPreset terrain_preset() const noexcept;
    void set_terrain_preset(TerrainPreset preset,float scene_size=1000.f,
                            std::shared_ptr<const SceneHeightmap> heightmap={});
    std::shared_ptr<const SceneHeightmap> scene_heightmap() const;
    float scene_ground(float x,float z) const;
    float terrain_extent() const noexcept;
    // Remember the private bridge editor site across resize and preset changes.
    BridgeAssetTerrain bridge_asset_terrain() const noexcept;
    void set_bridge_asset_terrain(BridgeAssetTerrain site);
    std::optional<RailBridgeTerrain> rail_bridge_terrain() const noexcept;
    void set_rail_bridge_terrain(std::optional<RailBridgeTerrain> site);
    // World-space ray starting on the displayed frame's near plane. A positive
    // horizontal radius in metres also checks the support around the contact.
    std::optional<BuildingTerrainHit> pick_building_terrain(SceneVector origin,SceneVector direction,float radius=0.f) const;
    bool dig_terrain(float screen_x,float screen_y,float radius,float depth);
    bool reset_terrain_edits();
    WaterState water() const noexcept;
    void set_water(const WaterState& state);
    std::function<void()> prepare_flowing_water(const std::optional<FlowSettings>& settings);
    void clear_flowing_water();
    void swap_scene_edits(BuildingTerrainEdits& saved);
    void validate_flowing_water_seek(const PreviewTime& time) const;
    updater::Json flowing_water_status() const;
    void load_model(const std::string& model, const std::string& material,
                    ModelShaderProfile profile = ModelShaderProfile::Generic);
    // Single capture session. The caller owns the one-submaterial C3D material
    // until clear_model_instances(); the returned bounds are in world space.
    ModelBounds place_material_preview_model(const std::filesystem::path& model, void* material, ModelShaderProfile profile);
    ModelShaderProfile model_shader_profile() const noexcept;
    void clear_model();
    void replace_model_instances(const std::vector<ModelInstanceState>& instances);
    void replace_world_lights(FixtureScene scene);
    // Load native resources before changing a scene. Publish once its new hosts are available.
    [[nodiscard]] std::function<void()> prepare_scene_lights(FixtureScene scene);
    void set_fixture_hosts(const std::filesystem::path& mod,FixtureHostResolver resolve);
    void fixture_hosts_changed();
    std::size_t edit_world_lights(const updater::Json& request);
    updater::Json world_light_status() const;
    std::vector<ModelInstanceState> model_instances() const;
    void clear_model_instances();
    void set_season(SceneSeason season);
    SceneSeason season() const noexcept;
    // Call after selecting the native winter technique. Shared by model and
    // surface passes; binds the terrain mask and native winter resources.
    void bind_winter_shader_inputs(void* shader) const;
    std::optional<ModelBounds> model_instances_bounds(std::span<const std::string> ids={}) const;
    std::optional<SceneVector> model_instance_forward(std::string_view id) const;
    void set_flat_ground(bool enabled);
    std::optional<ModelBounds> model_bounds() const;
    std::string model_path() const;
    std::string material_path() const;
    float terrain_height(float x,float z) const;
    SceneVector terrain_normal(float x,float z) const;
    PickResult pick(float x,float y);
    SceneVector view_ray(float x,float y,RayClipRange* clip=nullptr) const;
    void replace_primitives(const std::vector<PrimitiveState>& primitives);
    void add_primitive(const PrimitiveState& primitive);
    void update_primitive(const PrimitiveState& primitive);
    void remove_primitive(const std::string& id);
    std::vector<PrimitiveState> primitives() const;
    void set_daylight(float value);
    float daylight() const;
    const NativeClockLighting& clock_lighting() const noexcept;
    void set_phase(GamePhase phase);
    std::optional<GamePhase> selected_phase() const noexcept;
    void set_time_of_day(float hour);
    float time_of_day() const noexcept;
    SceneVector sun_direction() const;
    void shutdown() noexcept;
private:
    void sample_scene_camera(double seconds);
    CameraState audio_camera() const noexcept;
    bool audio_zoom_{true};
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
