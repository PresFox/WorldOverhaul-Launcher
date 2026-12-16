#pragma once

#include <cstddef>
#include <memory>
#include <string>
#include <vector>

namespace native_viewer {
class VehicleMotionPath;

struct TrafficLaneUser {
    std::string id;
    std::shared_ptr<const VehicleMotionPath> path;
    double front{}, rear{}, speed{}, acceleration{}, braking{}, offset{};
    bool railway{};
};

struct TrafficSample {
    double distance{}, speed{};
    std::string waiting_for;
};

// Positions are measured along each oriented path from its start. The simulation
// starts at rear + offset and holds its final pose beyond the ten-minute horizon.
class TrafficFlow {
public:
    explicit TrafficFlow(std::vector<TrafficLaneUser> users);
    ~TrafficFlow();
    TrafficSample sample(std::size_t index, double seconds) const;
    double duration(std::size_t index) const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
