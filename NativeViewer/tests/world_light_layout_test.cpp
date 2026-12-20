#include "world_light_layout.h"
#include "world_light_depth.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <iostream>
#include <limits>
#include <numbers>
#include <stdexcept>

namespace {

using namespace native_viewer;
using Vec3 = std::array<float, 3>;

void check(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

bool near(float actual, float expected) {
    return std::abs(actual - expected) < 0.00005f;
}

std::span<const std::uint16_t> cell(const WorldLightLayout& layout, unsigned x, unsigned z) {
    return std::span(layout.grid).subspan((z * world_light_grid_cells + x) * world_light_grid_slots_per_cell,
        world_light_grid_slots_per_cell);
}

std::array<float, 4> project(const WorldLightFace& face, const Vec3& point) {
    std::array<float, 4> clip{};
    const auto& m = face.view_projection;
    for (unsigned index = 0; index < clip.size(); ++index)
        clip[index] = point[0] * m[index] + point[1] * m[4 + index] + point[2] * m[8 + index] + m[12 + index];
    return clip;
}

// sqrt(pi / solid angle) for the fixed 90-degree cone and 90 by 60-degree rectangle.
const float spot_gain = static_cast<float>(std::sqrt(1.0 / (2.0 - std::numbers::sqrt2)));
const float rect_gain = static_cast<float>(std::sqrt(std::numbers::pi / (4.0 * std::asin(std::numbers::sqrt2 / 4.0))));

WorldLight make_light(WorldLightShape shape, float range) {
    WorldLight light{};
    light.shape = shape;
    light.strength = 0.3f * (range * range + 1);
    light.cone_angle = 90;
    light.horizontal_angle = 90;
    light.vertical_angle = 60;
    return light;
}

void expect_rejected(const WorldLight& light) {
    try {
        validate_world_light(light);
    } catch (const std::invalid_argument&) {
        return;
    }
    throw std::runtime_error("invalid light passed validation");
}

void test_validation() {
    auto light = make_light(WorldLightShape::Point, 200);
    light.strength = 12000;
    light.direction = light.up = {0, 0, 0};
    validate_world_light(light);
    light.up[0] = std::numeric_limits<float>::quiet_NaN();
    expect_rejected(light);
    light.up[0] = 0;
    light.range = -1;
    expect_rejected(light);
    light.range = 201;
    expect_rejected(light);
    light.range = 0;
    light.color[0] = 1.01f;
    expect_rejected(light);
    light.color[0] = 1;
    light.strength = -1;
    expect_rejected(light);
    light.strength = 12001;
    expect_rejected(light);
    light.strength = 0;
    light.shape = static_cast<WorldLightShape>(3);
    expect_rejected(light);
    light.shape = WorldLightShape::Spot;
    expect_rejected(light);
    light.direction = {0, 5, 0};
    validate_world_light(light);
    light.aperture_radius = 10.1f;
    expect_rejected(light);
    light.cone_angle = 180;
    expect_rejected(light);
    light.shape = WorldLightShape::Rect;
    expect_rejected(light);
    light.up = {0.0005f, -1, 0};
    expect_rejected(light);
    light.up = {0.002f, -1, 0};
    validate_world_light(light);
    light.aperture_width = -1;
    expect_rejected(light);
    light.aperture_width = 10;
    light.aperture_height = 11;
    expect_rejected(light);
    light.aperture_height = 0;
    light.vertical_angle = 0;
    expect_rejected(light);
}

void test_rows_and_projection() {
    auto spot = make_light(WorldLightShape::Spot, 20);
    spot.direction = {0, 20, 0};
    spot.up = {0, 0, 0};
    spot.position = {2, 1, 4};
    spot.color = {world_light_srgb_to_linear(10), world_light_srgb_to_linear(128), world_light_srgb_to_linear(255)};
    spot.always = true;
    spot.blink_period = 2;
    spot.blink_on = 0.25f;
    spot.blink_phase = 0.75f;
    auto rect = make_light(WorldLightShape::Rect, 20);
    rect.position = {3, 5, 7};
    rect.direction = {0, 0, 9};
    rect.up = {20, 0, 0};
    auto point = make_light(WorldLightShape::Point, 0.05f);
    point.position = {1, 2, 3};
    const std::array lights{spot, rect, point};
    const auto layout = build_world_light_layout(lights, 0, 0);
    check(layout.count == 3 && layout.faces.size() == 8 && layout.has_always, "incorrect shape or mode counts");
    check(layout.rows.size() == 3 * world_light_row_floats, "incorrect table stride");
    const auto row = std::span(layout.rows).first(world_light_row_floats);
    check(row[0] == 2 && row[1] == 1 && row[2] == 4 && near(row[3], 20) && row[7] == 0,
        "incorrect spot position, strength-derived range or shape");
    check(near(row[4], 0.00303527f * spot.strength) && near(row[5], 0.2158605f * spot.strength) &&
        near(row[6], spot.strength), "incorrect sRGB transfer or authored strength scaling");
    check(row[8] == 0 && row[9] == 1 && row[10] == 0, "spot direction was not normalized");
    check(row[12] == -1 && row[13] == 0 && row[14] == 0, "spot vertical look-at did not use world Z");
    check(row[16] == 0 && row[17] == 0 && row[18] == 1 && near(row[19], spot_gain), "incorrect spot up or gain");
    check(near(row[20], 1) && near(row[21], 1) && near(row[22], 0.7071068f) && near(row[23], 0.809017f),
        "incorrect spot half angles or inner falloff");
    check(row[24] == 512 && row[25] == 1 && row[26] == 1 && row[27] == 0 &&
        row[40] == spot.blink_period && row[41] == spot.blink_on && row[42] == spot.blink_phase && row[43] == 0,
        "incorrect spot tile, face count, mode or blink settings");
    const float guard = 510.0f / 512.0f;
    const auto spot_clip = project(layout.faces[0], {0, 3, 4});
    check(near(spot_clip[3], 2) && near(spot_clip[0] / spot_clip[3], guard) && near(spot_clip[1], 0) &&
        near(project(layout.faces[0], {2, 1.1f, 4})[2], 0), "incorrect spot guard band or near plane");

    const auto rect_row = std::span(layout.rows).subspan(world_light_row_floats, world_light_row_floats);
    check(rect_row[7] == 1 && rect_row[26] == 0 && near(rect_row[6], rect.strength) && near(rect_row[19], rect_gain),
        "incorrect rect shape, mode, strength or gain");
    check(near(rect_row[20], 1) && near(rect_row[21], 0.5773503f) && rect_row[22] == -1 && rect_row[23] == -1,
        "incorrect rect beam angles");
    const auto rect_clip = project(layout.faces[1], {3 + 2 * rect_row[21], 3, 9});
    check(near(rect_clip[3], 2) && near(rect_clip[0] / rect_clip[3], guard) &&
        near(rect_clip[1] / rect_clip[3], guard), "rect up or separate horizontal and vertical scales were lost");
    const auto rect_far = project(layout.faces[1], {3, 5, 27});
    check(near(rect_far[2] / rect_far[3], 1), "rect far plane disagrees with its range");

    constexpr std::array<Vec3, 6> axes{
        Vec3{1, 0, 0}, Vec3{-1, 0, 0}, Vec3{0, 1, 0}, Vec3{0, -1, 0}, Vec3{0, 0, 1}, Vec3{0, 0, -1}
    };
    const auto point_row = std::span(layout.rows).last(world_light_row_floats);
    check(point_row[7] == 2 && point_row[19] == 1 && point_row[24] == 32 && point_row[25] == 6 &&
        near(point_row[11], 30.0f / 32.0f), "incorrect point shape, gain, guard band or tile");
    for (unsigned face = 0; face < axes.size(); ++face) {
        Vec3 target = point.position;
        for (unsigned axis = 0; axis < target.size(); ++axis) target[axis] += 0.2f * axes[face][axis];
        const auto& tile = layout.faces[face + 2];
        const auto clip = project(tile, target);
        check(near(clip[0], 0) && near(clip[1], 0) && near(clip[3], 0.2f) && near(clip[2] / clip[3], 1),
            "incorrect point face axis, order, linear depth or fallback far plane");
        check(point_row[28 + 2 * face] == static_cast<float>(tile.x) &&
            point_row[29 + 2 * face] == static_cast<float>(tile.y),
            "point face origin disagrees with the atlas table");
    }
}

void test_grid() {
    constexpr unsigned center = world_light_grid_cells / 2;
    const auto empty = build_world_light_layout({}, -0.5f, 32);
    check(empty.count == 0 && empty.faces.empty() && empty.rows.empty() && !empty.has_always,
        "empty layout contains lamps");
    check(empty.grid_params == std::array{-1040.0f, -992.0f, 0.0625f, 128.0f}, "incorrect snapped grid origin");
    check(empty.grid.size() == world_light_grid_width * world_light_grid_rows * 4 &&
        std::ranges::all_of(empty.grid, [](auto index) { return index == 0; }), "incorrect empty grid texture");

    auto light = make_light(WorldLightShape::Spot, 10);
    light.position = {8, 500, 8};
    light.color = {0.5f, 0.5f, 0.5f};
    std::vector<WorldLight> lights(10, light);
    lights[8].color = {1, 1, 1};
    light.position[0] = 1300;
    lights.push_back(light);
    const auto layout = build_world_light_layout(lights, 0, 0);
    const std::array<std::uint16_t, 8> ordered{9, 1, 2, 3, 4, 5, 6, 7};
    check(layout.count == 10, "out-of-grid light claimed a table row");
    check(std::ranges::equal(cell(layout, center, center), ordered), "incorrect ranked or tied cell overflow");
    check(std::ranges::equal(cell(layout, center + 1, center), ordered) &&
        std::ranges::equal(cell(layout, center, center + 1), ordered), "range circle missed a grid side");
    check(cell(layout, center + 1, center + 1).front() == 0, "range circle filled a diagonal corner");

    light.position = {8, -500, 8};
    light.strength = 0.3f * (8 * 8 + 1);
    auto tangent = build_world_light_layout(std::array{light}, 0, 0);
    check(cell(tangent, center, center)[0] == 1 && cell(tangent, center, center)[1] == 0 &&
        cell(tangent, center + 1, center)[0] == 0, "grid slots lost their terminator or included exact tangency");
}

void test_lenses_and_reach() {
    static_assert(world_light_row_contract == 7 && world_light_grid_rows == 129 && world_light_row_floats == 44);
    auto spot = make_light(WorldLightShape::Spot, 1);
    spot.position = {1027, 0, 8};
    spot.aperture_radius = 4;
    auto rect = make_light(WorldLightShape::Rect, 6);
    rect.position = {8, 3, 8};
    rect.aperture_width = 2;
    rect.aperture_height = 4;
    auto dark = spot;
    dark.strength = 0.3f;
    dark.always = true;
    const auto layout = build_world_light_layout(std::array{spot, rect, dark}, 0, 0);
    check(layout.count == 2 && !layout.has_always, "wide lens was culled or a zero-reach lamp was published");
    const auto spot_row = std::span(layout.rows).first(world_light_row_floats);
    check(near(spot_row[2], 4) && near(spot_row[3], 1) && near(spot_row[19], spot_gain) && near(spot_row[27], 4) &&
        near(project(layout.faces[0], spot.position)[2], 0), "incorrect spot apex, lens plane, gain or reach");
    check(cell(layout, world_light_grid_cells - 1, world_light_grid_cells / 2).front() == 1,
        "spot lens extent missing from the outer grid cell");

    const auto rect_row = std::span(layout.rows).last(world_light_row_floats);
    const float lens = 2.0f / std::tan(30.0f * 3.14159265f / 180.0f);
    check(near(rect_row[2], 8 - lens) && near(rect_row[19], rect_gain) && near(rect_row[27], lens) && near(rect_row[3], 6),
        "incorrect rect apex, lens offset, gain or reach");
    constexpr unsigned center = world_light_grid_cells / 2;
    check(cell(layout, center + 1, center)[0] == 2, "rect lens corner missing from the grid");
    const auto at_lens = project(layout.faces[1], rect.position);
    const auto at_end = project(layout.faces[1], {8, 3, 14});
    check(near(at_lens[2], 0) && near(at_lens[3], lens) && near(at_end[2] / at_end[3], 1),
        "lens or far plane disagrees with the rect projection");
    auto narrow = make_light(WorldLightShape::Spot, 1);
    const auto pinhole = build_world_light_layout(std::array{narrow}, 0, 0);
    narrow.aperture_radius = 2;
    const auto lens_tile = build_world_light_layout(std::array{narrow}, 0, 0);
    check(pinhole.faces[0].edge == 128 && lens_tile.faces[0].edge == 256,
        "tile sizing missed the width added by the lens");
}

void test_legacy_range() {
    WorldLight light{};
    light.range = 10;
    light.strength = 2;
    light.color = {0.5f, 0, 1};
    const auto layout = build_world_light_layout(std::array{light}, 0, 0);
    check(layout.count == 1 && near(layout.rows[3], 10) && near(layout.rows[4], 15.15f) &&
        near(layout.rows[6], 30.3f), "legacy range did not migrate to the corresponding strength");
    light.range = 200;
    const auto capped = build_world_light_layout(std::array{light}, 0, 0);
    check(capped.rows[6] == 12000 && near(capped.rows[3], std::sqrt(39999.0f)), "legacy range exceeded maximum strength");
}

void test_fixture_part_exclusion() {
    constexpr std::uint64_t housing_id = (std::uint64_t{1} << 32) + 10;
    WorldLightCaster housing{}, bracket{}, guard{}, other_instance{}, building{};
    housing.fixture_part = housing_id;
    bracket.fixture_part = housing_id + 1;
    guard.fixture_part = housing_id + 2;
    other_instance.fixture_part = 10; // Same low bits as housing, but belongs to another instance.

    auto other_lamp = make_light(WorldLightShape::Spot, 10);
    other_lamp.position[0] = 100;
    other_lamp.fixture_part = other_instance.fixture_part;
    auto filtered_lamp = other_lamp;
    filtered_lamp.position[0] = 1400;
    filtered_lamp.fixture_part = bracket.fixture_part;
    auto point = make_light(WorldLightShape::Point, 10);
    point.fixture_part = housing.fixture_part;
    const auto unbound_lamp = make_light(WorldLightShape::Rect, 10);
    const auto layout = build_world_light_layout(std::array{other_lamp, filtered_lamp, point, unbound_lamp}, 0, 0);

    // The point and rect allocate before the spot by distance, but the output faces follow table order.
    check(layout.count == 3 && layout.faces.size() == 8, "filtered fixture lamp occupied a row or tile");
    check(layout.faces.front().excludes_caster(other_instance.fixture_part) &&
        !layout.faces.front().excludes_caster(housing.fixture_part),
        "allocation order or truncated identities changed the first lamp's exclusion");
    for (const auto& face : std::span(layout.faces).subspan(1, 6)) {
        check(face.excludes_caster(housing.fixture_part), "a point face draws its own fixture housing");
        check(!face.excludes_caster(bracket.fixture_part) && !face.excludes_caster(guard.fixture_part) &&
            !face.excludes_caster(other_instance.fixture_part) && !face.excludes_caster(building.fixture_part),
            "a point face excludes an unrelated caster");
    }
    check(!layout.faces.back().excludes_caster(building.fixture_part) &&
        !layout.faces.back().excludes_caster(housing.fixture_part), "an unbound lamp excludes a caster");
}

void test_no_shadows() {
    auto spot = make_light(WorldLightShape::Spot, 10);
    spot.aperture_radius = .2f;
    auto point = make_light(WorldLightShape::Point, 10);
    auto rect = make_light(WorldLightShape::Rect, 10);
    const auto normal = build_world_light_layout(std::array{spot,point,rect},0,0);
    spot.no_shadows = point.no_shadows = rect.no_shadows = true;
    const auto bare = build_world_light_layout(std::array{spot,point,rect},0,0);
    check(bare.count == 3 && bare.faces.empty() && bare.grid == normal.grid, "noShadows changed light coverage");
    for (unsigned i = 0; i < bare.count; ++i) {
        const auto row = std::span(bare.rows).subspan(i * world_light_row_floats, world_light_row_floats);
        check(row[11] == 1 && row[15] == 1 && row[24] == 0 && row[25] == 0 &&
              row[27] == normal.rows[i * world_light_row_floats + 27] &&
              std::ranges::all_of(row.subspan(28, 12), [](float value) { return value == 0; }) &&
              row[40] == 0 && row[41] == 0.5f && row[42] == 0 && row[43] == 0, "incorrect pictureless lamp row");
    }
    point.no_shadows = false;
    rect.no_shadows = false;
    const auto mixed = build_world_light_layout(std::array{spot,point,rect},0,0);
    check(mixed.faces.size() == 7 && mixed.rows[25] == 0 && mixed.rows[world_light_row_floats + 25] == 6 &&
          mixed.rows[2 * world_light_row_floats + 25] == 1, "incorrect mixed face counts");
    std::vector<WorldLight> many(300,spot);
    many.push_back(point);
    const auto busy = build_world_light_layout(many,0,0);
    check(busy.count == many.size() && busy.faces.size() == 6, "pictureless lamps exhausted the atlas");
}

void test_atlas_limits() {
    const auto spot = make_light(WorldLightShape::Spot, 20);
    std::array<WorldLight, 4> lod{spot, spot, spot, spot};
    lod[0].position[0] = 149;
    lod[1].position[0] = 150;
    lod[2].position[0] = 400;
    lod[3].position[0] = 800;
    const auto sized = build_world_light_layout(lod, 0, 0);
    check(sized.faces.size() == 4 && sized.faces[0].edge == 512 && sized.faces[1].edge == 256 &&
        sized.faces[2].edge == 128 && sized.faces[3].edge == 64, "incorrect focus distance LOD");

    // 256 large point-face tiles fit in the atlas. A 43rd point cannot fit all six faces.
    // Its four leftover tiles must remain available to the following single-face lights.
    std::vector<WorldLight> lights(43, make_light(WorldLightShape::Point, 10));
    lights.back().always = true;
    lights.back().fixture_part = 42;
    lights.insert(lights.end(), 4, make_light(WorldLightShape::Spot, 2.5f));
    lights.back().fixture_part = 43;
    const auto full = build_world_light_layout(lights, 0, 0);
    check(full.count == 46 && full.faces.size() == 256 && !full.has_always, "atlas published a partial point light");
    check(full.faces.back().excludes_caster(43) && std::ranges::none_of(full.faces, [](const auto& face) {
        return face.excludes_caster(42);
    }), "a rejected point lamp shifted the remaining fixture face IDs");
    constexpr unsigned tiles_per_row = world_light_atlas_size / 256;
    std::array<bool, tiles_per_row * tiles_per_row> seen{};
    for (const auto& face : full.faces) {
        check(face.edge == 256 && face.x % 256 == 0 && face.y % 256 == 0 &&
            face.x < world_light_atlas_size && face.y < world_light_atlas_size, "invalid large atlas tile");
        const unsigned tile = (face.y / 256) * tiles_per_row + face.x / 256;
        check(!seen[tile], "atlas tiles overlap");
        seen[tile] = true;
    }

    lights.assign(world_light_max_rows + 1, make_light(WorldLightShape::Spot, 0.2f));
    lights.front().position[0] = 100;
    lights.front().always = true;
    const auto limited = build_world_light_layout(lights, 0, 0);
    check(limited.count == world_light_max_rows && !limited.has_always, "row cap did not retain the nearest lights");
}

} // namespace

int main() {
    try {
        test_validation();
        test_rows_and_projection();
        test_grid();
        test_lenses_and_reach();
        test_legacy_range();
        test_fixture_part_exclusion();
        test_no_shadows();
        test_atlas_limits();
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
    return 0;
}
