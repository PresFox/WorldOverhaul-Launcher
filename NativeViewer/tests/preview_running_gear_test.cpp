#include "preview_running_gear.h"

#include <algorithm>
#include <array>
#include <iostream>
#include <limits>
#include <numbers>
#include <stdexcept>

using namespace native_viewer;

namespace {
void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

SceneVector transform(SceneVector point, const std::array<float, 16>& matrix) {
    return {
        point.x*matrix[0] + point.y*matrix[4] + point.z*matrix[8] + matrix[12],
        point.x*matrix[1] + point.y*matrix[5] + point.z*matrix[9] + matrix[13],
        point.x*matrix[2] + point.y*matrix[6] + point.z*matrix[10] + matrix[14]
    };
}

bool close(SceneVector a, SceneVector b) {
    return std::abs(a.x-b.x) < 1e-5f && std::abs(a.y-b.y) < 1e-5f && std::abs(a.z-b.z) < 1e-5f;
}
}

int main() {
    try {
        constexpr std::array parts{
            PreviewRunningGearPart{0, "body", {{-2,0,-8},{2,5,8}}},
            PreviewRunningGearPart{3, "chass01Shape", {{-1,0,2},{1,2,6}}},
            PreviewRunningGearPart{4, "tire1", {{-1,0,4},{1,2,6}}},
            PreviewRunningGearPart{5, "Tire2", {{-1,0,2},{1,2,4}}},
            PreviewRunningGearPart{8, "chass02Shape", {{-1,0,-6},{1,2,-2}}},
            PreviewRunningGearPart{9, "tire3", {{-1,0,-6},{1,2,-4}}},
            PreviewRunningGearPart{10, "tireFlat", {{-1,1,-1},{1,1,1}}}
        };
        constexpr std::array yaws{PreviewBogieYaw{3, std::numbers::pi_v<float>/2}};
        constexpr double quarter_turn_seconds = (std::numbers::pi_v<double>/2) / 0.27;
        require(preview_running_gear_pose(parts, {}).empty(), "disabled preview uses whole mesh");

        const auto posed = preview_running_gear_pose(parts, {true, 1, quarter_turn_seconds, yaws});
        require(posed.size() == parts.size(), "every drawable appears once");
        for (std::size_t index = 0; index != parts.size(); ++index)
            require(posed[index].index == parts[index].index, "drawable indexes survive in input order");
        require(close(transform({2,3,4}, posed[0].local_matrix), {2,3,4}), "body remains at rest");
        require(close(transform({0,1,4}, posed[1].local_matrix), {0,1,4}), "yaw pivot remains fixed");
        require(close(transform({0,1,5}, posed[1].local_matrix), {1,1,4}), "bogie yaws about its center");
        require(close(transform({0,1,5}, posed[2].local_matrix), {1,1,4}), "axle center follows unique bogie");
        require(close(transform({0,2,5}, posed[2].local_matrix), {2,1,4}), "roll precedes bogie yaw");
        require(close(transform({0,2,3}, posed[3].local_matrix), {0,2,3}), "uppercase Tire remains ordinary geometry");
        require(close(transform({0,2,-5}, posed[5].local_matrix), {0,1,-4}), "rear wheel rolls without yaw");
        require(close(transform({0,1,1}, posed[6].local_matrix), {0,1,1}), "zero-height tire has no roll");

        auto overlapping = parts;
        overlapping[4].bounds.maximum.z = 5;
        const auto ambiguous = preview_running_gear_pose(overlapping, {true, 1, quarter_turn_seconds, yaws});
        require(close(transform({0,1,5}, ambiguous[2].local_matrix), {0,1,5}), "overlapping chassis are not guessed");
        require(close(transform({0,2,5}, ambiguous[2].local_matrix), {0,1,6}), "ambiguous wheel still rolls");

        const auto reverse = preview_running_gear_pose(parts, {true, -1, quarter_turn_seconds});
        require(close(transform({0,2,5}, reverse[2].local_matrix), {0,1,4}), "negative speed reverses wheel roll");
        const auto stopped = preview_running_gear_pose(parts, {true, 0, quarter_turn_seconds});
        require(close(transform({0,2,5}, stopped[2].local_matrix), {0,2,5}), "zero speed gives the rest pose");
        const auto braked = preview_running_gear_pose(parts, {true, 0, 0, {}, std::numbers::pi / 2});
        require(close(transform({0,2,5}, braked[2].local_matrix), {0,1,6}),
            "travel distance retains the last wheel angle when a moving vehicle stops");

        const auto far_seek = preview_running_gear_pose(parts, {true, 1, std::numeric_limits<double>::max()});
        require(std::ranges::all_of(far_seek[2].local_matrix, [](float value) { return std::isfinite(value); }),
            "large elapsed time gives a finite rotation");

        const std::array invalid_yaw{PreviewBogieYaw{4, 1}};
        try {
            (void)preview_running_gear_pose(parts, {true, 0, 0, invalid_yaw});
            require(false, "wheel node must not accept chassis yaw");
        } catch (const std::invalid_argument&) {
        }
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
