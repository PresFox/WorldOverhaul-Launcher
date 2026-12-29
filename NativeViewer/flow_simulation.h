#pragma once

#include "flow_settings.h"
#include <cstddef>
#include <memory>
#include <optional>
#include <stop_token>
#include <vector>

namespace native_viewer {

// Relative to the local ground. A dry shore carries a negative height
// so the interpolated surface meets the bank. -100 means no water nearby.
struct FlowPixel {
    float depth, vx, vz, foam;
};

// Owned by one worker. Ground and sea elevations are in absolute metres.
// Row 0, column 0 is (-size/2, -size/2), rows go towards +Z.
class FlowSimulation final {
public:
    FlowSimulation(const FlowSettings& settings, float size, std::optional<float> seaLevel,
                   std::vector<float> ground);
    ~FlowSimulation();
    void set_ground(std::vector<float> ground);
    // Absolute playback time. Call with zero to warm up on the worker.
    // Cancellation is for teardown and skips publishing a partial picture.
    void advance(double seconds, std::stop_token stop = {});
    const std::vector<FlowPixel>& pixels() const;
    double simulated_seconds() const;
    std::size_t wet_cells() const; // flowing water, excluding the sea
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

} // namespace native_viewer
