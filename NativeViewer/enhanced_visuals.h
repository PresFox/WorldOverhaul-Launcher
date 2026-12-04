#pragma once

#include "assets/enhanced_visuals_table.h"
#include <filesystem>
#include <map>
#include <string>
#include <string_view>

namespace native_viewer {
// One snapshot of the selected game's Core configuration and installed asset
// table per viewer session. All C3D resource preparation runs on the render thread.
class EnhancedVisuals {
public:
    EnhancedVisuals(const std::filesystem::path& game_root, const std::filesystem::path& staging_directory);
    bool enabled() const { return table_.RowCount() != 0; }
    const std::filesystem::path& media_root() const { return media_; }
    std::filesystem::path weather_source_file(std::string_view loaded_file) const;
    std::string texture(std::string_view logical) const;
    std::filesystem::path texture_path(const std::filesystem::path& absolute) const;
    std::string weather(std::string_view logical, bool winter) const;
private:
    std::filesystem::path media_, staging_directory_;
    world_overhaul::core::assets::enhanced_visuals::Table table_;
    mutable std::map<std::filesystem::path, std::string> staged_weather_;
};
}
