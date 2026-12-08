#pragma once

#include "capture_metadata.h"
#include "time_of_day.h"
#include <filesystem>
#include <functional>
#include <array>
#include <string_view>

namespace native_viewer {
class EngineHost;
class TerrainScene;
class RoadLayer;
class BillboardLayer;
class SurfaceSheetImage;
struct CameraState;
struct SheetMaterial;
struct RoadSheetOptions;
// The editor uses the same native lane mesh and UV convention as the material
// sheet, without any catalogue accessories, divider or painted overlays.
updater::Json install_road_surface_preview(const std::filesystem::path& material,
    const std::filesystem::path& runtime_root, RoadLayer& roads);
CameraState road_surface_preview_camera();
struct SheetPhase {
    GamePhase phase;
    std::wstring_view label;
    // Median game / viewer adapted luminance for plan, three-quarter and grazing.
    // 15 matched tester roads, 2026-11-26. The old translucent hex reference is excluded.
    std::array<float, 3> road_adapted_multipliers;
};
inline constexpr std::array<SheetPhase, 4> surface_sheet_phases{{
    {GamePhase::Dawn,  L"Dawn",  {0.59365235f, 0.79361849f, 0.92743197f}},
    {GamePhase::Day,   L"Day",   {1.04287003f, 1.08373987f, 1.09151356f}},
    {GamePhase::Dusk,  L"Dusk",  {0.95942860f, 0.82743916f, 0.85931194f}},
    {GamePhase::Night, L"Night", {0.92873758f, 0.87820877f, 0.90776372f}}
}};

// Frame waits requested by the in-game road comparison tool.
inline constexpr unsigned sheet_phase_settle_frames = 5;
inline constexpr unsigned sheet_camera_settle_frames = 10;
void present_sheet_frames(EngineHost& engine, const std::function<void(float)>& draw_scene, unsigned count);

// Capture the normal C3D backbuffer before each presentation.
updater::Json capture_surface_sheet_road(const std::filesystem::path& material, const SheetMaterial& prepared,
    const std::filesystem::path& runtime_root, const std::filesystem::path& media_root,
    EngineHost& engine, TerrainScene& scene, RoadLayer& roads, BillboardLayer& billboards,
    const std::function<void(float)>& draw_scene, SurfaceSheetImage& sheet,
    const std::filesystem::path& comparison_directory, float heading_degrees, const RoadSheetOptions& options);
}
