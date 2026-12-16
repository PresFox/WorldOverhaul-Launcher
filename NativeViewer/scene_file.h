#pragma once
#include "terrain_scene.h"
#include "scene_citizen.h"
#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {
struct ScenePlacement {
    float x{}, z{}, yaw{}; // degrees from +Z towards +X
};
enum class SceneSegmentKind { Road, Railway, Tee, Cross };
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
};
struct SceneSignal {
    std::string id,railway;
    float station{};
    bool red{},reverse{};
};
struct SceneVehicle {
    std::string id,from,to;
    std::filesystem::path script;
    float speed{},offset{};
    float volume{.15f};
    std::string sound_role{"auto"};
    bool particles{true},animation{true};
};
struct SceneBuilding {
    std::string id;
    std::filesystem::path config;
    ScenePlacement at;
    float elevation{};
};
struct SceneCrossing {
    std::string id, road, railway, set;
    bool closed{};
    ScenePlacement at;
    float road_station{}, rail_station{};
};
struct SceneFile {
    std::filesystem::path file;
    float size{1000}, hour{12};
    SceneSeason season{SceneSeason::Grow};
    std::vector<SceneSegment> segments;
    std::vector<SceneBuilding> buildings;
    std::vector<SceneCrossing> crossings;
    std::vector<SceneSignal> signals;
    std::vector<SceneVehicle> vehicles;
    std::vector<SceneCitizen> citizens;
};
// XML input only. Resolves identifiers and intersections before loading any media.
SceneFile read_scene_file(const std::filesystem::path& file,const std::filesystem::path& game);
}
