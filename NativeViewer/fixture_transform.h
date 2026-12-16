#pragma once

#include <array>

namespace native_viewer {

struct FixturePose {
    std::array<float, 3> position{};
    std::array<float, 3> rotation{};  // Yaw, pitch, roll in degrees in the parent's space.
    std::array<float, 3> pivot{};     // In the fixture mesh's authored space.
    std::array<float, 3> turn{};      // Yaw, pitch, roll in degrees about that pivot.
};

// Row-major matrices for row vectors. The parent of a root fixture is the identity.
// All three functions reject non-finite inputs or results with std::invalid_argument.
[[nodiscard]] std::array<float, 16> fixture_chain(const FixturePose& pose, const std::array<float, 16>& parent);

// The building matrix is unmirrored. For mirrored buildings the row places the mirrored mesh copy
// (authored X negated), and the lamp matrix places positions and directions in authored mesh space.
[[nodiscard]] std::array<float, 16> fixture_row(const std::array<float, 16>& chain,
    const std::array<float, 16>& building, bool mirrored);
[[nodiscard]] std::array<float, 16> fixture_lamp_matrix(const std::array<float, 16>& chain,
    const std::array<float, 16>& building, bool mirrored);

} // namespace native_viewer
