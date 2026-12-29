#pragma once

#include <filesystem>
#include <vector>

namespace native_viewer {
inline constexpr int flow_cells=256;
inline constexpr int flow_step_limit=500000;
inline constexpr double flow_step_seconds(float size){return .05*size/flow_cells;}
struct FlowSpring {
    float x{},z{},flow{},radius{};
};
struct FlowSettings {
    float speed{1},warmup{};
    std::vector<FlowSpring> springs;
    std::filesystem::path initial; // WOFLOW01 water at rest for a native map window
};
}
