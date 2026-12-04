#pragma once

#include <filesystem>

namespace native_viewer {
class EngineHost;

void* load_road_shader(EngineHost& host, const std::filesystem::path& private_directory);
}
