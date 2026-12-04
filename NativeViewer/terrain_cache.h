#pragma once
#include "terrain_preset.h"
#include <array>
#include <filesystem>
#include <string>

namespace native_viewer {
class EnhancedVisuals;

// Each viewer owns its terrain inputs. C3D allocates height and collision data
// while loading a folder, so the two native grid sizes need distinct folders.
class TerrainCache {
public:
    explicit TerrainCache(const std::filesystem::path& game_root);
    ~TerrainCache();
    TerrainCache(const TerrainCache&) = delete;
    TerrainCache& operator=(const TerrainCache&) = delete;
    const std::string& path_for(TerrainPreset preset, const EnhancedVisuals& visuals);
    const std::filesystem::path& directory() const noexcept { return directory_; }
private:
    std::filesystem::path media_, directory_;
    std::array<std::string,2> paths_;
};
}
