#pragma once

#include <filesystem>

namespace native_viewer {
// C3D loads NMFs by filename. The private TerrainCache owns the staged file.
std::filesystem::path stage_surface_sheet_cube(const std::filesystem::path& private_directory);
}
