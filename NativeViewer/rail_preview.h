#pragma once
#include "road_preview.h"

namespace native_viewer {
// A straight, isolated finished rail segment, using the authored form by default.
// Explicit ground/bridge/tunnel must match the definition; no invented assets.
RoadPreviewData prepare_rail_preview(const std::filesystem::path& config_root,
    const std::filesystem::path& definition_file, const std::filesystem::path& vfx_root,
    const std::filesystem::path& media_root, const std::wstring& era = L"default",
    float length = default_road_length_meters, const std::filesystem::path& source_definition = {},
    std::string_view form = "auto", float bridge_height = 6.f);
}
