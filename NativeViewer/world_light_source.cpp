#include "world_light_source.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iostream>
#include <optional>
#include <string>
#include <string_view>

namespace native_viewer {
namespace {

char upper(char c) { return c >= 'a' && c <= 'z' ? static_cast<char>(c - 'a' + 'A') : c; }
bool equal_ci(std::string_view a, std::string_view b) {
    if (a.size() != b.size()) return false;
    for (std::size_t i = 0; i < a.size(); ++i) if (upper(a[i]) != upper(b[i])) return false;
    return true;
}
std::string_view trim(std::string_view s) {
    while (!s.empty() && (s.front() == ' ' || s.front() == '\t' || s.front() == '\r')) s.remove_prefix(1);
    while (!s.empty() && (s.back() == ' ' || s.back() == '\t' || s.back() == '\r')) s.remove_suffix(1);
    return s;
}
std::vector<std::string_view> words(std::string_view s) {
    std::vector<std::string_view> out;
    while (!(s = trim(s)).empty()) {
        const auto n = s.find_first_of(" \t\r");
        out.push_back(s.substr(0, n));
        if (n == std::string_view::npos) break;
        s.remove_prefix(n);
    }
    return out;
}
bool number(std::string_view s, float& out) {
    if (!s.empty() && s.front() == '+') s.remove_prefix(1);
    if (s.empty()) return false;
    const auto [end, ec] = std::from_chars(s.data(), s.data() + s.size(), out);
    return ec == std::errc{} && end == s.data() + s.size() && std::isfinite(out);
}
std::optional<std::array<float, 3>> vector3(const std::vector<std::string_view>& w) {
    if (w.size() != 3) return {};
    std::array<float, 3> v{};
    for (std::size_t i = 0; i < 3; ++i) if (!number(w[i], v[i])) return {};
    return v;
}
std::string_view strip_comment(std::string_view s) {
    const auto p = s.find("//");
    return trim(p == std::string_view::npos ? s : s.substr(0, p));
}

struct Block {
    unsigned first_line{};
    WorldLight light;
    bool has_shape{}, has_position{}, has_range{};
    bool has_direction{}, has_up{}, has_cone{}, has_horizontal{}, has_vertical{};
    bool off{};
    std::array<bool, 11> seen{};

    Block() {
        light.direction = {0, -1, 0};
        light.up = {0, 0, 1};
        light.cone_angle = light.horizontal_angle = light.vertical_angle = 60;
    }
};

enum Field : std::size_t { Shape, Position, Direction, Up, Color, Strength, Range,
                           Cone, Horizontal, Vertical, Mode, FieldCount };
constexpr std::array<std::string_view, FieldCount> field_names{
    "$SHAPE", "$POSITION", "$DIRECTION", "$UP", "$COLOR", "$STRENGTH", "$RANGE",
    "$CONE_ANGLE", "$HORIZONTAL_ANGLE", "$VERTICAL_ANGLE", "$MODE"};

void warning(const std::filesystem::path& path, unsigned line, std::string_view message) {
    std::clog << "NativeViewer world light: " << path.filename().string() << ':' << line << ": " << message << '\n';
}

bool valid_block(const Block& b) {
    if (!b.has_shape || !b.has_position || !b.has_range || b.off) return false;
    if (b.light.shape != WorldLightShape::Point && !b.has_direction) return false;
    if (b.light.shape == WorldLightShape::Spot && !b.has_cone) return false;
    if (b.light.shape == WorldLightShape::Rect &&
        (!b.has_up || !b.has_horizontal || !b.has_vertical)) return false;
    try { validate_world_light(b.light); return true; }
    catch (...) { return false; }
}

void finish(const std::filesystem::path& path, const Block& b, std::vector<WorldLight>& lights) {
    if (b.off) return;
    if (valid_block(b)) {
        if (lights.size() < 255) lights.push_back(b.light);
        else warning(path, b.first_line, "lamp skipped: building lamp limit reached");
        return;
    }
    warning(path, b.first_line, "malformed or incomplete lamp block skipped");
}

void parse_field(Block& b, const std::filesystem::path& path, unsigned line,
                 std::string_view token, std::string_view operand) {
    std::size_t field = FieldCount;
    for (std::size_t i = 0; i < field_names.size(); ++i)
        if (equal_ci(token, field_names[i])) { field = i; break; }
    if (field == FieldCount) { warning(path, line, "unknown lamp row ignored"); return; }
    if (b.seen[field]) { warning(path, line, "repeated lamp row ignored"); return; }
    b.seen[field] = true;
    const auto w = words(strip_comment(operand));
    auto invalid = [&] { warning(path, line, "invalid lamp row ignored"); };
    const auto scalar = [&](float& value) { return w.size() == 1 && number(w[0], value); };
    if (field == Shape) {
        if (w.size() != 1) return invalid();
        if (equal_ci(w[0], "SPOT")) b.light.shape = WorldLightShape::Spot;
        else if (equal_ci(w[0], "RECT")) b.light.shape = WorldLightShape::Rect;
        else if (equal_ci(w[0], "POINT")) b.light.shape = WorldLightShape::Point;
        else return invalid();
        b.has_shape = true;
    } else if (field == Position) {
        auto v = vector3(w); if (!v) return invalid(); b.light.position = *v; b.has_position = true;
    } else if (field == Direction) {
        auto v = vector3(w);
        if (!v || ((*v)[0] == 0 && (*v)[1] == 0 && (*v)[2] == 0)) return invalid();
        b.light.direction = *v; b.has_direction = true;
    } else if (field == Up) {
        auto v = vector3(w);
        if (!v || ((*v)[0] == 0 && (*v)[1] == 0 && (*v)[2] == 0)) return invalid();
        b.light.up = *v; b.has_up = true;
    } else if (field == Color) {
        auto v = vector3(w);
        if (!v || std::ranges::any_of(*v, [](float x) { return x < 0 || x > 1; })) return invalid();
        b.light.color = *v;
    } else if (field == Strength) {
        float value{};
        if (!scalar(value) || value < 0 || value > 100) return invalid();
        b.light.strength = value;
    } else if (field == Range) {
        float value{};
        if (!scalar(value) || value <= 0 || value > 200) return invalid();
        b.light.range = value; b.has_range = true;
    } else if (field == Cone) {
        float value{};
        if (!scalar(value) || value <= 0 || value >= 180) return invalid();
        b.light.cone_angle = value; b.has_cone = true;
    } else if (field == Horizontal) {
        float value{};
        if (!scalar(value) || value <= 0 || value >= 180) return invalid();
        b.light.horizontal_angle = value; b.has_horizontal = true;
    } else if (field == Vertical) {
        float value{};
        if (!scalar(value) || value <= 0 || value >= 180) return invalid();
        b.light.vertical_angle = value; b.has_vertical = true;
    } else if (field == Mode) {
        if (w.size() != 1) return invalid();
        if (equal_ci(w[0], "OFF")) b.off = true;
        else if (equal_ci(w[0], "ALWAYS")) b.light.always = true;
        else if (equal_ci(w[0], "NIGHT")) b.light.always = false;
        else return invalid();
    }
}

std::array<float, 3> transform(const std::array<float, 3>& v, const std::array<float, 16>& m, bool point) {
    const float w = point ? 1.f : 0.f;
    return {v[0]*m[0] + v[1]*m[4] + v[2]*m[8] + w*m[12],
            v[0]*m[1] + v[1]*m[5] + v[2]*m[9] + w*m[13],
            v[0]*m[2] + v[1]*m[6] + v[2]*m[10] + w*m[14]};
}
void normalize(std::array<float, 3>& v) {
    const float length = std::sqrt(v[0]*v[0] + v[1]*v[1] + v[2]*v[2]);
    if (length > 0 && std::isfinite(length)) for (float& x : v) x /= length;
}

} // namespace

std::vector<WorldLight> read_building_lights(const std::filesystem::path& ini_path, bool* has_fixtures) {
    if (has_fixtures) *has_fixtures = false;
    std::ifstream input(ini_path);
    if (!input) { warning(ini_path, 0, "could not read building.ini"); return {}; }
    std::vector<WorldLight> lights;
    std::optional<Block> block;
    std::string storage;
    unsigned line_number = 0;
    bool catalogue = false;
    std::vector<std::pair<std::string,unsigned>> fields;
    while (std::getline(input, storage)) {
        ++line_number;
        std::string_view line = trim(storage);
        if (line_number == 1 && line.starts_with("\xEF\xBB\xBF")) line = trim(line.substr(3));
        if (line.empty() || line.front() != '$') continue;
        const auto split = line.find_first_of(" \t");
        const auto token = line.substr(0, split);
        if (equal_ci(token, "$WORLDLIGHT.LAMP_ADD")) {
            if (block) {
                if (!catalogue) {
                    for (const auto& [row, line_no] : fields) {
                        const auto i = row.find_first_of(" \t");
                        const std::string_view text(row);
                        parse_field(*block, ini_path, line_no, text.substr(0,i),
                            i == std::string::npos ? std::string_view{} : text.substr(i+1));
                    }
                    finish(ini_path, *block, lights);
                } else if (has_fixtures) *has_fixtures = true;
            }
            else warning(ini_path, line_number, "lamp end without a lamp start");
            block.reset();
        } else if (equal_ci(token, "$WORLDLIGHT.LAMP")) {
            if (block) { warning(ini_path, block->first_line, "lamp block missing end; block skipped"); block.reset(); }
            block.emplace(); block->first_line = line_number;
            catalogue = false;
            fields.clear();
        } else if (block) {
            if (equal_ci(token,"$FIXTURE")) catalogue = true;
            if (!catalogue && fields.size() < 128) fields.emplace_back(line, line_number);
        }
    }
    if (block) { warning(ini_path, block->first_line, "lamp block missing end; block skipped"); }
    return lights;
}

void append_placed_lights(std::vector<WorldLight>& out, std::span<const WorldLight> local,
                          const std::array<float, 16>& matrix) {
    for (WorldLight light : local) {
        light.position = transform(light.position, matrix, true);
        light.direction = transform(light.direction, matrix, false);
        light.up = transform(light.up, matrix, false);
        if (light.shape != WorldLightShape::Point) normalize(light.direction);
        if (light.shape == WorldLightShape::Rect) normalize(light.up);
        out.push_back(std::move(light));
    }
}

} // namespace native_viewer
