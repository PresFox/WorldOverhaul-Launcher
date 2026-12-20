#include "world_light_layout.h"

#include <algorithm>
#include <bit>
#include <cmath>
#include <functional>
#include <numbers>
#include <queue>
#include <stdexcept>

namespace native_viewer {
namespace {

// CPU conventions and texture layout from Core's light_math, atlas_alloc and grid.
using Vec3 = std::array<float, 3>;
constexpr float cell_size = 16.0f;
constexpr float near_plane = 0.1f;
constexpr float end_brightness = 0.3f;
constexpr float max_strength = 12000.0f;
constexpr float max_far_strength = 300000.0f;
constexpr float reference_beam = 3.14159265f; // Solid angle of Core's 120-degree reference cone.
constexpr float max_aperture = 10.0f;
constexpr float texel_target = 0.025f;
constexpr float pi = 3.14159265358979f;
constexpr unsigned min_tile = 32;
constexpr unsigned max_tile = 512;
constexpr unsigned max_point_tile = 256;
constexpr unsigned max_faces = 6;

bool finite(float value) {
    return std::isfinite(value);
}

template <std::size_t N>
bool all_finite(const std::array<float, N>& values) {
    return std::ranges::all_of(values, finite);
}

float dot(const Vec3& a, const Vec3& b) {
    return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
}

Vec3 cross(const Vec3& a, const Vec3& b) {
    return {a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0]};
}

Vec3 validate_axis(Vec3 axis, const char* message) {
    const double x = axis[0], y = axis[1], z = axis[2];
    const double length = std::sqrt(x * x + y * y + z * z);
    if (!(length > 0.0)) throw std::invalid_argument(message);
    if (std::abs(length - 1.0) > 1e-6) {
        for (float& component : axis) component = static_cast<float>(component / length);
    }
    return axis;
}

bool parallel(const Vec3& a, const Vec3& b) {
    const double x = static_cast<double>(a[1]) * b[2] - static_cast<double>(a[2]) * b[1];
    const double y = static_cast<double>(a[2]) * b[0] - static_cast<double>(a[0]) * b[2];
    const double z = static_cast<double>(a[0]) * b[1] - static_cast<double>(a[1]) * b[0];
    return std::sqrt(x * x + y * y + z * z) < 0.001;
}

bool valid_angle(float angle) {
    return angle > 0.0f && angle < 180.0f;
}

WorldLight checked_light(WorldLight light) {
    if (light.shape != WorldLightShape::Spot && light.shape != WorldLightShape::Rect &&
        light.shape != WorldLightShape::Point)
        throw std::invalid_argument("the world light shape must be spot, rect or point");
    if (!all_finite(light.position) || !all_finite(light.direction) || !all_finite(light.up) ||
        !all_finite(light.color) || !finite(light.strength) || !finite(light.range) ||
        !finite(light.cone_angle) || !finite(light.horizontal_angle) || !finite(light.vertical_angle) ||
        !finite(light.aperture_radius) || !finite(light.aperture_width) || !finite(light.aperture_height) ||
        !finite(light.blink_period) || !finite(light.blink_on) || !finite(light.blink_phase))
        throw std::invalid_argument("all world light numbers must be finite");
    if (light.blink_period != 0.0f &&
        (light.blink_period < 0.05f || light.blink_period > 3600.0f ||
         light.blink_on <= 0.0f || light.blink_on > 1.0f || light.blink_phase < 0.0f || light.blink_phase >= 1.0f))
        throw std::invalid_argument("blinking needs blinkPeriod in [0.05, 3600] seconds, blinkOn in (0, 1] and blinkPhase in [0, 1)");
    if (light.range < 0.0f || light.range > 200.0f)
        throw std::invalid_argument("world light legacy range must be from 0 to 200 metres");
    if (light.strength < 0.0f || light.strength > (light.far_lamp ? max_far_strength : max_strength))
        throw std::invalid_argument(light.far_lamp ? "far lamp strength must be from 0 to 300000"
                                                  : "world light strength must be from 0 to 12000");
    if (std::ranges::any_of(light.color, [](float channel) { return channel < 0.0f || channel > 1.0f; }))
        throw std::invalid_argument("world light color channels must be from 0 to 1");

    if (light.shape != WorldLightShape::Point)
        light.direction = validate_axis(light.direction, "world light direction must be nonzero");
    if (light.shape == WorldLightShape::Spot && !valid_angle(light.cone_angle))
        throw std::invalid_argument("spot cone angle must be between 0 and 180 degrees");
    if (light.shape == WorldLightShape::Spot && (light.aperture_radius < 0 || light.aperture_radius > max_aperture))
        throw std::invalid_argument("spot aperture radius must be from 0 to 10 metres");
    if (light.shape == WorldLightShape::Rect) {
        if (light.aperture_width < 0 || light.aperture_width > max_aperture ||
            light.aperture_height < 0 || light.aperture_height > max_aperture)
            throw std::invalid_argument("rect aperture dimensions must be from 0 to 10 metres");
        light.up = validate_axis(light.up, "rect world light up must be nonzero");
        if (!valid_angle(light.horizontal_angle) || !valid_angle(light.vertical_angle))
            throw std::invalid_argument("rect horizontal and vertical angles must be between 0 and 180 degrees");
        if (parallel(light.direction, light.up))
            throw std::invalid_argument("rect world light up must be separate from its direction");
    }
    return light;
}

Vec3 unit_vector(Vec3 axis) {
    const float length = std::sqrt(dot(axis, axis));
    for (float& component : axis) component /= length;
    return axis;
}

struct Basis {
    Vec3 forward, right, up;
};

Basis look_at(const Vec3& forward, const Vec3& up_reference) {
    const Vec3 right = unit_vector(cross(up_reference, forward));
    return {forward, right, cross(forward, right)};
}

struct Beam {
    float tan_x{1.0f}, tan_y{1.0f}, cos_outer{-1.0f}, cos_inner{-1.0f};
};

// Core's BeamGain slows the shader's falloff without changing colour or reach.
float beam_gain(const WorldLight& light) {
    if (light.shape == WorldLightShape::Point) return 1.0f;
    constexpr double half_radians = std::numbers::pi / 360.0;
    const double beam = light.shape == WorldLightShape::Spot
        ? 2.0 * std::numbers::pi * (1.0 - std::cos(light.cone_angle * half_radians))
        : 4.0 * std::asin(std::sin(light.horizontal_angle * half_radians) *
                          std::sin(light.vertical_angle * half_radians));
    if (!(beam > 0.0) || !std::isfinite(beam)) return 1.0f;
    const double gain = std::sqrt(std::max(1.0, static_cast<double>(reference_beam) / beam));
    return std::isfinite(gain) ? static_cast<float>(gain) : 1.0f;
}

Beam beam_angles(const WorldLight& light) {
    if (light.shape == WorldLightShape::Spot) {
        const float half_angle = light.cone_angle * 0.5f * pi / 180.0f;
        const float tangent = std::tan(half_angle);
        return {tangent, tangent, std::cos(half_angle), std::cos(0.8f * half_angle)};
    }
    if (light.shape == WorldLightShape::Rect) {
        return {std::tan(light.horizontal_angle * 0.5f * pi / 180.0f),
            std::tan(light.vertical_angle * 0.5f * pi / 180.0f)};
    }
    return {};
}

Basis face_basis(const WorldLight& light, unsigned face) {
    constexpr Vec3 world_y{0, 1, 0}, world_z{0, 0, 1};
    constexpr std::array<Vec3, max_faces> point_axes{
        Vec3{1, 0, 0}, Vec3{-1, 0, 0}, Vec3{0, 1, 0}, Vec3{0, -1, 0}, Vec3{0, 0, 1}, Vec3{0, 0, -1}
    };
    if (light.shape == WorldLightShape::Point)
        return look_at(point_axes[face], face == 2 || face == 3 ? world_z : world_y);
    const Vec3 forward = unit_vector(light.direction);
    if (light.shape == WorldLightShape::Spot)
        return look_at(forward, std::abs(forward[1]) > 0.99f ? world_z : world_y);
    return look_at(forward, unit_vector(light.up));
}

float lens_offset(const WorldLight& light, const Beam& beam) {
    if (light.shape == WorldLightShape::Spot) return light.aperture_radius / beam.tan_x;
    if (light.shape == WorldLightShape::Rect)
        return std::max(0.5f * light.aperture_width / beam.tan_x, 0.5f * light.aperture_height / beam.tan_y);
    return 0;
}

unsigned tile_edge(const WorldLight& light, const Beam& beam, float far_plane, float distance_squared) {
    const float width = 2.0f * far_plane * std::max(beam.tan_x, beam.tan_y);
    const float texels = std::clamp(std::ceil(width / texel_target), static_cast<float>(min_tile),
        static_cast<float>(max_tile));
    const unsigned shape_limit = light.shape == WorldLightShape::Point ? max_point_tile : max_tile;
    const unsigned natural = std::min(std::bit_ceil(static_cast<unsigned>(texels)), shape_limit);
    const float distance = std::sqrt(distance_squared);
    if (distance < 150.0f) return natural;
    if (distance < 400.0f) return std::min(natural, 256u);
    if (distance < 800.0f) return std::min(natural, 128u);
    return std::min(natural, 64u);
}

std::array<float, 16> face_matrix(const Vec3& apex, const Basis& basis, float x_scale, float y_scale,
    float z_near, float z_far) {
    // Expanded LookAt * PerspectiveFovLH. The fourth clip component is linear view depth.
    if (!(z_far > z_near)) z_far = z_near * 2.0f;
    const float z_scale = z_far / (z_far - z_near);
    const float z_offset = -z_near * z_far / (z_far - z_near);
    const float x = -dot(basis.right, apex);
    const float y = -dot(basis.up, apex);
    const float z = -dot(basis.forward, apex);
    return {
        basis.right[0] * x_scale, basis.up[0] * y_scale, basis.forward[0] * z_scale, basis.forward[0],
        basis.right[1] * x_scale, basis.up[1] * y_scale, basis.forward[1] * z_scale, basis.forward[1],
        basis.right[2] * x_scale, basis.up[2] * y_scale, basis.forward[2] * z_scale, basis.forward[2],
        x * x_scale, y * y_scale, z * z_scale + z_offset, z,
    };
}

// Free quadtree blocks in row-major 512-texel roots, then Core's quadrant order inside each root.
// Each block key is its first 32-texel leaf. Splitting only needs to enqueue its three unused children.
class Atlas {
    static constexpr unsigned levels = std::bit_width(max_tile / min_tile);
    static constexpr unsigned leaves_per_root = 1u << (2 * (levels - 1));
    static constexpr unsigned roots_per_row = world_light_atlas_size / max_tile;
    using FreeTiles = std::priority_queue<unsigned, std::vector<unsigned>, std::greater<unsigned>>;
    std::array<FreeTiles, levels> free_tiles_;

    static unsigned tile_span(unsigned level) {
        return leaves_per_root >> (2 * level);
    }

    void take(unsigned target, WorldLightFace& face) {
        unsigned level = target;
        unsigned key = world_light_atlas_size / min_tile * (world_light_atlas_size / min_tile);
        for (unsigned candidate = 0; candidate <= target; ++candidate) {
            if (!free_tiles_[candidate].empty() && free_tiles_[candidate].top() < key) {
                level = candidate;
                key = free_tiles_[level].top();
            }
        }
        free_tiles_[level].pop();
        for (++level; level <= target; ++level) {
            for (unsigned quadrant = 1; quadrant < 4; ++quadrant)
                free_tiles_[level].push(key + quadrant * tile_span(level));
        }

        const unsigned root = key / leaves_per_root;
        face.x = (root % roots_per_row) * max_tile;
        face.y = (root / roots_per_row) * max_tile;
        for (unsigned depth = 1; depth <= target; ++depth) {
            const unsigned quadrant = (key / tile_span(depth)) % 4;
            const unsigned edge = max_tile >> depth;
            face.x += (quadrant & 1u) * edge;
            face.y += (quadrant >> 1u) * edge;
        }
    }

public:
    Atlas() {
        for (unsigned root = 0; root < roots_per_row * roots_per_row; ++root)
            free_tiles_[0].push(root * leaves_per_root);
    }

    bool allocate(unsigned edge, std::span<WorldLightFace> faces) {
        const auto target = static_cast<unsigned>(std::countr_zero(max_tile / edge));
        std::size_t available = 0;
        for (unsigned level = 0; level <= target; ++level)
            available += free_tiles_[level].size() << (2 * (target - level));
        if (available < faces.size()) return false;
        for (auto& face : faces) take(target, face);
        return true;
    }
};

float grid_origin(float focus) {
    return finite(focus) ? (std::floor(focus / cell_size) - world_light_grid_cells / 2.0f) * cell_size : 0.0f;
}

bool meets_grid(const WorldLight& light, float reach, const std::array<float, 4>& grid) {
    const float width = world_light_grid_cells * cell_size;
    const float x = light.position[0], z = light.position[2];
    const float dx = x - std::clamp(x, grid[0], grid[0] + width);
    const float dz = z - std::clamp(z, grid[1], grid[1] + width);
    return dx * dx + dz * dz <= reach * reach;
}

void add_to_grid(WorldLightLayout& layout, const WorldLight& light, float r,
    const std::array<float, world_light_max_rows>& ranks) {
    const float x = light.position[0] - layout.grid_params[0];
    const float z = light.position[2] - layout.grid_params[1];
    constexpr float last_cell = static_cast<float>(world_light_grid_cells - 1);
    const int first_x = static_cast<int>(std::clamp(std::floor((x - r) / cell_size), 0.0f, last_cell));
    const int last_x = static_cast<int>(std::clamp(std::floor((x + r) / cell_size), 0.0f, last_cell));
    const int first_z = static_cast<int>(std::clamp(std::floor((z - r) / cell_size), 0.0f, last_cell));
    const int last_z = static_cast<int>(std::clamp(std::floor((z + r) / cell_size), 0.0f, last_cell));
    const float rank = ranks[layout.count - 1];
    for (int cz = first_z; cz <= last_z; ++cz) {
        const float low_z = static_cast<float>(cz) * cell_size;
        const float dz = z - std::clamp(z, low_z, low_z + cell_size);
        for (int cx = first_x; cx <= last_x; ++cx) {
            const float low_x = static_cast<float>(cx) * cell_size;
            const float dx = x - std::clamp(x, low_x, low_x + cell_size);
            if (!(dx * dx + dz * dz < r * r)) continue;

            const auto cell = static_cast<std::size_t>(cz) * world_light_grid_cells + static_cast<unsigned>(cx);
            auto* const slots = layout.grid.data() + cell * world_light_grid_slots_per_cell;
            unsigned index = 0;
            while (index < world_light_grid_slots_per_cell && slots[index] && ranks[slots[index] - 1] >= rank)
                ++index;
            if (index == world_light_grid_slots_per_cell) continue;
            std::move_backward(slots + index, slots + world_light_grid_slots_per_cell - 1,
                slots + world_light_grid_slots_per_cell);
            slots[index] = static_cast<std::uint16_t>(layout.count);
        }
    }
}

struct Candidate {
    WorldLight light;
    Beam beam;
    float range, lens, reach;
    std::size_t index;
    float distance_squared;
};

struct PackedLight {
    std::size_t index;
    float reach;
    std::array<float, world_light_row_floats> row;
    std::array<WorldLightFace, max_faces> faces;
    unsigned face_count;
    bool far_lamp;
};

} // namespace

float world_light_srgb_to_linear(std::uint8_t channel) {
    static const auto table = [] {
        std::array<float, 256> values{};
        for (std::size_t i = 0; i < values.size(); ++i) {
            const double c = static_cast<double>(i) / 255.0;
            values[i] = static_cast<float>(c <= 0.04045 ? c / 12.92 : std::pow((c + 0.055) / 1.055, 2.4));
        }
        return values;
    }();
    return table[channel];
}

void validate_world_light(const WorldLight& light) {
    checked_light(light);
}

WorldLightLayout build_world_light_layout(std::span<const WorldLight> lights, float focus_x, float focus_z) {
    WorldLightLayout layout{};
    layout.grid_params = {grid_origin(focus_x), grid_origin(focus_z), 1.0f / cell_size,
        static_cast<float>(world_light_grid_cells)};
    layout.grid.resize(world_light_grid_width * world_light_grid_rows * 4);
    if (lights.empty()) return layout;
    if (!finite(focus_x)) focus_x = 0;
    if (!finite(focus_z)) focus_z = 0;

    std::vector<Candidate> wanted;
    wanted.reserve(lights.size());
    std::size_t far_designated = 0;
    for (std::size_t index = 0; index < lights.size(); ++index) {
        WorldLight light = checked_light(lights[index]);
        // Reserve in input order before culling so a camera move cannot promote another lamp.
        if (light.far_lamp && ++far_designated > world_light_far_slots) {
            light.far_lamp = false;
            light.strength = std::min(light.strength, max_strength);
        }
        if (light.range > 0) // Core's migration for a legacy explicit reach.
            light.strength = std::min(max_strength, end_brightness * (light.range * light.range + 1));
        if (light.strength <= end_brightness) continue;
        const float range = std::sqrt(light.strength / end_brightness - 1);
        const Beam beam = beam_angles(light);
        if (!(finite(beam.tan_x) && finite(beam.tan_y) && beam.tan_x > 0 && beam.tan_y > 0)) continue;
        const float lens = lens_offset(light, beam);
        const float extent = lens * (light.shape == WorldLightShape::Rect ? std::hypot(beam.tan_x, beam.tan_y) : beam.tan_x);
        const float reach = range + extent;
        if (!finite(reach) || !meets_grid(light, reach, layout.grid_params)) continue;
        const float dx = light.position[0] - focus_x, dz = light.position[2] - focus_z;
        wanted.push_back({light, beam, range, lens, reach, index, dx * dx + dz * dz});
    }
    // Allocate to nearer lights first. Input order replaces Core's stable light IDs.
    const auto nearer = [](const Candidate& a, const Candidate& b) {
        if (a.distance_squared != b.distance_squared) return a.distance_squared < b.distance_squared;
        return a.index < b.index;
    };
    if (wanted.size() > world_light_max_rows) {
        std::nth_element(wanted.begin(), wanted.begin() + world_light_max_rows, wanted.end(), nearer);
        wanted.resize(world_light_max_rows);
    }
    std::sort(wanted.begin(), wanted.end(), nearer);

    Atlas atlas;
    std::vector<PackedLight> packed;
    packed.reserve(wanted.size());
    for (const auto& candidate : wanted) {
        const WorldLight& light = candidate.light;
        const Beam& beam = candidate.beam;
        const float z_near = std::max(near_plane, candidate.lens), z_far = candidate.lens + candidate.range;
        // Core packs the unscaled light basis with zero edge and faces when no picture is needed.
        const bool pictures = !light.no_shadows;
        const unsigned edge = pictures ? tile_edge(light, beam, z_far, candidate.distance_squared) : 0;
        const unsigned count = !pictures ? 0 : light.shape == WorldLightShape::Point ? max_faces : 1;
        const float guard = pictures ? static_cast<float>(edge - 2) / static_cast<float>(edge) : 1.f;
        const float x_scale = pictures ? guard / beam.tan_x : 1.f, y_scale = pictures ? guard / beam.tan_y : 1.f;
        const Basis first = !pictures && light.shape == WorldLightShape::Point
            ? Basis{{0,0,1},{1,0,0},{0,1,0}} : face_basis(light, 0);
        Vec3 apex = light.position;
        for (unsigned axis = 0; axis < 3; ++axis) apex[axis] -= first.forward[axis] * candidate.lens;
        PackedLight entry{candidate.index, candidate.reach, {}, {}, count, light.far_lamp};
        const auto faces = std::span(entry.faces).first(count);
        for (unsigned face = 0; face < count; ++face)
            faces[face] = {face_matrix(apex, face == 0 ? first : face_basis(light, face), x_scale, y_scale, z_near, z_far),
                0, 0, edge, light.fixture_part};
        if (pictures && (!std::ranges::all_of(faces, [](const auto& face) { return all_finite(face.view_projection); }) ||
            !atlas.allocate(edge, faces)))
            continue;

        entry.row = {
            apex[0], apex[1], apex[2], candidate.range,
            light.color[0] * light.strength, light.color[1] * light.strength, light.color[2] * light.strength,
                static_cast<float>(light.shape),
            first.forward[0], first.forward[1], first.forward[2], x_scale,
            first.right[0], first.right[1], first.right[2], y_scale,
            first.up[0], first.up[1], first.up[2], beam_gain(light),
            beam.tan_x, beam.tan_y, beam.cos_outer, beam.cos_inner,
            static_cast<float>(edge), static_cast<float>(count), light.always ? 1.0f : 0.0f, candidate.lens,
        };
        for (unsigned face = 0; face < count; ++face) {
            entry.row[28 + 2 * face] = static_cast<float>(faces[face].x);
            entry.row[29 + 2 * face] = static_cast<float>(faces[face].y);
        }
        // Texel 10 follows all six possible face offsets, even for shadowless lamps.
        entry.row[40] = light.blink_period;
        entry.row[41] = light.blink_on;
        entry.row[42] = light.blink_phase;
        packed.push_back(entry);
    }

    std::ranges::sort(packed, {}, &PackedLight::index);
    layout.rows.reserve(packed.size() * world_light_row_floats);
    std::array<float, world_light_max_rows> ranks{};
    unsigned far_written = 0;
    for (const auto& entry : packed) {
        layout.rows.insert(layout.rows.end(), entry.row.begin(), entry.row.end());
        layout.faces.insert(layout.faces.end(), entry.faces.begin(), entry.faces.begin() + entry.face_count);
        const WorldLight& light = lights[entry.index];
        layout.has_always |= light.always;
        const unsigned row = layout.count++;
        if (entry.far_lamp) {
            // The first four texels of the final row hold up to 16 one-based indices.
            // Any unused slots stay zero and terminate the shader's scan.
            layout.grid[world_light_far_slot_base + far_written++] = static_cast<std::uint16_t>(row + 1);
            continue;
        }
        const Vec3 color{entry.row[4], entry.row[5], entry.row[6]};
        ranks[row] = dot(color, {0.2126f, 0.7152f, 0.0722f}) * entry.row[3];
        add_to_grid(layout, light, entry.reach, ranks);
    }
    return layout;
}

} // namespace native_viewer
