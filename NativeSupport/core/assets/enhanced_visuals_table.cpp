// The enhanced-visuals name table. Contract: enhanced_visuals_table.h.

#include "enhanced_visuals_table.h"

#include <algorithm>
#include <cstddef>
#include <string_view>
#include <utility>

namespace world_overhaul::core::assets::enhanced_visuals {
namespace {

constexpr std::string_view TilesFolder = "tiles_normal";
constexpr std::string_view GrassFolder = "grass";
constexpr std::string_view WeathersFolder = "weathers";
constexpr std::string_view WinterSuffix = "_winter";

// ASCII lowercase and "\" to "/": the one spelling keys and lookups compare in.
[[nodiscard]] constexpr char Fold(const char character) noexcept {
    if (character == '\\') return '/';
    if (character >= 'A' && character <= 'Z') return static_cast<char>(character - 'A' + 'a');
    return character;
}

[[nodiscard]] std::string Folded(const std::string_view text) {
    std::string folded;
    folded.reserve(text.size());
    for (const char character : text) folded.push_back(Fold(character));
    return folded;
}

// What a name must start with (folded) to be a candidate at all.
[[nodiscard]] bool KnownPrefix(const std::string_view name) noexcept {
    return name.starts_with("tiles_normal/") || name.starts_with("grass/") || name.starts_with("weathers/") ||
        name.starts_with("../worldoverhaul/vfx/core/enhanced/");
}

}  // namespace

Table::Table(const std::vector<std::string>& relativePaths) {
    for (const std::string& path : relativePaths) AddPath(path);
    std::sort(rows_.begin(), rows_.end(), [](const Row& left, const Row& right) {
        return left.key != right.key ? left.key < right.key : left.winter < right.winter;
    });
    rows_.erase(std::unique(rows_.begin(), rows_.end(),
                    [](const Row& left, const Row& right) {
                        return left.key == right.key && left.winter == right.winter;
                    }),
        rows_.end());
    winters_ = static_cast<std::size_t>(
        std::count_if(rows_.begin(), rows_.end(), [](const Row& row) { return row.winter; }));
    redirects_ = static_cast<std::size_t>(
        std::count_if(rows_.begin(), rows_.end(), [](const Row& row) { return !row.alias && !row.winter; }));
    used_ = std::make_unique<std::atomic<bool>[]>(rows_.size());
    for (std::size_t index = 0; index < rows_.size(); ++index) used_[index].store(false, std::memory_order_relaxed);
}

void Table::AddPath(const std::string& original) {
    std::string path = original;
    for (char& character : path) {
        if (character == '\\') character = '/';
        const auto code = static_cast<unsigned char>(character);
        if (code < 0x20 || code > 0x7E) return;  // non-ASCII or control: not a name the engine path can carry
    }
    const std::size_t slash = path.find('/');
    if (slash == std::string::npos || slash == 0 || path.find('/', slash + 1) != std::string::npos) return;
    const std::string folder = Folded(std::string_view(path).substr(0, slash));
    const std::string_view file = std::string_view(path).substr(slash + 1);
    const std::size_t dot = file.rfind('.');
    if (dot == std::string_view::npos || dot == 0 || dot + 1 == file.size()) return;
    const std::string extension = Folded(file.substr(dot + 1));
    const std::string_view stem = file.substr(0, dot);

    Row row;
    row.name = path;
    row.value = std::string(EnhancedPrefix) + path;
    if ((folder == TilesFolder || folder == GrassFolder) && extension == "dds") {
        row.key = folder + "/" + Folded(file);
    } else if (folder == WeathersFolder && extension == "ini") {
        const std::string foldedStem = Folded(stem);
        if (foldedStem.size() > WinterSuffix.size() && std::string_view(foldedStem).ends_with(WinterSuffix)) {
            // weathers/<x>_winter.ini: the winter variant of weathers/<x>.ini.
            row.key = folder + "/" + foldedStem.substr(0, foldedStem.size() - WinterSuffix.size()) + ".ini";
            row.winter = true;
        } else {
            row.key = folder + "/" + Folded(file);
        }
    } else if (folder == WeathersFolder && extension == "dds") {
        // The game loads a sky as <name>x; Core's inis name the shipped .dds.
        row.key = Folded(EnhancedPrefix) + folder + "/" + Folded(stem) + ".ddsx";
        row.alias = true;
    } else {
        return;
    }
    if (row.value.size() >= MaxNameChars || row.key.size() >= MaxNameChars) return;
    rows_.push_back(std::move(row));
}

const char* Table::Lookup(const char* const in, const bool winter) const noexcept {
    if (!in || rows_.empty()) return nullptr;
    // Cheap reject: the first character of "tiles_normal", "grass", "weathers"
    // or "../worldoverhaul/...".
    const char first = Fold(in[0]);
    if (first != 't' && first != 'g' && first != 'w' && first != '.') return nullptr;
    char buffer[MaxNameChars + 1];
    std::size_t length = 0;
    for (; in[length] != '\0'; ++length) {
        if (length >= MaxNameChars) return nullptr;  // too long to be a row, or to swap safely
        buffer[length] = Fold(in[length]);
    }
    const std::string_view name(buffer, length);
    if (!KnownPrefix(name)) return nullptr;
    const auto found = std::lower_bound(rows_.begin(), rows_.end(), name,
        [](const Row& row, const std::string_view value) noexcept { return std::string_view(row.key) < value; });
    if (found == rows_.end() || std::string_view(found->key) != name) return nullptr;
    // The rows of one key are the normal row (if any), then the winter row (if
    // any); `found` is the first of them.
    auto chosen = found;
    if (winter) {
        const auto next = found + 1;
        if (!found->winter && next != rows_.end() && next->winter && next->key == found->key) chosen = next;
    }
    if (chosen->winter && !winter) return nullptr;  // a winter row alone: outside winter the name passes through
    const auto index = static_cast<std::size_t>(chosen - rows_.begin());
    if (!used_[index].load(std::memory_order_relaxed)) used_[index].store(true, std::memory_order_relaxed);
    return chosen->value.c_str();
}

std::vector<std::string> Table::TakeUsed() {
    std::vector<std::string> names;
    for (std::size_t index = 0; index < rows_.size(); ++index)
        if (used_[index].exchange(false, std::memory_order_relaxed)) names.push_back(rows_[index].name);
    std::sort(names.begin(), names.end());
    return names;
}

}  // namespace world_overhaul::core::assets::enhanced_visuals
