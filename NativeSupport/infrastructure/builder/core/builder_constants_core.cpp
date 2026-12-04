#include "builder/core/builder_constants.h"

#include <atomic>
#include <cmath>
#include <limits>

// Pure half of builder_constants.h (WorldOverhaulRoadBuilderCore).

namespace wo_infrastructure::builder::builder_core::constants {
namespace {

constexpr std::array<std::string_view, KeyCount> Names{{
#define BUILDER_CONSTANT(name) std::string_view(#name),
#include "builder/core/builder_constant_keys.inl"
#undef BUILDER_CONSTANT
}};

// Every key has exactly one default (builder_constants_defaults.inl): a missing, duplicated or unknown name fails here.
constexpr bool DefaultsCoverEveryKeyOnce() noexcept {
    std::array<std::uint8_t, KeyCount> seen{};
    std::size_t entries = 0;
#define BUILDER_CONSTANT_VALUE(name, value) \
    ++entries;                              \
    ++seen[static_cast<std::size_t>(Key::name)];
#include "builder/core/builder_constants_defaults.inl"
#undef BUILDER_CONSTANT_VALUE
    if (entries != KeyCount) return false;
    for (const auto count : seen)
        if (count != 1) return false;
    return true;
}
static_assert(DefaultsCoverEveryKeyOnce(), "builder_constants_defaults.inl must hold exactly one default per key");

std::atomic<Provider> g_provider{nullptr};
std::atomic<Reporter> g_reporter{nullptr};

constexpr char Fold(const char character) noexcept {
    return character >= 'a' && character <= 'z' ? static_cast<char>(character - 'a' + 'A') : character;
}

bool EqualFolded(const std::string_view left, const std::string_view right) noexcept {
    if (left.size() != right.size()) return false;
    for (std::size_t index = 0; index < left.size(); ++index)
        if (Fold(left[index]) != Fold(right[index])) return false;
    return true;
}

std::optional<double> Finite(const Key key, const char* site) noexcept {
    const auto value = Get(key);
    if (!value || !std::isfinite(*value)) {
        Report(key, "missing", site);
        return std::nullopt;
    }
    return value;
}

}  // namespace

std::string_view Name(const Key key) noexcept {
    const auto index = static_cast<std::size_t>(key);
    return index < KeyCount ? Names[index] : std::string_view{};
}

std::optional<Key> Find(const std::string_view name) noexcept {
    for (std::size_t index = 0; index < KeyCount; ++index)
        if (EqualFolded(Names[index], name)) return static_cast<Key>(index);
    return std::nullopt;
}

std::optional<double> Table::Get(const Key key) const noexcept {
    const auto index = static_cast<std::size_t>(key);
    if (index >= KeyCount || !present_.test(index)) return std::nullopt;
    return values_[index];
}

void Table::Set(const Key key, const double value) noexcept {
    const auto index = static_cast<std::size_t>(key);
    if (index >= KeyCount) return;
    values_[index] = value;
    present_.set(index);
}

const Table& Defaults() noexcept {
    static const Table table = [] {
        Table built;
#define BUILDER_CONSTANT_VALUE(name, value) built.Set(Key::name, value);
#include "builder/core/builder_constants_defaults.inl"
#undef BUILDER_CONSTANT_VALUE
        return built;
    }();
    return table;
}

Table ApplyOverrides(const std::span<const OverrideEntry> entries, OverrideResult& result) {
    result = OverrideResult{};
    Table table = Defaults();
    std::bitset<KeyCount> given;
    const auto note = [](std::vector<std::string>& names, const std::string_view name) {
        if (names.size() < MaximumListedNames) names.emplace_back(name);
    };
    for (const auto& entry : entries) {
        const auto key = Find(entry.name);
        if (!key) {
            ++result.unknown;
            note(result.unknownNames, entry.name);
            continue;
        }
        const auto index = static_cast<std::size_t>(*key);
        if (!std::isfinite(entry.value) || given.test(index)) {
            ++result.invalid;
            note(result.invalidNames, entry.name);
            continue;
        }
        given.set(index);
        table.Set(*key, entry.value);
        ++result.overrides;
    }
    return table;
}

void SetProvider(const Provider provider, const Reporter reporter) noexcept {
    g_reporter.store(reporter, std::memory_order_release);
    g_provider.store(provider, std::memory_order_release);
}

const Table* Current() noexcept {
    const auto provider = g_provider.load(std::memory_order_acquire);
    return provider ? provider() : nullptr;
}

std::optional<double> Get(const Key key) noexcept {
    const auto* table = Current();
    return table ? table->Get(key) : std::nullopt;
}

void Report(const Key key, const char* reason, const char* site) noexcept {
    if (const auto reporter = g_reporter.load(std::memory_order_acquire))
        reporter(key, reason ? reason : "missing", site ? site : "");
}

std::optional<double> RequireDouble(const Key key, const char* site) noexcept { return Finite(key, site); }

std::optional<float> RequireFloat(const Key key, const char* site) noexcept {
    const auto value = Finite(key, site);
    if (!value) return std::nullopt;
    const auto narrowed = static_cast<float>(*value);
    if (!std::isfinite(narrowed)) {
        Report(key, "missing", site);
        return std::nullopt;
    }
    return narrowed;
}

std::optional<std::int32_t> RequireInt(const Key key, const char* site) noexcept {
    const auto value = Finite(key, site);
    if (!value) return std::nullopt;
    if (std::trunc(*value) != *value || *value < static_cast<double>(std::numeric_limits<std::int32_t>::min()) ||
        *value > static_cast<double>(std::numeric_limits<std::int32_t>::max())) {
        Report(key, "not_integer", site);
        return std::nullopt;
    }
    return static_cast<std::int32_t>(*value);
}

std::optional<bool> RequireSwitch(const Key key, const char* site) noexcept {
    const auto value = Finite(key, site);
    if (!value) return std::nullopt;
    if (*value != 0.0 && *value != 1.0) {
        Report(key, "not_switch", site);
        return std::nullopt;
    }
    return *value == 1.0;
}

std::optional<Key> MinimumLengthKey(const std::int32_t managerType) noexcept {
    switch (managerType) {
    case 0x0: return Key::ROAD_MIN_LENGTH;
    case 0x1: return Key::RAIL_MIN_LENGTH;
    case 0x4: return Key::FOOTPATH_MIN_LENGTH;
    case 0x5: return Key::FACTORY_MIN_LENGTH;
    case 0x6: return Key::CONVEYOR_MIN_LENGTH;
    case 0x7: return Key::INDUSTRIAL_PIPE_MIN_LENGTH;
    case 0x8: return Key::HV_MIN_LENGTH;
    case 0x9: return Key::LV_MIN_LENGTH;
    case 0xC: return Key::CABLEWAY_MIN_LENGTH;
    case 0xE: return Key::HEATING_MIN_LENGTH;
    case 0xF: return Key::FENCE_MIN_LENGTH;
    case 0x10: return Key::WATER_MIN_LENGTH;
    default: return std::nullopt;
    }
}

}  // namespace wo_infrastructure::builder::builder_core::constants
