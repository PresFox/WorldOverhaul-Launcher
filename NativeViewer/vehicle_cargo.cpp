#include "vehicle_cargo.h"

#include <algorithm>
#include <charconv>
#include <cmath>
#include <fstream>
#include <iterator>
#include <string_view>
#include <utility>

namespace native_viewer {
namespace {

constexpr std::size_t max_file_bytes = 512 * 1024;
constexpr std::size_t max_slots = 512, max_diagnostics = 80, max_bone_bytes = 66;
constexpr float max_component_magnitude = 1'000'000.0f;

struct Token {
    std::string_view text;
    std::size_t line{};
    bool quoted{};
};

bool whitespace(char c) {
    return c == ' ' || c == '\t' || c == '\n' || c == '\r' || c == '\f' || c == '\v';
}

struct TokenReader {
    std::string_view rest;
    std::size_t line = 1;

    bool comment() const {
        return rest.starts_with("//") || rest.starts_with('#') || rest.starts_with(';');
    }

    void skip_trivia() {
        while (!rest.empty()) {
            if (whitespace(rest.front())) {
                if (rest.front() == '\n' || (rest.front() == '\r' && !rest.starts_with("\r\n"))) ++line;
                rest.remove_prefix(1);
            } else if (comment()) {
                rest.remove_prefix(std::min(rest.find_first_of("\r\n"), rest.size()));
            } else {
                break;
            }
        }
    }

    Token next() {
        skip_trivia();
        if (rest.empty()) return {};
        const auto start = rest;
        if (rest.starts_with('"')) {
            const auto end = rest.find_first_of("\"\r\n", 1);
            if (end != std::string_view::npos && rest[end] == '"') {
                rest.remove_prefix(end + 1);
                return {start.substr(1, end - 1), line, true};
            }
            rest.remove_prefix(std::min(end, rest.size()));
        } else {
            do {
                rest.remove_prefix(1);
            } while (!rest.empty() && !whitespace(rest.front()) && !comment());
        }
        return {start.substr(0, start.size() - rest.size()), line};
    }
};

bool is_word(Token token, std::string_view expected) {
    const auto upper = [](char c) { return c >= 'a' && c <= 'z' ? c - 'a' + 'A' : c; };
    return !token.quoted && std::equal(token.text.begin(), token.text.end(), expected.begin(), expected.end(),
        [&](char a, char b) { return upper(a) == upper(b); });
}

bool read_number(Token token, float& value) {
    if (token.quoted || token.text.empty() || token.text.size() > 64) return false;
    if (token.text.starts_with('+')) {
        token.text.remove_prefix(1);
        if (token.text.empty() || token.text.starts_with('-')) return false;
    }
    std::string normalized(token.text);
    std::replace(normalized.begin(), normalized.end(), ',', '.');
    const char* const end = normalized.data() + normalized.size();
    const auto [next, error] = std::from_chars(normalized.data(), end, value);
    return error == std::errc{} && next == end && std::isfinite(value) && std::abs(value) <= max_component_magnitude;
}

bool read_vector(TokenReader& tokens, std::array<float, 3>& result) {
    return read_number(tokens.next(), result[0]) && read_number(tokens.next(), result[1]) &&
        read_number(tokens.next(), result[2]);
}

struct CargoDirective {
    std::string_view name;
    bool joint{}, vehicle{}, bone{};
};

constexpr CargoDirective directives[]{
    {"$RESOURCE_VISUALIZATION"},
    {"$RESOURCE_VISUALIZATION_JOINT", true},
    {"$RESOURCE_VISUALIZATION_BONE", false, false, true},
    {"$CARGOVEHICLE_VISUALIZATION", false, true},
    {"$CARGOVEHICLE_VISUALIZATION_JOINT", true, true},
};

std::string_view read_slot(TokenReader& tokens, const CargoDirective& directive, VehicleCargoSlot& slot) {
    slot.joint = directive.joint;
    slot.vehicle = directive.vehicle;
    if (directive.bone) {
        const auto bone = tokens.next().text;
        if (bone.empty() || bone.size() > max_bone_bytes || bone.starts_with('$') || bone.find('"') != bone.npos)
            return "expected a bone name of at most 66 bytes";
        slot.bone = bone;
    }

    Token label = tokens.next();
    // Stock open_bfv501 and open_bfv901 omit the rotation row. Their authored endpoints still define the cargo.
    if (!directive.vehicle && is_word(label, "rotation")) {
        if (!read_vector(tokens, slot.rotation)) return "expected three finite rotation values";
        label = tokens.next();
    }
    if (!is_word(label, "min") || !read_vector(tokens, slot.min_position)) return "expected min followed by a position";
    if (!directive.vehicle && !read_vector(tokens, slot.min_scale)) return "expected three min scale values";

    label = tokens.next();
    // The game discards both labels for vehicle bounds. Stock container_ship_medium uses min twice in one block.
    if ((!is_word(label, "max") && !(directive.vehicle && is_word(label, "min"))) ||
        !read_vector(tokens, slot.max_position)) return "expected max followed by a position";
    if (!directive.vehicle && !read_vector(tokens, slot.max_scale)) return "expected three max scale values";

    if (directive.vehicle) {
        for (std::size_t axis = 0; axis < 3; ++axis) {
            if (slot.min_position[axis] > slot.max_position[axis])
                std::swap(slot.min_position[axis], slot.max_position[axis]);
        }
    }
    return {};
}

} // namespace

std::vector<VehicleCargoSlot> read_vehicle_cargo(const std::filesystem::path& script,
    std::vector<std::string>& diagnostics) {
    const auto path_utf8 = script.generic_u8string();
    const std::string path(path_utf8.begin(), path_utf8.end());
    std::error_code error;
    if (!std::filesystem::is_regular_file(script, error)) {
        diagnostics.push_back(path + ": cannot open vehicle script");
        return {};
    }

    std::ifstream input(script, std::ios::binary);
    std::string data(max_file_bytes + 1, '\0');
    input.read(data.data(), static_cast<std::streamsize>(data.size()));
    if (input.bad() || !input.eof()) {
        diagnostics.push_back(path + (input ? ": vehicle script is too large" : ": cannot read vehicle script"));
        return {};
    }
    data.resize(static_cast<std::size_t>(input.gcount()));
    if (data.find('\0') != std::string::npos) {
        diagnostics.push_back(path + ": vehicle script contains a NUL byte");
        return {};
    }

    TokenReader tokens{data};
    if (tokens.rest.starts_with("\xEF\xBB\xBF")) tokens.rest.remove_prefix(3);
    std::vector<VehicleCargoSlot> slots;
    std::size_t errors = 0;
    for (Token token = tokens.next(); token.line; token = tokens.next()) {
        if (is_word(token, "$END") || is_word(token, "END")) break;
        const auto directive = std::find_if(std::begin(directives), std::end(directives),
            [&](const CargoDirective& candidate) { return is_word(token, candidate.name); });
        if (directive == std::end(directives)) continue;
        if (slots.size() == max_slots) {
            diagnostics.push_back(path + ": cargo visualization limit exceeded");
            break;
        }

        // A failed operand read may have seen the next directive. Commit the cursor only on success.
        auto operands = tokens;
        VehicleCargoSlot slot;
        const auto problem = read_slot(operands, *directive, slot);
        if (problem.empty()) {
            tokens = operands;
            slots.push_back(std::move(slot));
        } else if (errors++ < max_diagnostics) {
            diagnostics.push_back(path + ":" + std::to_string(token.line) + ": " + std::string(directive->name) +
                ": " + std::string(problem));
        }
    }
    if (errors > max_diagnostics) diagnostics.push_back(path + ": additional malformed cargo visualizations omitted");
    return slots;
}

} // namespace native_viewer
