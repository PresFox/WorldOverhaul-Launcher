#pragma once

#include <cstddef>
#include <filesystem>
#include <string>
#include <string_view>
#include <vector>

// Core's persistent number ledgers: a name keeps its number across game starts,
// reordering and removal, a new name gets the next free number, and a number is
// never given to another name. Saves rely on them (a construction phase's kind,
// a building's type), so a ledger that cannot be read is never regenerated.
// Shared by the construction registry (construction_registry.cpp:
// state/core/vehicle_skills.state, construction_phases.state and
// construction_owners.state) and the component building types
// (buildings/component_types.cpp: state/core/building_type_ids.state). Martijn,
// 2026-10-20: "reuse or generalize that ledger code, do not write a third
// ledger implementation".
//
// Text state files (WorldOverhaul/AGENTS.md "State and generated files"): the
// StateHeader line, a $FORMAT_VERSION token, one row per line, '#' comment
// lines, written atomically (a sibling temporary file, read back, then
// replaced). Package-internal C++; the functions throw (Failure or
// std::runtime_error), their callers catch.
namespace world_overhaul::core::ledger {

inline constexpr std::string_view StateHeader = "# GENERATED WORLDOVERHAUL STATE - DO NOT EDIT";

// A rejected file or row: the line (0 when the file as a whole) and why.
struct Failure {
    std::size_t line;
    std::string reason;
};

// One assigned number.
struct Identity {
    std::string name;
    int id{};
};

// One non-comment line of a ledger: its words in ASCII upper case (a leading
// UTF-8 BOM skipped, blank and '#' lines dropped).
struct Row {
    std::size_t number{};
    std::vector<std::string> words;
};

[[nodiscard]] std::string Canonical(std::string_view text);
// A-Z, 0-9 and _, at least one character.
[[nodiscard]] bool Identifier(std::string_view value) noexcept;
// A bare identifier or one <OWNER>.<NAME> pair.
[[nodiscard]] bool LedgerName(std::string_view value) noexcept;

[[nodiscard]] std::vector<Row> Rows(std::string_view text);

// The whole file; throws std::runtime_error when it cannot be read.
[[nodiscard]] std::string ReadFile(const std::filesystem::path& file);
// Writes `text` through a sibling ".tmp" file that is read back before it
// replaces `file` (MoveFileEx, write-through). Nothing is written when the file
// already holds exactly `text`. Throws std::runtime_error on any failure.
void WriteFileAtomic(const std::filesystem::path& file, std::string_view text);

// Every name a canonical ledger name, every number at least `minimum`, no name
// and no number twice; else throws Failure (line 0): a corrupt ledger is never
// regenerated, since that would renumber what saves hold.
void ValidateIdentities(const std::vector<Identity>& ids, int minimum);
// The number of `name`: its row's, or a new row with the next free number (one
// above the highest assigned, at least `minimum`), appended. Throws Failure
// when the number space is exhausted.
[[nodiscard]] int Allocate(std::vector<Identity>& ids, const std::string& name, int minimum);

}  // namespace world_overhaul::core::ledger
