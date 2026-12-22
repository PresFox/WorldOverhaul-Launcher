#pragma once

#include "fixture_scene.h"
#include <memory>
#include <string_view>

namespace native_viewer {

struct BuildingLamp;

// One snapshot of the installed worldLight models and strength settings per scene.
class FixtureCatalogue {
public:
    explicit FixtureCatalogue(const std::filesystem::path& mod);
    // worldLight activates the first head in a building definition, and all heads on a loose lamp.
    [[nodiscard]] std::optional<Fixture> build(const BuildingLamp& lamp, std::string_view era, bool loose = false) const;
private:
    struct Data;
    std::shared_ptr<const Data> data_;
};

} // namespace native_viewer
