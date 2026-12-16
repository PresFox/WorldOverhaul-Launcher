#include "fixture_transform.h"

#include <algorithm>
#include <cmath>
#include <stdexcept>

namespace native_viewer {
namespace {

using Matrix = std::array<float, 16>;
using Vector = std::array<float, 3>;

template <std::size_t N>
bool finite(const std::array<float, N>& values) {
    return std::all_of(values.begin(), values.end(), [](float value) { return std::isfinite(value); });
}

Matrix multiply(const Matrix& first, const Matrix& second) {
    Matrix result{};
    for (std::size_t row = 0; row < 16; row += 4) {
        for (std::size_t column = 0; column < 4; ++column) {
            result[row + column] = first[row] * second[column] + first[row + 1] * second[4 + column] +
                first[row + 2] * second[8 + column] + first[row + 3] * second[12 + column];
        }
    }
    return result;
}

Matrix rotation(const Vector& angles) {
    constexpr float radians_per_degree = 0.017453292519943295f;
    const float yaw = angles[0] * radians_per_degree;
    const float pitch = angles[1] * radians_per_degree;
    const float roll = angles[2] * radians_per_degree;
    const float sy = std::sin(yaw), cy = std::cos(yaw);
    const float sp = std::sin(pitch), cp = std::cos(pitch);
    const float sr = std::sin(roll), cr = std::cos(roll);
    const Matrix roll_z{cr, sr, 0, 0, -sr, cr, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1};
    const Matrix pitch_x{1, 0, 0, 0, 0, cp, sp, 0, 0, -sp, cp, 0, 0, 0, 0, 1};
    const Matrix yaw_y{cy, 0, -sy, 0, 0, 1, 0, 0, sy, 0, cy, 0, 0, 0, 0, 1};
    return multiply(multiply(roll_z, pitch_x), yaw_y);
}

Matrix checked_product(const Matrix& first, const Matrix& second) {
    const Matrix result = multiply(first, second);
    if (!finite(result)) throw std::invalid_argument("Fixture transform result must be finite");
    return result;
}

} // namespace

std::array<float, 16> fixture_chain(const FixturePose& pose, const Matrix& parent) {
    if (!finite(pose.position) || !finite(pose.rotation) || !finite(pose.pivot) || !finite(pose.turn) || !finite(parent))
        throw std::invalid_argument("Fixture pose and parent matrix must be finite");

    // T(-pivot) * R(turn) * T(pivot) has translation pivot - pivot * R(turn).
    Matrix about_pivot = rotation(pose.turn);
    for (std::size_t axis = 0; axis < 3; ++axis) {
        about_pivot[12 + axis] = pose.pivot[axis] - (pose.pivot[0] * about_pivot[axis] +
            pose.pivot[1] * about_pivot[4 + axis] + pose.pivot[2] * about_pivot[8 + axis]);
    }

    Matrix placement = rotation(pose.rotation);
    std::copy(pose.position.begin(), pose.position.end(), placement.begin() + 12);
    return checked_product(multiply(about_pivot, placement), parent);
}

std::array<float, 16> fixture_row(const Matrix& chain, const Matrix& building, bool mirrored) {
    Matrix row = fixture_lamp_matrix(chain, building, mirrored);
    if (mirrored) {
        // X * Chain * M * B: left multiplication by X negates the first row.
        for (std::size_t column = 0; column < 4; ++column) row[column] = -row[column];
    }
    return row;
}

std::array<float, 16> fixture_lamp_matrix(const Matrix& chain, const Matrix& building, bool mirrored) {
    if (!finite(chain) || !finite(building)) throw std::invalid_argument("Fixture chain and building matrix must be finite");
    if (!mirrored) return checked_product(chain, building);

    // Chain * M * B: right multiplication by M negates the third column of the chain.
    Matrix mirrored_chain = chain;
    for (std::size_t row = 0; row < 16; row += 4) mirrored_chain[row + 2] = -mirrored_chain[row + 2];
    return checked_product(mirrored_chain, building);
}

} // namespace native_viewer
