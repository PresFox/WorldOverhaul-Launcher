#include "world_light_trees.h"
#include "forest_limits.h"

#include "terrain_scene.h"

#include <Windows.h>

#include <algorithm>
#include <array>
#include <cmath>
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <limits>

namespace native_viewer {
namespace {

// C3DDLL64 1.2.0.9, from Core's world-light forest reader and C3D_FOREST::RenderHighModels.
constexpr std::size_t forest_types = 0x1e0;
constexpr std::size_t type_stride = 0xea0;
constexpr std::size_t type_variants = 0x54;
constexpr std::size_t type_mesh = 0x940;
constexpr std::array<std::size_t, 3> season_materials{0xa60, 0xa70, 0xa68};
constexpr std::size_t type_instances = 0xd18;
constexpr std::size_t type_clip = 0xe68;
constexpr std::size_t mesh_bounds = 0x74;
constexpr std::size_t max_types = 4096;
constexpr std::size_t max_instances = forest_instance_limit;
constexpr float coordinate_limit = 1.0e6f;
constexpr float min_tree_radius = 0.25f;

using Vec3 = std::array<float, 3>;
using Matrix = std::array<float, 16>;

struct NativeInstance {
    Vec3 position;
    std::byte padding_0c[13];
    std::uint8_t variant;
    std::byte padding_1a[6];
    std::int8_t growth;
    std::uint8_t removed;
    std::byte padding_22[2];
};
static_assert(sizeof(NativeInstance) == 0x24 && offsetof(NativeInstance, variant) == 0x19 &&
    offsetof(NativeInstance, growth) == 0x20 && offsetof(NativeInstance, removed) == 0x21);
static_assert(sizeof(Matrix) == 0x40);

bool read_memory(std::uintptr_t source, void* destination, std::size_t size) noexcept {
    // Keep SEH in a leaf without C++ objects requiring unwinding (MSVC C2712).
    if (!source || size > std::numeric_limits<std::uintptr_t>::max() - source) return false;
    __try {
        std::memcpy(destination, reinterpret_cast<const void*>(source), size);
        return true;
    } __except (EXCEPTION_EXECUTE_HANDLER) {
        return false;
    }
}

template<class T>
bool read_at(std::uintptr_t base, std::size_t offset, T& out) noexcept {
    if (!base || offset > std::numeric_limits<std::uintptr_t>::max() - base) return false;
    return read_memory(base + offset, &out, sizeof(out));
}

struct NativeRange {
    std::uintptr_t begin, end;

    std::size_t count(std::size_t stride, std::size_t limit) const noexcept {
        if (!begin || end < begin || (end - begin) % stride != 0) return 0;
        const auto size = (end - begin) / stride;
        return size <= limit ? size : 0;
    }
};

struct Bounds {
    Vec3 center{}, extent{};
    float radius{};
};

Bounds mesh_box(const std::array<Vec3, 2>& box) noexcept {
    const auto& [minimum, maximum] = box;
    Bounds bounds{};
    for (unsigned axis = 0; axis < 3; ++axis) {
        if (!std::isfinite(minimum[axis]) || !std::isfinite(maximum[axis]) || minimum[axis] > maximum[axis])
            return {};
        bounds.center[axis] = 0.5f * (minimum[axis] + maximum[axis]);
        bounds.extent[axis] = 0.5f * (maximum[axis] - minimum[axis]);
    }
    bounds.radius = std::hypot(bounds.extent[0], bounds.extent[1], bounds.extent[2]);
    if (!std::isfinite(bounds.radius)) return {};
    return bounds;
}

bool place_tree(WorldLightCaster& caster, const NativeInstance& instance, const Bounds& box) noexcept {
    const float growth_scale = (1.0f - static_cast<float>(instance.growth) / 125.0f) * 0.8f + 0.2f;
    auto& matrix = caster.matrix;
    // Variant * diag(scale, scale, scale, 1), including the variant's translation.
    for (unsigned row = 0; row < 4; ++row)
        for (unsigned axis = 0; axis < 3; ++axis) matrix[row * 4 + axis] *= growth_scale;
    for (unsigned axis = 0; axis < 3; ++axis) matrix[12 + axis] += instance.position[axis];
    if (!std::ranges::all_of(matrix, [](float value) { return std::isfinite(value); })) return false;

    if (box.radius == 0.0f) {
        // Core's fallback sphere for a non-measurable mesh, enclosed by an AABB for frustum culling.
        caster.center = {matrix[12], matrix[13] + 4.0f, matrix[14]};
        caster.extent = {8.0f, 8.0f, 8.0f};
        return true;
    }
    const float largest_scale = std::max({
        std::hypot(matrix[0], matrix[1], matrix[2]),
        std::hypot(matrix[4], matrix[5], matrix[6]),
        std::hypot(matrix[8], matrix[9], matrix[10])
    });
    const float radius = largest_scale * box.radius;
    if (!std::isfinite(radius) || radius < min_tree_radius) return false;
    for (unsigned axis = 0; axis < 3; ++axis) {
        caster.center[axis] = matrix[12 + axis] + box.center[0] * matrix[axis] +
            box.center[1] * matrix[4 + axis] + box.center[2] * matrix[8 + axis];
        caster.extent[axis] = box.extent[0] * std::abs(matrix[axis]) +
            box.extent[1] * std::abs(matrix[4 + axis]) + box.extent[2] * std::abs(matrix[8 + axis]);
        if (!std::isfinite(caster.center[axis]) || !std::isfinite(caster.extent[axis])) return false;
    }
    return true;
}

} // namespace

std::vector<WorldLightCaster> read_world_light_trees(void* forest, SceneSeason season) {
    std::vector<WorldLightCaster> casters;
    const auto season_index = static_cast<std::size_t>(season);
    if (season_index >= season_materials.size()) return casters;
    NativeRange types{};
    if (!read_at(reinterpret_cast<std::uintptr_t>(forest), forest_types, types)) return casters;
    const auto type_count = types.count(type_stride, max_types);
    std::size_t scanned = 0;
    for (std::size_t index = 0; index < type_count && scanned < max_instances; ++index) {
        const auto type = types.begin + index * type_stride;
        NativeRange instances{};
        if (!read_at(type, type_instances, instances)) continue;
        const auto count = instances.count(sizeof(NativeInstance), max_instances - scanned);
        if (!count) continue;

        WorldLightCaster prototype{};
        std::array<Vec3, 2> local_box{};
        std::array<Matrix, 15> variants{};
        if (!read_at(type, type_mesh, prototype.mesh) ||
            !read_at(reinterpret_cast<std::uintptr_t>(prototype.mesh), mesh_bounds, local_box) ||
            !read_at(type, type_variants, variants)) continue;
        const Bounds box = mesh_box(local_box);
        void* material{};
        std::uintptr_t material_word{};
        if (read_at(type, season_materials[season_index], material) &&
            read_at(reinterpret_cast<std::uintptr_t>(material), 0, material_word))
            prototype.material = material;
        float clip{};
        prototype.tree_clip = 0.5f;
        if (read_at(type, type_clip, clip) && clip >= 0.0f && clip <= 1.0f) prototype.tree_clip = clip;

        scanned += count;
        for (std::size_t tree = 0; tree < count; ++tree) {
            NativeInstance instance{};
            if (!read_at(instances.begin, tree * sizeof(instance), instance)) break;
            if (instance.removed || instance.variant >= variants.size() ||
                !std::ranges::all_of(instance.position, [](float value) { return std::abs(value) <= coordinate_limit; }))
                continue;
            WorldLightCaster caster = prototype;
            caster.matrix = variants[instance.variant];
            if (place_tree(caster, instance, box)) casters.push_back(caster);
        }
    }
    return casters;
}

} // namespace native_viewer
