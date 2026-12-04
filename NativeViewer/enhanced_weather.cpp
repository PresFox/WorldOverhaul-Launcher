#include "enhanced_weather.h"

#include <algorithm>
#include <fstream>
#include <iterator>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace fs = std::filesystem;
namespace {

constexpr std::string_view enhanced_skies = "../worldoverhaul/vfx/core/enhanced/weathers/";

std::string folded(std::string name) {
    for (auto& ch : name) {
        if (ch >= 'A' && ch <= 'Z') ch = static_cast<char>(ch - 'A' + 'a');
        else if (ch == '\\') ch = '/';
    }
    return name;
}

fs::path matching_sky(const fs::path& directory, std::string_view filename) {
    for (const auto& entry : fs::directory_iterator(directory)) {
        const auto spelling = entry.path().filename().u8string();
        const std::string name(spelling.begin(), spelling.end());
        if (folded(name) == filename && entry.is_regular_file()) return entry.path();
    }
    return {};
}

std::string native_name(const fs::path& media, const fs::path& path, bool append_x = false) {
    const auto relative = fs::absolute(path).lexically_normal().lexically_relative(fs::absolute(media).lexically_normal());
    const auto name = relative.generic_string();
    if (name.empty() || name.size() + append_x >= 128 ||
        std::any_of(name.begin(), name.end(), [](unsigned char ch) { return ch <= 32 || ch >= 127; }))
        throw std::runtime_error("Private weather path does not fit the native lighting reader: " + name);
    return name;
}

// Both source and target are files. A failed copy must not leave a partial
// alias for another preset that shares this sky.
void stage_sky(const fs::path& source, const fs::path& target) {
    if (fs::is_regular_file(target)) return;
    std::error_code error;
    fs::create_hard_link(source, target, error);
    if (!error) return;
    const auto temp = fs::path(target).concat(".tmp");
    fs::copy_file(source, temp, fs::copy_options::overwrite_existing);
    fs::rename(temp, target);
}

}

std::string stage_enhanced_weather(const fs::path& media, const fs::path& staging_directory, const fs::path& source) {
    // C3D can keep a sky handle across preset changes. Normal and winter INIs
    // in the same package deliberately share their persistent sky alias.
    const auto package = source.parent_path();
    const auto directory = staging_directory / "weather";
    fs::create_directories(directory);

    std::ifstream file(source, std::ios::binary);
    if (!file) throw std::runtime_error("Cannot open enhanced weather preset: " + source.string());
    std::string contents{std::istreambuf_iterator<char>(file), std::istreambuf_iterator<char>()};
    if (file.bad()) throw std::runtime_error("Cannot read enhanced weather preset: " + source.string());
    std::istringstream tokens(contents);
    std::string staged, directive, role, slot, texture;
    std::size_t copied = 0;
    while (tokens >> directive && directive != "$END") {
        if (directive != "$TEXTURE_NOMIP" && directive != "$TEXTURECUBE" && directive != "$TEXTURE") continue;
        if (!(tokens >> role >> slot >> std::ws)) break;
        const auto start = tokens.tellg();
        if (!(tokens >> texture)) break;
        const std::string name = folded(texture);
        if (role != "SKY" || !name.starts_with(enhanced_skies) || !name.ends_with(".dds")) continue;
        const std::string filename = name.substr(enhanced_skies.size());
        if (filename.size() <= 4 || filename.find('/') != std::string::npos) continue;
        const auto original = matching_sky(package, filename);
        if (original.empty()) continue;

        // Outdoor Load(..., true) appends 'x' to NOMIP/CUBE. Underground
        // Load(..., false) opens the literal path, including for NOMIP skies.
        const auto alias = directory / filename;
        const bool append_x = directive != "$TEXTURE";
        const auto logical = native_name(media, alias, append_x);
        stage_sky(original, alias);
        if (append_x) stage_sky(alias, fs::path(alias).concat("x"));
        const auto position = static_cast<std::size_t>(start);
        staged.append(contents, copied, position - copied);
        staged += logical;
        copied = position + texture.size();
    }
    staged.append(contents, copied, std::string::npos);
    const auto output = directory / source.filename();
    const auto logical = native_name(media, output);
    std::ofstream result(output, std::ios::binary);
    result << staged;
    result.close();
    if (!result) throw std::runtime_error("Cannot stage enhanced weather preset: " + output.string());
    return logical;
}

}
