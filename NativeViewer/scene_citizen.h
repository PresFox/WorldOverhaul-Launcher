#pragma once

#include "citizen_preview.h"
#include "terrain_scene.h"

#include <filesystem>
#include <map>
#include <optional>
#include <set>
#include <string>
#include <vector>

namespace native_viewer {

inline constexpr std::size_t scene_citizen_limit = 1024;

struct SceneCitizenModel {
    std::string id; // Installed citizen catalogue ID, or a mesh file instead.
    std::filesystem::path file, skin, walk, idle;
    float scale{.1f};
};

struct SceneCitizenAnimation {
    std::filesystem::path file; // Resolved NAF, or the selected model's "idle" or "walk".
    float speed{1};
    unsigned repeat{1}, start_frame{};
};

struct SceneCitizen {
    std::string id;
    std::wstring era;
    unsigned seed{};
    float x{}, z{}, to_x{}, to_z{}, speed{};
    bool repeat{};
    std::optional<float> yaw; // Degrees. Omit to follow the walking direction.
    SceneCitizenModel model;
    std::string model_list;
    std::vector<SceneCitizenAnimation> animations;
    bool loop{true};
};

struct SceneCitizenClip {
    std::filesystem::path path;
    std::uint32_t frames{}, fps{};
    double end_seconds{}; // Exclusive end in the sequence, including repeats.
};

// Keep file reads and rig checks local to one load, even for a large crowd.
struct SceneCitizenCache {
    std::map<std::filesystem::path, std::vector<std::string>> bones;
    std::map<std::filesystem::path, SceneCitizenClip> clips;
    std::set<std::pair<std::filesystem::path, std::filesystem::path>> compatible;
};

// Prepared once when scene contents change. The native clip header is read
// here so pose sampling does no filesystem work during rendering.
struct SceneCitizenAsset {
    CitizenPreviewLook look;
    std::filesystem::path walk_animation_path, idle_animation_path;
    std::uint32_t walk_frame_count{}, walk_source_fps{};
    std::uint32_t idle_frame_count{}, idle_source_fps{};
    std::vector<SceneCitizenClip> sequence;
};

struct SceneCitizenPose {
    SceneVector position{};
    float heading_radians{};
    float source_frame{};
    bool walking{};
    std::size_t clip_index{}; // Sequence index, or 0 idle / 1 walk for automatic animation.
};

std::optional<SceneCitizenAsset> prepare_scene_citizen(
    const CitizenPreviewCatalogue& catalogue,
    const std::filesystem::path& media_root,
    const SceneCitizen& citizen,
    SceneSeason season,
    SceneCitizenCache* cache = nullptr);

// Samples a flat straight path. An endpoint equal to the start is stationary.
// Repeating paths travel to the endpoint and back. A completed one-way path
// switches to idle. Position Y is the viewer's preview ground elevation.
// Authored clips override the automatic pose without changing the route.
// Heading is C3D yaw in radians from local +Z toward +X.
SceneCitizenPose sample_scene_citizen(const SceneCitizenAsset& asset,
    const SceneCitizen& citizen, double elapsed_seconds);

}
