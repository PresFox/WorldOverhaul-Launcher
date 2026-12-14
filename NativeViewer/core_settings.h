#pragma once

#include <charconv>
#include <cstdint>
#include <filesystem>
#include <fstream>
#include <optional>
#include <string>
#include <string_view>

namespace native_viewer::core_settings {

inline std::string_view trim(std::string_view input) {
    const auto first = input.find_first_not_of(" \t\r");
    if (first == input.npos) return {};
    return input.substr(first, input.find_last_not_of(" \t\r") - first + 1);
}

inline bool equal_ascii(std::string_view input, std::string_view lowercase) {
    if (input.size() != lowercase.size()) return false;
    for (size_t i = 0; i < input.size(); ++i) {
        char c = input[i];
        if (c >= 'A' && c <= 'Z') c += 'a' - 'A';
        if (c != lowercase[i]) return false;
    }
    return true;
}

inline std::optional<std::string> read(std::istream& input, std::string_view lowercase_key) {
    std::optional<std::string> setting;
    std::string line;
    bool first = true;
    while (std::getline(input, line)) {
        std::string_view row = line;
        if (first && row.starts_with("\xEF\xBB\xBF")) row.remove_prefix(3);
        first = false;
        const auto equals = row.find('=');
        if (equals == row.npos || !equal_ascii(trim(row.substr(0, equals)), lowercase_key)) continue;
        if (setting) return {}; // Core rejects duplicate settings.
        auto value = trim(row.substr(equals + 1));
        if (value.size() >= 2 && value.front() == '"' && value.back() == '"')
            value = value.substr(1, value.size() - 2);
        setting.emplace(value);
    }
    return setting;
}

inline std::optional<std::string> read(const std::filesystem::path& mod, std::string_view lowercase_key) {
    std::ifstream input(mod / "config/core/settings.ini");
    return read(input, lowercase_key);
}

inline std::optional<std::int64_t> integer(const std::optional<std::string>& value) {
    if (!value || value->empty()) return {};
    std::int64_t result{};
    const auto end = value->data() + value->size();
    const auto parsed = std::from_chars(value->data(), end, result);
    if (parsed.ec != std::errc{} || parsed.ptr != end) return {};
    return result;
}
}
