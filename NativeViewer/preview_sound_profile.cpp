#include "preview_sound_profile.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iomanip>
#include <sstream>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
namespace fs = std::filesystem;

constexpr std::string_view event_keys[] = {
    "air_ambient", "loop_emergency", "plow_snow",
    "ship_movement", "sound_brake", "sound_engine",
    "sound_engine_geardown", "sound_engine_gearup", "sound_engine_start",
    "sound_engine_stop", "sound_horn", "sound_underlay_asphalt",
    "sound_underlay_bridge", "sound_underlay_gravel", "sound_underlay_mud",
    "sound_underlay_rail", "sound_wire_electric",
};
constexpr std::string_view parameter_keys[] = {
    "engine_frq_add", "engine_frq_mul", "engine_frq_speed",
    "engine_vol_add", "engine_vol_mul", "gear1_frq_add",
    "gear1_frq_mul", "gear1_maxspeed", "gear1_vol_add",
    "gear1_vol_mul", "gear2_frq_add", "gear2_frq_mul",
    "gear2_maxspeed", "gear2_vol_add", "gear2_vol_mul",
    "gear3_frq_add", "gear3_frq_mul", "gear3_maxspeed",
    "gear3_vol_add", "gear3_vol_mul", "gear4_frq_add",
    "gear4_frq_mul", "gear4_maxspeed", "gear4_vol_add",
    "gear4_vol_mul", "gear5_frq_add", "gear5_frq_mul",
    "gear5_maxspeed", "gear5_vol_add", "gear5_vol_mul",
    "sound_wire_electric_time_max", "sound_wire_electric_time_min", "underlay_asphalt_frq_max",
    "underlay_asphalt_frq_min", "underlay_asphalt_frq_mul", "underlay_asphalt_vol_fadein_end",
    "underlay_asphalt_vol_fadein_start", "underlay_bridge_frq_max", "underlay_bridge_frq_min",
    "underlay_bridge_frq_mul", "underlay_bridge_vol_fadein_end", "underlay_bridge_vol_fadein_start",
    "underlay_gravel_frq_max", "underlay_gravel_frq_min", "underlay_gravel_frq_mul",
    "underlay_gravel_vol_fadein_end", "underlay_gravel_vol_fadein_start", "underlay_mud_frq_max",
    "underlay_mud_frq_min", "underlay_mud_frq_mul", "underlay_mud_vol_fadein_end",
    "underlay_mud_vol_fadein_start", "underlay_rail_frq_max", "underlay_rail_frq_min",
    "underlay_rail_frq_mul", "underlay_rail_vol_fadein_end", "underlay_rail_vol_fadein_start",
    "wobble",
};

void upper_ascii(std::string& value) {
    for (char& ch : value)
        if (ch >= 'a' && ch <= 'z') ch = static_cast<char>(ch - 'a' + 'A');
}

std::string strip_comment(std::string line) {
    bool quoted = false;
    for (std::size_t i = 0; i < line.size(); ++i) {
        if (line[i] == '"') quoted = !quoted;
        if (!quoted && line[i] == '/' && i + 1 < line.size() && line[i + 1] == '/') {
            line.resize(i);
            break;
        }
    }
    return line;
}

bool operand(std::istream& line, std::string& value) {
    line >> std::ws;
    // A backslash is an ordinary path character, even in quoted input.
    return static_cast<bool>(line >> std::quoted(value, '"', '\0'));
}

template<class ReadRow>
void read_rows(const fs::path& file, ReadRow read_row) {
    constexpr std::uintmax_t max_bytes = 512 * 1024;
    if (fs::file_size(file) > max_bytes) throw std::runtime_error("file is too large");
    std::ifstream input(file, std::ios::binary);
    if (!input) throw std::runtime_error("cannot open file");

    std::string line;
    unsigned number = 0;
    while (std::getline(input, line)) {
        ++number;
        if (line.find('\0') != std::string::npos) throw std::runtime_error("unexpected NUL");
        if (number == 1 && line.starts_with("\xEF\xBB\xBF")) line.erase(0, 3);
        std::istringstream row(strip_comment(std::move(line)));
        std::string token;
        if (!(row >> token)) continue;
        upper_ascii(token);
        if (token == "$END" || token == "END") break;
        read_row(token, row, number);
    }
    if (input.bad()) throw std::runtime_error("cannot read file");
}

fs::path profile_path(const fs::path& root, std::string name) {
    std::replace(name.begin(), name.end(), '\\', '/');
    const fs::path relative(std::u8string(name.begin(), name.end()));
    if (relative.empty() || relative.has_root_path() || name.find(':') != std::string::npos)
        throw std::runtime_error("profile path must be relative: " + name);

    auto base = fs::canonical(root.empty() ? fs::path(".") : root);
    const auto clean = relative.lexically_normal();
    if (*clean.begin() == "..") throw std::runtime_error("profile path escapes its root: " + name);
    const auto path = fs::weakly_canonical(base / clean);
    // Installations can mount their stock sound library as its own directory.
    // Keep references under that library even when it is a directory junction.
    if (base.filename() == "media_soviet" && *clean.begin() == "sounds")
        base = fs::canonical(base / "sounds");
    const auto inside = path.lexically_relative(base);
    if (inside.empty() || inside.has_root_path() || *inside.begin() == "..")
        throw std::runtime_error("profile path escapes its root: " + name);
    if (!fs::is_regular_file(path)) throw std::runtime_error("profile file is missing: " + name);
    return path;
}

float parse_parameter(std::string value) {
    if (value.starts_with('+')) value.erase(0, 1);
    float parsed{};
    const auto [end, error] = std::from_chars(value.data(), value.data() + value.size(), parsed);
    if (error != std::errc{} || end != value.data() + value.size() || !std::isfinite(parsed))
        throw std::runtime_error("invalid numeric value: " + value);
    return parsed;
}

void diagnostic(PreviewSoundProfile& result, const fs::path& file, unsigned line, const std::string& message) {
    if (result.diagnostics.size() >= 80) return;
    const auto utf8 = file.u8string();
    std::string location(utf8.begin(), utf8.end());
    if (line) location += ":" + std::to_string(line);
    result.diagnostics.push_back(location + ": " + message);
}

void merge_profile(const fs::path& file, PreviewSoundProfile& result) {
    read_rows(file, [&](const std::string& token, std::istream& row, unsigned line) {
        if (token != "$TEXT" && token != "$FLOAT") return;
        std::string key;
        if (!operand(row, key)) return;
        const auto supported = token == "$TEXT"
            ? std::ranges::find(event_keys, key) != std::end(event_keys)
            : std::ranges::find(parameter_keys, key) != std::end(parameter_keys);
        if (!supported) return;

        try {
            std::string value;
            if (!operand(row, value)) throw std::runtime_error("missing or malformed value for " + key);
            if (token == "$TEXT") result.events.insert_or_assign(key, value);
            else result.parameters.insert_or_assign(key, parse_parameter(std::move(value)));
        } catch (const std::runtime_error& error) {
            diagnostic(result, file, line, error.what());
        }
    });
}
}

PreviewSoundProfile read_preview_sound_profile(const fs::path& vehicle_script, const fs::path& media_root) {
    PreviewSoundProfile result;
    try {
        read_rows(vehicle_script, [&](const std::string& token, std::istream& row, unsigned line) {
            if (token != "$SOUND_PARAMS" && token != "$SOUND_PARAMS_WORKSHOP") return;
            try {
                std::string name;
                if (!operand(row, name)) throw std::runtime_error("missing or malformed profile path");
                const auto& root = token == "$SOUND_PARAMS_WORKSHOP" ? vehicle_script.parent_path() : media_root;
                merge_profile(profile_path(root, std::move(name)), result);
            } catch (const std::runtime_error& error) {
                diagnostic(result, vehicle_script, line, error.what());
            }
        });
    } catch (const std::runtime_error& error) {
        diagnostic(result, vehicle_script, 0, error.what());
    }
    return result;
}

}
