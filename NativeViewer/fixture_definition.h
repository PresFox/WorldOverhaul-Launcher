#pragma once

#include "fixture_scene.h"
#include <array>
#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {

// The mount is in building space. The catalogue supplies the emitter in the
// fixture's own space, the beam limits, and the strength cap for this era.
struct BuildingLamp {
    std::string fixture, group;
    FixturePose pose;
    PreviewLamp lamp;
    float rpm{};
    std::array<float, 2> turn{}, angle{}; // swivel/tilt and cone/0 or horizontal/vertical
};

// Resolve fixture IDs before counting the 64 building parts and 256 lamps.
[[nodiscard]] std::vector<BuildingLamp> read_fixture_definitions(const std::filesystem::path& ini);

} // namespace native_viewer
