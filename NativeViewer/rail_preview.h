#pragma once
#include "road_preview.h"
#include "terrain_preset.h"
#include "registry/assets/catalogue_asset_registry.h"
#include <span>
#include <string>

namespace native_viewer {
struct SceneRailSignal {
    std::string id;
    float station{}; // Signed distance along the track from its midpoint in metres.
    bool red{}, reverse{}; // Reverse faces the approach from +Z.
};
struct SceneRailOptions {
    std::span<const SceneRailSignal> signals;
    float curve{};
    double chain_start{};
    float first_length{};
    bool no_pillars{};
    std::span<const float> pillar_stations;
    ScenePreviewAssets* assets{};
    float rise{}; // Positive end minus negative end, in metres.
    float lift(float station, float length) const {
        return rise * (.5f + station / length);
    }
};
// An isolated finished rail segment, using the authored form by default.
// Explicit ground/bridge/tunnel must match the definition; no invented assets.
// Scene segments use ground or guideway definitions and only the requested signals.
RoadPreviewData prepare_rail_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file, const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era = L"default",
    float length = default_road_length_meters, const std::filesystem::path& source_definition = {},
    std::string_view form = "auto", float bridge_height = 6.f, TerrainPreset terrain = TerrainPreset::Flat,
    const SceneRailOptions* scene = nullptr);
struct RailClassPreviewRequest {
    std::filesystem::path profile_file;
    std::wstring class_id;
    std::wstring era{L"default"};
    std::wstring tram_pole_id;
    bool basic{};
    wo_infrastructure::registry::CataloguePreviewFiles catalogue_drafts;
};
RoadPreviewData prepare_rail_class_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& vfx_root, const std::filesystem::path& media_root,
    const RailClassPreviewRequest& request);
}
