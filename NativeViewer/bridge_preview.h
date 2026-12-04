#pragma once
#include "road_preview.h"
#include "terrain_preset.h"
namespace native_viewer {
// Isolated CPU bridge scene. The registry determines road versus rail; no
// persistent identities or live game objects are allocated. Ordinary road
// bridges include short ground approaches and an ascent/level/descent run;
// requested height is constrained by authored height and grade limits. Ramps,
// level-only/minimum-height bridges and rail bridges retain their own rules.
RoadPreviewData prepare_bridge_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file, const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era=L"default",
    float length=200.f, const std::filesystem::path& source_definition={}, float height=6.f,
    TerrainPreset terrain=TerrainPreset::Flat);
}
