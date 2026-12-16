#include "scene_building.h"

#include <algorithm>
#include <cctype>
#include <fstream>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;

std::string_view trim(std::string_view value) {
    while (!value.empty() && std::isspace(static_cast<unsigned char>(value.front()))) value.remove_prefix(1);
    while (!value.empty() && std::isspace(static_cast<unsigned char>(value.back()))) value.remove_suffix(1);
    return value;
}

bool equal_ci(std::string_view left, std::string_view right) {
    if (left.size() != right.size()) return false;
    for (std::size_t i = 0; i < left.size(); ++i)
        if (std::toupper(static_cast<unsigned char>(left[i])) != std::toupper(static_cast<unsigned char>(right[i]))) return false;
    return true;
}

std::pair<std::string_view,std::string_view> token_value(std::string_view line) {
    if (line.starts_with("\xEF\xBB\xBF")) line.remove_prefix(3);
    line = trim(line);
    if (line.empty() || line.front() == '#' || line.front() == ';' || line.starts_with("//")) return {};
    const auto split = line.find_first_of(" \t\r");
    if (split == std::string_view::npos) return {};
    auto key = line.substr(0, split);
    auto value = trim(line.substr(split));
    const auto comment = std::min({value.find("//"), value.find(" ;"), value.find(" #")});
    if (comment != std::string_view::npos) value = trim(value.substr(0, comment));
    if (value.size() >= 2 && ((value.front() == '"' && value.back() == '"') ||
        (value.front() == '\'' && value.back() == '\''))) {
        value.remove_prefix(1);
        value.remove_suffix(1);
    }
    if (value.empty()) return {};
    return {key,value};
}

fs::path absolute_normal(const fs::path& path) {
    std::error_code ec;
    auto absolute = fs::absolute(path, ec);
    if (ec) absolute = path;
    return absolute.lexically_normal();
}

fs::path resolve_render_config(const fs::path& game_root, const fs::path& requested) {
    if (requested.is_absolute()) return absolute_normal(requested);
    const auto root = absolute_normal(game_root);
    const auto candidates = {root / requested, root / "media_soviet" / requested};
    for (const auto& candidate : candidates) {
        std::error_code ec;
        if (fs::is_regular_file(candidate, ec)) return absolute_normal(candidate);
    }
    // Keep the most common media-relative path in the error message.
    return absolute_normal(root / "media_soviet" / requested);
}

fs::path resolve_asset(const fs::path& game_root, const fs::path& config_dir, const fs::path& value,
                       bool required, std::string_view directive) {
    if (value.is_absolute()) {
        const auto resolved = absolute_normal(value);
        std::error_code ec;
        if (fs::is_regular_file(resolved, ec) || !required) return resolved;
        throw std::runtime_error(std::string(directive) + " file does not exist: " + resolved.string());
    }

    const auto root = absolute_normal(game_root);
    const auto media = root.filename() == "media_soviet" ? root : root / "media_soviet";
    const auto candidates = {config_dir / value, media / value, root / value};
    for (const auto& candidate : candidates) {
        std::error_code ec;
        if (fs::is_regular_file(candidate, ec)) return absolute_normal(candidate);
    }
    const auto expected = absolute_normal(config_dir / value);
    if (!required) return expected;
    throw std::runtime_error(std::string(directive) + " file does not exist: " + expected.string());
}

struct RenderConfig {
    std::vector<std::string> models;
    std::vector<std::string> materials;
};

RenderConfig read_config(const fs::path& path) {
    std::ifstream input(path);
    if (!input) throw std::runtime_error("Could not read building renderconfig.ini: " + path.string());
    RenderConfig result;
    std::string line;
    while (std::getline(input, line)) {
        const auto [key,value] = token_value(line);
        // MODEL is the high-detail principal model. MODEL_LOD/LOD2 are
        // distance alternatives and must not be composed on top of it.
        if (equal_ci(key, "MODEL")) result.models.emplace_back(value);
        else if (equal_ci(key, "MATERIAL")) result.materials.emplace_back(value);
    }
    if (result.models.empty()) throw std::runtime_error("Building renderconfig.ini has no MODEL directive: " + path.string());
    if (result.materials.empty()) throw std::runtime_error("Building renderconfig.ini has no MATERIAL directive: " + path.string());
    return result;
}

std::string path_utf8(const fs::path& path) {
    const auto value = path.u8string();
    return std::string(reinterpret_cast<const char*>(value.data()), value.size());
}

std::string model_name(const fs::path& model) {
    auto name = path_utf8(model.stem());
    if (name.empty()) name = "model";
    return name;
}

} // namespace

std::vector<ModelInstanceState> read_scene_building(const fs::path& game_root,
    const fs::path& render_config, const std::string& id) {
    if (id.empty()) throw std::invalid_argument("Building scene id must not be empty");
    const auto config_path = resolve_render_config(game_root, render_config);
    const auto config = read_config(config_path);
    const auto config_dir = config_path.parent_path();
    const auto building_ini = config_dir / "building.ini";
    std::error_code ec;
    const bool has_building_ini = fs::is_regular_file(building_ini, ec);

    std::vector<ModelInstanceState> instances;
    instances.reserve(config.models.size());
    // The main and LOD meshes share one base material. Emissive meshes
    // and materials are a separate pass not represented by ModelInstanceState.
    const auto material_path = resolve_asset(game_root, config_dir,
        fs::u8path(config.materials.front()), true, "MATERIAL");
    for (const auto& model_value : config.models) {
        const auto model_path = resolve_asset(game_root, config_dir, fs::u8path(model_value), true, "MODEL");
        ModelInstanceState instance;
        instance.id = id + ":" + model_name(model_path);
        instance.model = path_utf8(model_path);
        instance.material = path_utf8(material_path);
        instance.seasonal_materials.fill(instance.material);
        if (has_building_ini) instance.building_definition = path_utf8(absolute_normal(building_ini));
        instances.push_back(std::move(instance));
    }
    return instances;
}

} // namespace native_viewer
