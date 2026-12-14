#include "enhanced_visuals.h"
#include "enhanced_weather.h"
#include "core_settings.h"
#include <windows.h>
#include <vector>

namespace native_viewer {
namespace fs = std::filesystem;
namespace {
using core_settings::equal_ascii;

std::string path_text(const fs::path& path) {
    const auto utf8 = path.generic_u8string();
    return {utf8.begin(), utf8.end()};
}

std::vector<std::string> installed_files(const fs::path& mod) {
    std::vector<std::string> paths;
    const auto setting = core_settings::read(mod, "enhancedvisuals");
    if (!setting || (*setting != "1" && !equal_ascii(*setting, "true"))) return paths;
    const auto root = mod / "vfx/core/enhanced";
    // Match Core's one-directory-deep inventory. The shared table decides
    // which names are redirects, winter variants, or sky aliases.
    std::error_code ec;
    for (fs::directory_iterator folders(root, ec), end; !ec && folders != end; folders.increment(ec)) {
        std::error_code inner;
        if (!folders->is_directory(inner)) continue;
        for (fs::directory_iterator files(folders->path(), inner); !inner && files != end; files.increment(inner)) {
            std::error_code type_error;
            if (files->is_regular_file(type_error))
                paths.push_back(path_text(files->path().lexically_relative(root)));
        }
    }
    return paths;
}
}

EnhancedVisuals::EnhancedVisuals(const fs::path& game_root, const fs::path& staging_directory)
    : media_(game_root / "media_soviet"), staging_directory_(staging_directory),
      table_(installed_files(game_root / "WorldOverhaul")) {}

std::string EnhancedVisuals::texture(std::string_view logical) const {
    const std::string name(logical);
    if (enabled() && logical.size() >= 4 && equal_ascii(logical.substr(logical.size() - 4), ".dds"))
        if (const char* replacement = table_.Lookup(name.c_str())) return replacement;
    return name;
}

fs::path EnhancedVisuals::texture_path(const fs::path& absolute) const {
    if (!enabled() || !absolute.is_absolute()) return absolute;
    const auto path = absolute.lexically_normal();
    const auto folder = path.parent_path();
    // Only textures directly under a stock media category are candidates.
    // Workshop and material-relative files can have identical basenames.
    if (CompareStringOrdinal(folder.parent_path().c_str(), -1, media_.c_str(), -1, TRUE) != CSTR_EQUAL)
        return absolute;
    const auto logical = path_text(folder.filename() / path.filename());
    const auto selected = texture(logical);
    return selected == logical ? absolute : (media_ / fs::u8path(selected)).lexically_normal();
}

std::string EnhancedVisuals::weather(std::string_view logical, bool winter) const {
    const std::string name(logical);
    const char* replacement = table_.Lookup(name.c_str(), winter);
    if (!replacement) return name;
    const auto source = (media_ / fs::u8path(replacement)).lexically_normal();
    if (const auto found = staged_weather_.find(source); found != staged_weather_.end())
        return found->second;
    auto staged = stage_enhanced_weather(media_, staging_directory_, source);
    staged_weather_.emplace(source, staged);
    return staged;
}

std::filesystem::path EnhancedVisuals::weather_source_file(std::string_view loaded_file) const {
    for (const auto& [source, alias] : staged_weather_)
        if (alias == loaded_file) return source;
    return (media_ / fs::u8path(loaded_file)).lexically_normal();
}
}
