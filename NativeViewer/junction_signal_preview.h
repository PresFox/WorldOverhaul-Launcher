#pragma once

#include <optional>

namespace native_viewer {

enum class JunctionSignalElement { TrafficLight, PedestrianCrossing };
enum class JunctionSignalFamily { Vehicle, Pedestrian };
enum class JunctionSignalPhase { Wait, Pause, Go, Off };

struct JunctionSignalSelection {
    JunctionSignalElement element;
    JunctionSignalFamily family;
    JunctionSignalPhase phase;
};

struct JunctionSignalLens {
    JunctionSignalSelection selection;
    bool normally_lit{};

    [[nodiscard]] bool visible(const std::optional<JunctionSignalSelection>& preview) const noexcept {
        if(!preview)return normally_lit;
        return preview->element==selection.element && preview->family==selection.family &&
            preview->phase==selection.phase;
    }
};

} // namespace native_viewer
