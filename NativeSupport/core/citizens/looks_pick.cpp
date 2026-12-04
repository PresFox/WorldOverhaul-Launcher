// One look pick (looks_pick.h).

#include "citizens/looks_pick.h"

namespace world_overhaul::core::citizens::looks {
namespace {

bool ModelUsable(const Availability& availability, const std::uint32_t model) noexcept {
    return !availability.model || availability.model(availability.context, model);
}

bool MaterialUsable(const Availability& availability, const FileRef& material) noexcept {
    return !availability.material || availability.material(availability.context, material);
}

std::uint32_t UsableMaterials(const Outfit& outfit, const Availability& availability) noexcept {
    std::uint32_t count = 0;
    for (const FileRef& material : outfit.materials)
        if (MaterialUsable(availability, material)) ++count;
    return count;
}

bool OutfitUsable(const Outfit& outfit, const Availability& availability) noexcept {
    return ModelUsable(availability, outfit.model) &&
           (outfit.dayMaterials || UsableMaterials(outfit, availability) > 0);
}

// An outfit by weight among the usable ones (null when none is).
const Outfit* DrawOutfit(const std::vector<Outfit>& outfits, const Random& random,
    const Availability& availability) noexcept {
    double total = 0.0;
    const Outfit* last = nullptr;
    for (const Outfit& outfit : outfits) {
        if (!OutfitUsable(outfit, availability)) continue;
        total += outfit.weight;
        last = &outfit;
    }
    if (!last) return nullptr;
    const double draw = random.real ? random.real(0.0f, static_cast<float>(total)) : 0.0;
    double sum = 0.0;
    for (const Outfit& outfit : outfits) {
        if (!OutfitUsable(outfit, availability)) continue;
        sum += outfit.weight;
        if (draw < sum) return &outfit;
    }
    return last;  // draw == total (C3DRandom_Float includes its upper bound)
}

// One of the outfit's usable materials, evenly: its index.
std::uint32_t DrawMaterial(const Outfit& outfit, const Random& random, const Availability& availability) noexcept {
    const std::uint32_t usable = UsableMaterials(outfit, availability);
    std::uint32_t wanted = usable > 1 && random.integer ? random.integer(usable) : 0;
    for (std::uint32_t index = 0; index < outfit.materials.size(); ++index) {
        if (!MaterialUsable(availability, outfit.materials[index])) continue;
        if (wanted-- == 0) return index;
    }
    return 0;
}

}  // namespace

const std::vector<Outfit>* DeepestUsableLooks(const Data& data, const Path& path,
    const Availability& availability) noexcept {
    for (std::uint8_t index = path.length; index-- > 0;) {
        const Node& node = data.nodes[path.nodes[index]];
        for (const Outfit& outfit : node.looks)
            if (OutfitUsable(outfit, availability)) return &node.looks;
    }
    return nullptr;
}

Pick Choose(const Data& data, const Purpose& purpose, const Facts& facts, const std::int64_t day,
    CitizenLook& state, const Random& random, const Availability& availability) noexcept {
    Pick pick;
    // The day outfit: kept for the day while the citizen stays on its branch.
    const Path dayPath = ResolveDay(data, facts, state.dayPath.length ? &state.dayPath : nullptr);
    const bool keep = state.dayOutfit && state.day == day && dayPath == state.dayPath &&
                      OutfitUsable(*state.dayOutfit, availability) &&
                      state.dayMaterial < state.dayOutfit->materials.size() &&
                      MaterialUsable(availability, state.dayOutfit->materials[state.dayMaterial]);
    if (!keep) {
        state.dayOutfit = nullptr;
        state.dayMaterial = 0;
        if (const auto* const looks = DeepestUsableLooks(data, dayPath, availability)) {
            state.dayOutfit = DrawOutfit(*looks, random, availability);
            if (state.dayOutfit) state.dayMaterial = DrawMaterial(*state.dayOutfit, random, availability);
        }
        state.day = day;
        state.dayPath = dayPath;
    }
    const FileRef* const dayMaterial =
        state.dayOutfit && state.dayMaterial < state.dayOutfit->materials.size()
            ? &state.dayOutfit->materials[state.dayMaterial]
            : nullptr;

    // The purpose: its own tree's outfit, else the day outfit.
    const Path* const previous = state.purpose == &purpose && state.purposePath.length ? &state.purposePath : nullptr;
    const Path purposePath = ResolvePurpose(data, purpose, facts, previous);
    const Outfit* outfit = nullptr;
    if (const auto* const looks = DeepestUsableLooks(data, purposePath, availability))
        outfit = DrawOutfit(*looks, random, availability);
    if (outfit && outfit->dayMaterials && !dayMaterial) outfit = nullptr;  // nothing to borrow
    if (outfit) {
        pick.model = outfit->model;
        pick.material = outfit->dayMaterials ? dayMaterial
                                             : &outfit->materials[DrawMaterial(*outfit, random, availability)];
    } else if (state.dayOutfit) {
        pick.model = state.dayOutfit->model;
        pick.material = dayMaterial;
    }
    if (pick.model != NoNode) pick.clips = ClipsFor(data, pick.model, purpose, DeepestClip(data, purposePath));
    state.purpose = &purpose;
    state.purposePath = purposePath;
    return pick;
}

}  // namespace world_overhaul::core::citizens::looks
