#pragma once
// The builder's own rule constants (user decisions 2026-10-15, changed 2026-10-19): every key has a shipped default in
// code (builder_constants_defaults.inl, Defaults()). config/infrastructure/builder_constants.ini is optional: the
// infrastructure registry loads its overrides (`$KEY NUMBER`, InfrastructureRegistry::GetBuilderConstant) and
// builder_constants_live.cpp resolves defaults plus overrides once per registry generation into a flat table indexed
// by Key. Values a definition holds (widths, offsets, radii, slopes, models, recipes) are read from the registry, never
// from this table.
//
// With a published table every key is present, so a lookup fails only when no table is published (before the registry
// exists, after shutdown) or when a value does not fit the caller's type (not_integer, not_switch). The site then
// refuses the work with MissingToken (`builder_constant_missing`) and the Require* helpers log the key (severity 2,
// once per key, reason and registry generation).
//
// Pure: no Windows, native or registry header (WorldOverhaulRoadBuilderCore). builder_constants_live.cpp publishes the
// table of the current registry generation through SetProvider; offline tests install their own table
// (tests/builder_constants_fixture.h). Any thread: a published table is immutable.
#include <array>
#include <bitset>
#include <cstddef>
#include <cstdint>
#include <optional>
#include <span>
#include <string>
#include <string_view>
#include <vector>

namespace wo_infrastructure::builder::builder_core::constants {

enum class Key : std::uint16_t {
#define BUILDER_CONSTANT(name) name,
#include "builder/core/builder_constant_keys.inl"
#undef BUILDER_CONSTANT
};

inline constexpr std::size_t KeyCount = 0
#define BUILDER_CONSTANT(name) +1
#include "builder/core/builder_constant_keys.inl"
#undef BUILDER_CONSTANT
    ;

// The refusal token of a site that lacks a constant it needs.
inline constexpr const char* MissingToken = "builder_constant_missing";

// The INI name of a key without '$', e.g. "ROAD_MIN_LENGTH".
[[nodiscard]] std::string_view Name(Key key) noexcept;
// The key of an INI name (ASCII case-insensitive, without '$'). nullopt: unknown name.
[[nodiscard]] std::optional<Key> Find(std::string_view name) noexcept;

// One value per key, present or not. Immutable once published.
class Table final {
public:
    [[nodiscard]] std::optional<double> Get(Key key) const noexcept;
    void Set(Key key, double value) noexcept;
    [[nodiscard]] std::size_t PresentCount() const noexcept { return present_.count(); }
    std::uint64_t generation{};   // the registry generation the table was built from (0 in tests)

private:
    std::array<double, KeyCount> values_{};
    std::bitset<KeyCount> present_{};
};

// The shipped defaults: every key present (builder_constants_defaults.inl; a compile-time check holds one per key).
[[nodiscard]] const Table& Defaults() noexcept;

// One `$NAME value` entry the registry read from the optional builder_constants.ini.
struct OverrideEntry final {
    std::string_view name;
    double value{};
};
// What ApplyOverrides did. unknown: no such key (ignored). invalid: a non-finite value or a key given twice (the first
// occurrence wins). The name lists hold at most the first MaximumListedNames of each.
inline constexpr std::size_t MaximumListedNames = 8;
struct OverrideResult final {
    std::size_t overrides{};
    std::size_t unknown{};
    std::size_t invalid{};
    std::vector<std::string> unknownNames;
    std::vector<std::string> invalidNames;
};
// The defaults with each valid entry replacing its key's value (generation stays 0; the caller sets it).
[[nodiscard]] Table ApplyOverrides(std::span<const OverrideEntry> entries, OverrideResult& result);

// The table of the current registry generation, or nullptr (nothing published).
using Provider = const Table* (*)() noexcept;
// Logs one failed lookup. `reason` and `site` are static strings.
using Reporter = void (*)(Key key, const char* reason, const char* site) noexcept;
// Installs the provider and the reporter (either may be null). The live module installs both at configure and clears
// them at shutdown; tests install a fixture table.
void SetProvider(Provider provider, Reporter reporter) noexcept;
[[nodiscard]] const Table* Current() noexcept;

// The value of `key` in the current table. nullopt: no table or the key is missing. Not reported.
[[nodiscard]] std::optional<double> Get(Key key) noexcept;

// The value as the caller's type, reported when it fails (reason "missing", "not_integer", "not_switch"). nullopt: the
// caller refuses with MissingToken (or its own refusal) and builds nothing that needs the value.
[[nodiscard]] std::optional<float> RequireFloat(Key key, const char* site) noexcept;
[[nodiscard]] std::optional<double> RequireDouble(Key key, const char* site) noexcept;
// An integral value in the int32 range.
[[nodiscard]] std::optional<std::int32_t> RequireInt(Key key, const char* site) noexcept;
// Exactly 0 or 1.
[[nodiscard]] std::optional<bool> RequireSwitch(Key key, const char* site) noexcept;
// Reports a failed lookup through the installed reporter (no-op without one).
void Report(Key key, const char* reason, const char* site) noexcept;

// ---- minimum piece length -------------------------------------------------------------------------------------
// The plan distance between a new piece's two end points must be at least the value of this key, else the builder
// refuses `too_short` (native 1404FCAF0:4369-4386). nullopt: the manager has no builder minimum (2 and 3 are
// building-derived; air roads 0xD use their definition's $MIN_LENGTH; any other manager has no managed builder).
[[nodiscard]] std::optional<Key> MinimumLengthKey(std::int32_t managerType) noexcept;

}  // namespace wo_infrastructure::builder::builder_core::constants
