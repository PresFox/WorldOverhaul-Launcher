#pragma once

#include "citizen_preview.h"
#include "terrain_scene.h"

#include <filesystem>
#include <optional>
#include <string>

namespace native_viewer {

struct SceneCitizen {
    std::string id;
    std::wstring era;
    unsigned seed{};
    float x{}, z{}, to_x{}, to_z{}, speed{};
    bool repeat{};
};

// Prepared once when scene contents change. The native clip header is read
// here so pose sampling does no filesystem work during rendering.
struct SceneCitizenAsset {
    CitizenPreviewLook look;
    std::filesystem::path walk_animation_path, idle_animation_path;
    std::uint32_t walk_frame_count{}, walk_source_fps{};
    std::uint32_t idle_frame_count{}, idle_source_fps{};
};

struct SceneCitizenPose {
    SceneVector position{};
    float heading_radians{};
    float source_frame{};
    bool walking{};
};

std::optional<SceneCitizenAsset> prepare_scene_citizen(
    const CitizenPreviewCatalogue& catalogue,
    const std::filesystem::path& media_root,
    const SceneCitizen& citizen,
    SceneSeason season);

// Samples a flat straight path. An endpoint equal to the start is stationary.
// Repeating paths travel to the endpoint and back. A completed one-way path
// switches to idle. Position Y is the viewer's preview ground elevation.
// Heading is C3D yaw in radians from local +Z toward +X.
SceneCitizenPose sample_scene_citizen(const SceneCitizenAsset& asset,
    const SceneCitizen& citizen, double elapsed_seconds);

}
