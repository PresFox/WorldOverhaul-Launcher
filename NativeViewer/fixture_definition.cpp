#include "fixture_definition.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <optional>
#include <set>
#include <string_view>
#include <utility>

namespace native_viewer {
namespace {

std::string upper(std::string_view text) {
    std::string result(text);
    for (char& ch : result)
        if (ch >= 'a' && ch <= 'z') ch = static_cast<char>(ch - 'a' + 'A');
    return result;
}

bool valid_name(std::string_view s) {
    return !s.empty() && s.size() <= 63 && std::ranges::all_of(s, [](char c) {
        return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_';
    });
}

std::string_view word(std::string_view& line) {
    constexpr std::string_view spaces = " \t\r\n";
    const auto start = line.find_first_not_of(spaces);
    if (start == line.npos) return {};
    line.remove_prefix(start);
    const auto value = line.substr(0, line.find_first_of(spaces));
    line.remove_prefix(value.size());
    return value;
}

// Match worldLight's first-line rule, even when that first line is invalid.
// A trailing comment is another operand. Only full-line comments are ignored.
struct Block {
    BuildingLamp def;
    std::set<std::string> seen;
    bool position{}, strength{}, malformed{};

    void read(const std::string& token, std::string_view line) {
        if (!seen.insert(token).second) return;
        std::array<std::string_view, 3> args{};
        std::size_t n = 0;
        while (true) {
            const auto arg = word(line);
            if (arg.empty()) break;
            if (n == args.size()) return;
            args[n++] = arg;
        }
        auto& light = def.lamp.light;
        if (token == "$FIXTURE" && n == 1 && valid_name(args[0])) {
            def.fixture = args[0];
        } else if (token == "$GROUP" && n == 1 && valid_name(args[0])) {
            def.group = def.lamp.group = upper(args[0]);
        } else if (token == "$MODE" && n == 1) {
            const auto mode = upper(args[0]);
            def.lamp.off = mode == "OFF";
            light.always = mode == "ALWAYS";
        } else if (token == "$NO_SHADOWS" && n == 0) {
            light.no_shadows = true;
        } else if (token == "$FARLIGHT" && n == 0) {
            light.far_lamp = true;
        } else if (token == "$COLOR" && n == 3) {
            std::array<float, 3> rgb{};
            for (std::size_t i = 0; i < n; ++i) {
                std::uint8_t channel{};
                const auto end = args[i].data() + args[i].size();
                const auto [next, ec] = std::from_chars(args[i].data(), end, channel);
                if (ec != std::errc{} || next != end) return;
                rgb[i] = world_light_srgb_to_linear(channel);
            }
            light.color = rgb;
        } else if (n != 0) {
            std::array<float, 3> v{};
            for (std::size_t i = 0; i < n; ++i) {
                const auto end = args[i].data() + args[i].size();
                const auto [next, ec] = std::from_chars(args[i].data(), end, v[i]);
                if (ec != std::errc{} || next != end || !std::isfinite(v[i])) return;
            }
            if (token == "$POSITION" && n == 3) {
                def.pose.position = v;
                position = true;
            } else if (token == "$ROTATION" && n == 3) {
                def.pose.rotation = v;
            } else if (token == "$STRENGTH" && n == 1 && v[0] >= 0 && v[0] <= 300000) {
                light.strength = v[0];
                strength = true;
            } else if (token == "$TURN" && n == 2) {
                def.turn = {v[0], v[1]};
            } else if (token == "$ANGLE" && v[0] > 0 && v[0] < 180 &&
                       (n == 1 || (n == 2 && v[1] > 0 && v[1] < 180))) {
                def.angle = {v[0], v[1]};
            } else if (token == "$ROTATE" && n == 1 && std::abs(v[0]) <= 120) {
                def.rpm = v[0];
            } else if (token == "$BLINK") {
                const float every = v[0], lit = n >= 2 ? v[1] : every / 2, start = v[2];
                if (every < .05f || every > 3600 || lit <= 0 || lit > every || start < 0 || start >= every) return;
                // The authored delay in seconds is the complement of Core's phase advance.
                light.blink_period = every;
                light.blink_on = std::clamp(static_cast<float>(static_cast<double>(lit) / every), 1e-6f, 1.f);
                light.blink_phase = start == 0 ? 0.f :
                    std::clamp(static_cast<float>(1. - static_cast<double>(start) / every), 0.f, .9999f);
            }
        }
    }

    bool finish(std::set<std::string>& placements) {
        auto& light = def.lamp.light;
        // The flag may occur after the strength. Legacy $SHAPE blocks have no fixture.
        if (malformed || def.fixture.empty() || !position || !strength || (!light.far_lamp && light.strength > 12000))
            return false;
        std::string key = upper(def.fixture);
        if (key == "NONE") {
            def.fixture = key;
            light.bulb = true;
            light.far_lamp = false;
            light.strength = std::min(light.strength, 50.f);
            def.rpm = 0;
            def.angle = def.turn = {};
        }
        // Match LampTag's millimetres and thousandths of a degree, including negative zero.
        for (const auto* vector : {&def.pose.position, &def.pose.rotation}) {
            for (const float value : *vector) {
                char buffer[64];
                const auto [end, ec] = std::to_chars(buffer, buffer + sizeof buffer, value, std::chars_format::fixed, 3);
                if (ec != std::errc{}) return false;
                const std::string_view number(buffer, static_cast<std::size_t>(end - buffer));
                key += ' ';
                key += number == "-0.000" ? "0.000" : number;
            }
        }
        return placements.insert(std::move(key)).second;
    }
};

} // namespace

std::vector<BuildingLamp> read_fixture_definitions(const std::filesystem::path& ini) {
    std::ifstream input(ini);
    std::vector<BuildingLamp> result;
    std::set<std::string> placements;
    std::optional<Block> block;
    std::string storage;
    while (std::getline(input, storage)) {
        std::string_view line(storage);
        if (line.starts_with("\xef\xbb\xbf")) line.remove_prefix(3);
        const auto first = word(line);
        if (first.empty()) continue;
        if (first.front() != '$') {
            if (block && upper(first) == "END") block.reset();
            continue;
        }
        const auto token = upper(first);
        if (token == "$WORLDLIGHT.LAMP") {
            const bool nested = block.has_value();
            block.emplace().malformed = nested;
        } else if (token == "$WORLDLIGHT.LAMP_ADD") {
            if (block && block->finish(placements)) result.push_back(std::move(block->def));
            block.reset();
        } else if (block) {
            if (token.starts_with("$TYPE_") || token.starts_with("$CORE.") || token == "$NAME")
                block.reset();
            else block->read(token, line);
        }
    }
    return result;
}

} // namespace native_viewer
