#pragma once
#include "rendering/c3d_node_runtime.h"
#include <filesystem>
#include <vector>

namespace native_viewer {
std::vector<wo_infrastructure::rendering::c3d_nodes::MeshPart>
read_preview_nmf_parts(const std::filesystem::path& path);
void validate_preview_nmf(const std::filesystem::path& path);
}
