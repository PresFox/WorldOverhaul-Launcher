#pragma once

#include <array>
#include <filesystem>
#include <string>
#include <vector>

namespace native_viewer {

struct VehicleCargoSlot {
    bool joint{};
    bool vehicle{};
    std::string bone;
    std::array<float, 3> rotation{};  // Authored pitch (X), yaw (Y), roll (Z) in radians.
    std::array<float, 3> min_position{}, max_position{};
    std::array<float, 3> min_scale{}, max_scale{};
};

// Resource slots preserve authored fill endpoints. Carried-vehicle slots have only bounds, ordered
// per axis as in the game. A malformed block produces a diagnostic and is skipped.
[[nodiscard]] std::vector<VehicleCargoSlot> read_vehicle_cargo(const std::filesystem::path& script,
    std::vector<std::string>& diagnostics);

} // namespace native_viewer
