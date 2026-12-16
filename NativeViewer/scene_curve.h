#pragma once
#include <algorithm>
#include <cmath>
#include <numbers>
#include <stdexcept>

namespace native_viewer {
struct SceneCurveFrame {
    float x{}, z{}, yaw{}; // Tangent yaw in radians from +Z towards +X.
};

// Station zero is on the centreline at the segment's authored midpoint.
// The half-angle identity avoids subtracting two nearly equal values on
// very shallow bends. Length and station are measured along the arc.
inline SceneCurveFrame scene_curve_frame(float length, float curve_degrees, float station) {
    if (curve_degrees == 0) return {0, station, 0};
    const double curvature = curve_degrees * (std::numbers::pi / 180.) / length;
    const double yaw = station * curvature;
    const double half_sine = std::sin(yaw * .5);
    return {float(2 * half_sine * half_sine / curvature), float(std::sin(yaw) / curvature), float(yaw)};
}

// Preserve the normal sampling distance on broad bends and limit each
// chord to one degree on tight bends, including the two ends of a join.
inline unsigned scene_curve_intervals(float length, float curve_degrees, float spacing, float half_width) {
    if (!std::isfinite(curve_degrees) || std::abs(curve_degrees) > 180)
        throw std::invalid_argument("Scene curve must be between -180 and 180 degrees");
    if (std::abs(curve_degrees) * (std::numbers::pi / 180.) * half_width >= length)
        throw std::invalid_argument("Curve radius must exceed half the width of the segment");
    return static_cast<unsigned>(std::ceil(std::max(length / spacing, std::abs(curve_degrees))));
}
}
