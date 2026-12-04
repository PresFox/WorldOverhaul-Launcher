#pragma once
#include "../InjectorUpdater/src/json.h"
#include <filesystem>
#include <optional>
#include <string>

namespace native_viewer {
struct ComparisonToolIdentity {
    int manager, main, sub;
};

updater::Json comparison_material(const updater::Json& material, const std::string& card,
    const std::filesystem::path& game_root, std::optional<ComparisonToolIdentity> identity = std::nullopt);
}
