#pragma once

// The enhanced-visuals name table (docs/LOADER_CORE_API_SPEC.md 9.11.10,
// docs/agent-work/enhanced-visuals/PLAN.md section 4): which C3D path names
// Core swaps for Lex713's files in vfx/core/enhanced. PURE: standard library
// only (no Windows, host or Core header), so the offline test links this file
// alone. The hook is enhanced_visuals.h.
//
// Rows are built once from the relative paths found under the enhanced root
// ("/" separators, the real case kept):
//   redirect rows  tiles_normal/<x>.dds, grass/<x>.dds, weathers/<x>.ini, directly
//                  in those folders (folder and extension without case):
//                  key = the media-relative name, lowercase, "/";
//                  value = "../WorldOverhaul/vfx/core/enhanced/" + the path in its real case.
//   alias rows     for every weathers/<x>.dds: key
//                  "../worldoverhaul/vfx/core/enhanced/weathers/<x>.ddsx" (the
//                  game appends "x" to the sky names, research
//                  2026-11-07_TEXTURE_NAME_SPELLINGS.md) -> the .dds value. A
//                  sky .dds gets NO redirect row: the stock name
//                  weathers/<x>.dds must pass through.
//   winter rows    weathers/<x>_winter.ini (folder, extension and the "_winter"
//                  suffix without case): a WINTER variant of the key
//                  weathers/<x>.ini; value = the variant's path in its real case.
//                  It is not a redirect for its own name (the game never asks for
//                  <x>_winter.ini: that key stays un-hit). Lookup(name, true)
//                  prefers the winter row of a key; Lookup(name, false) never
//                  returns one. A winter row without a base row <x>.ini is valid:
//                  in winter it redirects the stock name, otherwise the name
//                  passes through.
// Everything else (CREDITS.txt, manifests, subfolders, other extensions,
// non-ASCII or control characters) is ignored.
//
// Lookup runs inside the game's path resolver (a hot detour): no allocation,
// no lock, no exception; it normalises (ASCII lowercase, "\" to "/") into a
// fixed stack buffer. The build and TakeUsed allocate and run outside it.
// Values live in the table's own storage: returned pointers stay valid for the
// table's lifetime. The table is immutable after construction except the
// per-row used bits (atomics).

#include <atomic>
#include <cstddef>
#include <memory>
#include <string>
#include <vector>

namespace world_overhaul::core::assets::enhanced_visuals {

// What the engine path is prefixed with: C3D paths are relative to media_soviet
// and WorldOverhaul is its sibling.
inline constexpr char EnhancedPrefix[] = "../WorldOverhaul/vfx/core/enhanced/";
// C3DPath_GetFullPath copies its input into a 208-byte buffer without a length
// check: 207 characters is the longest certainly safe name (S1b). A looked-up
// name longer than this passes through, and a row whose value
// would be this long or longer is not built.
inline constexpr std::size_t MaxNameChars = 207;

class Table final {
public:
    // Builds the rows from relative paths ("tiles_normal/grass2.dds", "\" also
    // accepted). May throw (allocation); build outside the hook.
    explicit Table(const std::vector<std::string>& relativePaths);
    Table(const Table&) = delete;
    Table& operator=(const Table&) = delete;

    // The replacement name for `in`, or nullptr (pass the name through). With
    // `winter` set and a winter row for the key, that row's value; otherwise
    // the normal row's. Sets the used bit of the row returned. Thread-safe,
    // allocation-free. The default (not winter) is for the offline test; the
    // hook passes the season.
    [[nodiscard]] const char* Lookup(const char* in, bool winter = false) const noexcept;

    // Rows built (redirect, alias and winter): one per shipped file.
    [[nodiscard]] std::size_t RowCount() const noexcept { return rows_.size(); }
    [[nodiscard]] std::size_t RedirectCount() const noexcept { return redirects_; }
    [[nodiscard]] std::size_t WinterCount() const noexcept { return winters_; }
    [[nodiscard]] std::size_t AliasCount() const noexcept { return rows_.size() - redirects_ - winters_; }

    // The relative paths (real case, e.g. "weathers/day1.dds") of the rows hit
    // since the last call, sorted; the bits are cleared. Outside the hook.
    [[nodiscard]] std::vector<std::string> TakeUsed();

private:
    struct Row final {
        std::string key;    // normalised name Lookup compares
        std::string value;  // the replacement, with EnhancedPrefix
        std::string name;   // the relative path in its real case
        bool alias{};
        bool winter{};      // a winter variant of `key` (see the header comment)
    };
    void AddPath(const std::string& path);

    std::vector<Row> rows_;  // sorted by (key, winter), unique per (key, winter)
    std::size_t redirects_{};  // neither alias nor winter
    std::size_t winters_{};
    std::unique_ptr<std::atomic<bool>[]> used_;  // parallel to rows_
};

}  // namespace world_overhaul::core::assets::enhanced_visuals
