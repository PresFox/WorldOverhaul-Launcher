#pragma once

#include "citizens/looks_data.h"

#include <cstdint>

// One look pick for one citizen (docs/PROPOSAL_CORE_CITIZEN_LOOKS.md 2.3 and
// section 3 "Day outfit", "Ageing quirk"): the day outfit, kept for the game
// day, and what the purpose wears and plays. Pure logic over looks_data: no
// engine; the random numbers and which assets loaded come from the caller
// (the runtime: the game's C3DRandom_* and the loaded models and materials).
namespace world_overhaul::core::citizens::looks {

// The game's own random numbers (C3DRandom_Float: rand() / 32767 * (b - a) + a,
// b included; C3DRandom_Int: rand() % n).
struct Random final {
    float (*real)(float low, float high) noexcept {};
    std::uint32_t (*integer)(std::uint32_t count) noexcept {};
};

// What loaded for this world. Null functions: everything did.
struct Availability final {
    const void* context{};
    bool (*model)(const void* context, std::uint32_t model) noexcept {};
    bool (*material)(const void* context, const FileRef& material) noexcept {};
};

// What Core keeps per citizen (not saved; cleared when the citizen is removed
// and when the world ends).
struct CitizenLook final {
    std::int64_t day{-1};          // the game day of the day outfit (year * 365 + day of year)
    Path dayPath;
    const Outfit* dayOutfit{};
    std::uint32_t dayMaterial{};   // into dayOutfit->materials
    const Purpose* purpose{};      // of the last pick
    Path purposePath;              // its tree's path (temperature hysteresis)
};

// The pick: a model, the material it wears and the clips it may play, best
// first (ClipsFor). model is NoNode only when no outfit at all is usable.
struct Pick final {
    std::uint32_t model{NoNode};
    const FileRef* material{};
    ClipCandidates clips;
};

// The deepest node on the path with an outfit whose model loaded and that
// has a usable material (or wears the day material), or null.
[[nodiscard]] const std::vector<Outfit>* DeepestUsableLooks(const Data& data, const Path& path,
    const Availability& availability) noexcept;

// Picks for `purpose` on `day`. The day outfit is drawn again when the day
// changed, the day tree's path changed, or the outfit is not usable; a
// purpose outfit is drawn at every pick, as the game draws its pools. An
// outfit is drawn by weight, then one of its usable materials evenly.
[[nodiscard]] Pick Choose(const Data& data, const Purpose& purpose, const Facts& facts, std::int64_t day,
    CitizenLook& state, const Random& random, const Availability& availability) noexcept;

}  // namespace world_overhaul::core::citizens::looks
