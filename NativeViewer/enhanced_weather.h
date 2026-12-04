#pragma once

#include <filesystem>
#include <string>

namespace native_viewer {

// Stage an enhanced preset in the viewer's private cache for C3D_LIGHTING::Load.
std::string stage_enhanced_weather(const std::filesystem::path& media,
    const std::filesystem::path& staging_directory, const std::filesystem::path& source);

}
