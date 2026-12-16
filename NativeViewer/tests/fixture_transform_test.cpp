#include "fixture_transform.h"

#include <cmath>
#include <iostream>
#include <limits>
#include <stdexcept>

namespace {

using namespace native_viewer;
using Matrix = std::array<float, 16>;
using Vector = std::array<float, 3>;

constexpr Matrix identity{1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1};

void check_near(const Vector& actual, const Vector& expected, const char* message) {
    for (std::size_t axis = 0; axis < 3; ++axis) {
        if (!(std::abs(actual[axis] - expected[axis]) <= 0.0001f)) throw std::runtime_error(message);
    }
}

Vector apply_matrix(const Vector& point, const Matrix& matrix, float w = 1.0f) {
    Vector result{};
    for (std::size_t axis = 0; axis < result.size(); ++axis) {
        result[axis] = point[0] * matrix[axis] + point[1] * matrix[4 + axis] +
            point[2] * matrix[8 + axis] + w * matrix[12 + axis];
    }
    return result;
}

// Compute the expected coordinates one axis rotation at a time.
Vector rotate(Vector point, const Vector& angles) {
    constexpr double radians_per_degree = 0.017453292519943295;
    const auto turn_plane = [&](std::size_t first, std::size_t second, float degrees) {
        const double radians = degrees * radians_per_degree;
        const double sine = std::sin(radians), cosine = std::cos(radians);
        const double u = point[first], v = point[second];
        point[first] = static_cast<float>(u * cosine - v * sine);
        point[second] = static_cast<float>(u * sine + v * cosine);
    };
    turn_plane(0, 1, angles[2]);  // Roll moves +X toward +Y.
    turn_plane(1, 2, angles[1]);  // Pitch moves +Y toward +Z.
    turn_plane(2, 0, angles[0]);  // Yaw moves +Z toward +X.
    return point;
}

Vector place(Vector point, const FixturePose& pose, float w = 1.0f) {
    for (std::size_t axis = 0; axis < 3; ++axis) point[axis] -= w * pose.pivot[axis];
    point = rotate(point, pose.turn);
    for (std::size_t axis = 0; axis < 3; ++axis) point[axis] += w * pose.pivot[axis];
    point = rotate(point, pose.rotation);
    for (std::size_t axis = 0; axis < 3; ++axis) point[axis] += w * pose.position[axis];
    return point;
}

void test_pivot() {
    if (fixture_chain({}, identity) != identity) throw std::runtime_error("default fixture should be the identity");

    FixturePose pose{{8, -3, 5}, {0, 0, 90}, {2, 1, -1}, {90, 0, 0}};
    const Matrix yawed = fixture_chain(pose, identity);
    check_near(apply_matrix(pose.pivot, yawed), {7, -1, 4}, "turn should leave the pivot fixed before placement");
    check_near(apply_matrix({2, 1, 1}, yawed), {7, 1, 4}, "yaw and roll should follow C3D axis signs");

    pose.turn = {};
    const Matrix rest = fixture_chain(pose, identity);
    check_near(apply_matrix(pose.pivot, rest), apply_matrix(pose.pivot, yawed), "pivot should coincide in turn and rest poses");
    check_near(apply_matrix({2, 1, 1}, rest), {7, -1, 6}, "rest pose should retain authored placement");

    FixturePose pitched{};
    pitched.turn = {0, 90, 0};
    check_near(apply_matrix({0, 0, 1}, fixture_chain(pitched, identity)), {0, -1, 0}, "positive pitch should point down");
}

void test_chain_and_mirror() {
    const FixturePose parent{{-4.1f, 3.2f, 5.3f}, {-23, 71, 16}, {1, -2, 0.3f}, {12, 39, -27}};
    const FixturePose child{{2.4f, -1.6f, 3.8f}, {41, -32, 27}, {0.4f, 1.2f, -0.5f}, {-44, 18, 30}};
    const Matrix chain = fixture_chain(child, fixture_chain(parent, identity));
    const Matrix building{0, 0, -1, 0, 0, 2, 0, 0, 3, 0, 0, 0, -80, 17, 32, 1};

    const auto test_vector = [&](Vector authored, float w) {
        Vector in_building = place(place(authored, child, w), parent, w);
        check_near(apply_matrix(authored, chain, w), in_building, "child must apply its local pose before its parent's pose");

        const Vector ordinary = apply_matrix(in_building, building, w);
        check_near(apply_matrix(authored, fixture_row(chain, building, false), w), ordinary, "ordinary mesh placement");
        check_near(apply_matrix(authored, fixture_lamp_matrix(chain, building, false), w), ordinary, "ordinary lamp placement");

        in_building[2] = -in_building[2];
        const Vector mirrored = apply_matrix(in_building, building, w);
        check_near(apply_matrix(authored, fixture_lamp_matrix(chain, building, true), w), mirrored, "mirror in building model space");
        authored[0] = -authored[0];
        check_near(apply_matrix(authored, fixture_row(chain, building, true), w), mirrored, "mirrored mesh must match the lamp");
    };
    test_vector({0.7f, -0.2f, 2.3f}, 1);
    test_vector({0.8f, -0.6f, 0.1f}, 0);
    test_vector({0.2f, 1.0f, -0.3f}, 0);

    const Matrix row = fixture_row(identity, identity, true);
    const Matrix lamp = fixture_lamp_matrix(identity, identity, true);
    if (row[0] != -1 || row[5] != 1 || row[10] != -1 || lamp[0] != 1 || lamp[5] != 1 || lamp[10] != -1)
        throw std::runtime_error("mirrored row should preserve handedness while the lamp matrix reflects Z");
}

template <typename Operation>
void expect_rejected(Operation operation, const char* message) {
    try {
        operation();
    } catch (const std::invalid_argument&) {
        return;
    }
    throw std::runtime_error(message);
}

void test_invalid_values() {
    constexpr float nan = std::numeric_limits<float>::quiet_NaN();
    constexpr float infinity = std::numeric_limits<float>::infinity();
    for (auto member : {&FixturePose::position, &FixturePose::pivot, &FixturePose::rotation, &FixturePose::turn}) {
        FixturePose pose{};
        pose.*member = {1, nan, 2};
        expect_rejected([&] { (void)fixture_chain(pose, identity); }, "non-finite pose was accepted");
    }

    Matrix bad = identity;
    bad[13] = infinity;
    expect_rejected([&] { (void)fixture_chain({}, bad); }, "non-finite parent was accepted");
    expect_rejected([&] { (void)fixture_row(bad, identity, true); }, "non-finite chain was accepted");
    expect_rejected([&] { (void)fixture_lamp_matrix(identity, bad, false); }, "non-finite building was accepted");

    Matrix large = identity;
    large[12] = std::numeric_limits<float>::max();
    expect_rejected([&] { (void)fixture_row(large, large, false); }, "overflowing transform was accepted");
}

} // namespace

int main() {
    try {
        test_pivot();
        test_chain_and_mirror();
        test_invalid_values();
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
