#pragma once
#include "fixture_definition.h"
#include "flow_settings.h"
#include "terrain_scene.h"
#include "scene_citizen.h"
#include "scene_camera.h"
#include <array>
#include <filesystem>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {
struct ScenePlacement {
    float x{}, z{}, yaw{}; // degrees from +Z towards +X
};
enum class SceneSegmentKind { Road, Railway, Tee, Cross, Footpath };
struct SceneSegment {
    std::string id;
    SceneSegmentKind kind{};
    std::filesystem::path definition;
    ScenePlacement at;
    float length{};
    std::wstring era;
    bool traffic_lights{};
    std::string green{"main"};
    float curve{}; // signed total degrees across the segment
    std::string after; // Start at the referenced segment's positive end.
    double chain_start{}; // Metres from the beginning of a connected run.
    float first_length{}; // Preserve the first section's sampling origin.
    // Both endpoints are measured above terrain at the first piece's midpoint.
    float height{}; // Height at the negative end. Zero selects ground rail.
    float end_height{}; // Height at the positive end. Zero for ground rail.
    bool no_pillars{};
    std::vector<float> pillar_stations; // Signed metres from the segment midpoint.
    bool roadside_objects{true};
};
struct SceneSignal {
    std::string id,railway;
    float station{};
    bool red{},reverse{};
};
inline bool valid_cargo_resource(const std::string& value) {
    return !value.empty()&&value.size()<=80&&value.find_first_not_of(
        "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_-")==std::string::npos;
}
struct SceneVehicle {
    std::string id,from,to;
    std::filesystem::path script;
    float speed{},offset{},gap{},acceleration{},braking{};
    float volume{.15f};
    std::string sound_role{"auto"};
    bool particles{true},animation{true};
    struct Wagon {
        std::filesystem::path script;
        unsigned count{1};
        // Keep overrides as written. A new cargo defaults to full, otherwise inherit the train load.
        std::optional<std::string> cargo;
        std::optional<float> fill;
    };
    std::vector<Wagon> wagons;
    std::optional<std::string> cargo;
    std::optional<float> fill;
};
struct SceneBuilding {
    std::string id;
    std::filesystem::path config;
    ScenePlacement at;
    float elevation{};
    std::string era{"default"};
};
struct SceneLight {
    std::string id, era{"default"}, host_id, parent_fixture, parent_part;
    std::optional<float> host_station; // Metres from the beginning of a road, railway or footpath.
    BuildingLamp lamp; // Local to the host or parent. Free lights use Y above the terrain.
};
struct ScenePlaza {
    std::string id;
    int surface{}; // Catalogue ID
    ScenePlacement at;
    float width{},length{},tile_size{3.5f};
    std::vector<std::array<float,2>> points; // World X/Z for a brush stroke. Empty for a rectangle.
};
struct SceneCrossing {
    std::string id, road, railway, set;
    bool closed{};
    ScenePlacement at;
    float road_station{}, rail_station{};
};
struct SceneVegetation {
    enum class Kind { Tree, Grove, Grass };
    Kind kind{};
    std::string id,type;
    float x{},z{},width{},length{},radius{},density{1};
    unsigned count{1},seed{1};
    float half_width() const { return radius>0?radius:width*.5f; }
    float half_length() const { return radius>0?radius:length*.5f; }
};
struct SceneFile {
    std::filesystem::path file;
    float size{1000}, hour{12};
    std::filesystem::path heightmap;
    float min_height{},max_height{100}; // Metres relative to the flat scene's ground.
    std::optional<float> water_level;
    std::optional<FlowSettings> flowing_water;
    SceneSeason season{SceneSeason::Grow};
    std::vector<SceneSegment> segments;
    std::vector<SceneBuilding> buildings;
    std::vector<SceneLight> lights;
    std::vector<ScenePlaza> plazas;
    std::vector<SceneCrossing> crossings;
    std::size_t crossing_sites{}; // Resolved after the road and track widths are known.
    std::vector<SceneSignal> signals;
    std::vector<SceneVehicle> vehicles;
    std::vector<SceneCitizen> citizens;
    std::vector<SceneVegetation> vegetation;
    std::vector<SceneCamera> cameras;
    std::string default_camera;
    std::string start_camera; // Static opening view, released to the user on load.
};
// XML input only. Resolves identifiers and intersections before loading any media.
SceneFile read_scene_file(const std::filesystem::path& file,const std::filesystem::path& game);
}
