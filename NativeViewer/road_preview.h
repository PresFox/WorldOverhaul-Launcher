#pragma once
#include <filesystem>
#include <string>
#include <vector>
#include <cstdint>
#include <array>
#include <map>
#include <memory>
#include <optional>
#include "shader_profile.h"
#include "junction_signal_preview.h"
#include "terrain_preset.h"
namespace wo_infrastructure::registry { struct LaneDefinition; }
namespace wo_infrastructure::builder::geometry_probe { struct RoadProbeLayer; }
namespace native_viewer {
inline constexpr float default_road_length_meters=250.0f;
struct RoadPreviewVertex {
    float x{},y{},z{},u{},v{},tangent_x{},tangent_z{};
    // Surface meshes can contain vertical rail faces as well as flat road strips.
    float normal_x{},normal_y{1},normal_z{},tangent_y{},alpha{1};
};
struct RoadPreviewLayer {
    std::string id;
    std::filesystem::path material_path;
    bool material_is_texture{};
    std::uint16_t texture_rotation_degrees{};
    std::vector<RoadPreviewVertex> vertices;
    std::vector<std::uint32_t> indices;
    SurfaceShaderProfile shader_profile{SurfaceShaderProfile::Road};
    // True when vertices already use D3D texture X/Y order.
    bool native_uv{};
    // Sampling follows the published/cut scene, not the original probe order.
    bool road_user_surface{true};
    bool catalogue_junction_marking{};
    std::optional<std::uint32_t> motion_lane;
    bool motion_junction_surface{};
    void set_probe_vertices(const wo_infrastructure::builder::geometry_probe::RoadProbeLayer& source);
};
struct RoadPreviewAccessory {
    std::string id;
    std::filesystem::path mesh_path, material_path;
    // Grow, harvest, winter; empty for props without seasonal variants.
    std::array<std::filesystem::path,3> seasonal_material_paths{};
    bool mirror_x{};
    float x{},y{},z{},yaw_degrees{};
    float pitch_degrees{},roll_degrees{};
    ModelShaderProfile shader_profile{ModelShaderProfile::Generic};
    float scale{1};
    int mesh_part{-1};
    std::array<float,3> axis_scale{1,1,1};
    bool static_vehicle{};
    float support_height{}; // Vertical distance from the foot to the fixed seat, for scene pillars.
    bool guideway_slice{}; // Primary or secondary deck record from the scene rail planner.
};
struct RoadPreviewLight {
    float x{},y{},z{},radius{},strength{};
    std::uint8_t red{},green{},blue{};
    // Traffic signal lens glow uses its catalogue texture and stays visible
    // by day. Ordinary roadside lamps keep their night-dependent behavior.
    std::filesystem::path signal_texture;
    float signal_size{};
    float signal_strength{1};
    std::optional<JunctionSignalLens> signal_lens;
    std::array<float,3> signal_forward{0,0,1};
    bool ground_patch{true};
    // Vehicle emitters provide an explicit display diameter. Catalogue lamps
    // use their authored radius in the game's position/size vector instead.
    float glow_size{};
    // Vehicle headlight patches use their own forward-offset node and native
    // carlight texture, rather than the circular pool below a streetlight.
    std::filesystem::path ground_texture;
    std::array<float,3> ground_position{};
    std::array<float,3> ground_forward{0,0,1};
    float ground_size{};
    // Circular lamp pool elevation relative to scene terrain (bridge decks).
    float ground_height{};
    bool static_vehicle{};
    int flash_phase{-1};
    // Sample the base of the pole for the head, even when the arm overhangs a slope.
    std::optional<std::array<float,2>> pole;
};
struct RoadPreviewTree {
    std::string id, type;
    float x{}, y{}, z{};
};
struct RoadPreviewEditTarget {
    std::string object_id,kind;
    std::uint32_t lane_index{};
    float x{},y{},z{},radius{.35f},height{};
    bool surface_marker{};
};
struct RoadPreviewFocus {
    std::vector<std::string> model_ids;
    std::string face_id;
};
struct PreviewTurn {
    double start{},end{};
    bool left{};
};
struct PreviewStop {
    std::string id;
    double distance{};
};
struct PreviewRoute {
    std::string id;
    // Scene X/Y/Z in travel order, before applying the viewer's ground elevation.
    std::vector<std::array<float,3>> points;
    // Mixed scenes specify the mode per route. Legacy previews use the scene mode.
    std::optional<bool> railway;
    std::vector<PreviewStop> stops;
    std::vector<PreviewTurn> turns;
};
struct RoadPreviewData {
    std::wstring internal_name;
    float length{},width{};
    bool junction_scene{},footpath_scene{};
    bool bridge_scene{},rail_scene{},rail_tunnel_scene{},elevated_guideway{};
    float bridge_height{};
    std::optional<RailBridgeTerrain> rail_bridge_terrain;
    // Illustrative crossings in the editor only; stations use the centred road
    // coordinate. Nothing here registers a junction or changes the definition.
    std::vector<float> crossing_stations;
    struct CrossingPoint {
        std::uint64_t road{};
        std::uint32_t lane{};
        float x{},z{};
        // Exact clipped production paint, retained for safe crossing examples.
        std::vector<std::array<float,2>> triangles;
        std::uint64_t junction{};
    };
    std::vector<CrossingPoint> junction_crossings;
    float crossing_width{};
    std::vector<RoadPreviewLayer> layers;
    std::vector<RoadPreviewAccessory> accessories;
    std::map<std::string,RoadPreviewFocus> junction_focus;
    // Winter may change meshes, not only materials; positions and IDs stay fixed.
    std::array<std::vector<RoadPreviewAccessory>,3> seasonal_citizens;
    std::vector<std::string> diagnostics;
    std::vector<RoadPreviewLight> lights;
    // Authored SIZE/GROWTH stay in the road definition. The preview deliberately
    // shows mature native Forestry instances so its canopy is easy to inspect.
    std::vector<RoadPreviewTree> trees;
    // Authored main-road ownership only. Scenery and illustrative road users
    // stay outside the editor's selection contract.
    std::vector<RoadPreviewEditTarget> edit_targets;
    std::vector<PreviewRoute> motion_routes;
};
// Shared editor direction aid; only lanes supporting vehicle traffic receive arrows.
void append_lane_direction_preview(RoadPreviewData& result,
    const wo_infrastructure::registry::LaneDefinition& lane,std::size_t lane_index,
    const std::filesystem::path& media_root);
enum class RoadPreviewScene { Editor, Straight, Tee, Cross, Curve };
// Owned by one XML load, one entry per era. Each registry must keep the
// descriptor handles used to resolve its meshes and materials alive.
struct ScenePreviewAssets {
    std::shared_ptr<struct SceneRoadAssets> road;
    std::shared_ptr<struct SceneRailAssets> rail;
};
struct RoadRailOpening {
    float station{},half_length{},skew{}; // Half-length at centre, plus skew per metre to the edge.
    float setback(float road_width) const { return half_length+skew*road_width*.5f; }
};
struct RoadPreviewSceneOptions {
    RoadPreviewScene scene{RoadPreviewScene::Editor};
    bool traffic_lights{};
    std::string green{"main"};  // "main", "side", or "none" for all red.
    float curve{}; // Signed sweep in degrees, only for a curved scene segment.
    ScenePreviewAssets* assets{};
    bool roadside_objects{true};
    std::vector<RoadRailOpening> rail_openings;
};
// CPU-only production catalogue/parser and road geometry. Absolute input roots;
// no identity ledger writes, native allocations, game process or GPU required.
// Non-editor scenes use the selected definition on every arm, centre the geometry
// at the origin and omit editor examples. Traffic lights toggle signal models
// and glows at the junction while retaining the same road markings.
RoadPreviewData prepare_road_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file, const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era=L"default", float length=default_road_length_meters,
    const std::filesystem::path& source_definition={}, bool junction_scene=false,
    const std::filesystem::path& staged_junction_catalogue={},RoadPreviewSceneOptions scene={});
struct RoadSheetOptions {
    bool include_divider = true;
    bool include_streetlights = true;
    bool include_lines = false;
    std::filesystem::path marker_material;
};
struct RoadSheetLine {
    std::filesystem::path material_path;
    bool material_is_texture;
    std::wstring style;
    float width, stripe, gap, offset;
};
struct RoadSheetFixture {
    // Opposing poles on 20 m centres, relative to the road axis and ground.
    RoadPreviewData streetlights;
    std::filesystem::path divider_material;
    std::vector<RoadSheetLine> lines;
};
RoadSheetFixture prepare_road_sheet_fixture(const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era, float shoulder_offset, int length_meters,
    const RoadSheetOptions& options);
}

