#pragma once

#include <array>
#include <cstdint>
#include <span>
#include <vector>

namespace native_viewer {

enum class WorldLightShape { Spot, Rect, Point };

struct WorldLight {
    WorldLightShape shape{WorldLightShape::Point};
    std::array<float, 3> position{}, direction{0, 0, 1}, up{0, 1, 0}, color{1, 1, 1}; // Linear RGB.
    // A positive legacy range is migrated to strength as in Core's old save loader. New lamps leave it zero.
    float strength{1}, range{}, cone_angle{}, horizontal_angle{}, vertical_angle{};
    bool always{};
    bool operator==(const WorldLight&) const = default;
    std::uint64_t fixture_part{}; // Resolved instance, owner and part identity. Zero is unbound.
    float aperture_radius{}, aperture_width{}, aperture_height{}; // Spot radius or full Rect dimensions, metres.
    bool no_shadows{}; // Skip pictures but keep terrain occlusion.
    bool far_lamp{}; // Use the shared far list instead of ordinary cells.
    float blink_period{}, blink_on{0.5f}, blink_phase{}; // Seconds (zero = steady), on fraction, phase in cycles.
    bool bulb{}; // Small point lamp on Core's separate grid, without pictures or terrain tests.
    float glow_radius{};
    std::uint32_t wire{};
    float wire_thickness{0.01f};
    std::array<float, 3> wire_color{}; // sRGB, normalised to [0,1].
};

struct WorldLightFace {
    std::array<float, 16> view_projection; // C3D row-vector layout
    unsigned x, y, edge;
    std::uint64_t fixture_part{}; // CPU-only caster exclusion, shared by all faces of a lamp.

    [[nodiscard]] bool excludes_caster(std::uint64_t caster_part) const {
        return fixture_part != 0 && fixture_part == caster_part;
    }
};

inline constexpr unsigned world_light_row_contract = 7;
inline constexpr unsigned world_light_atlas_size = 4096;
inline constexpr unsigned world_light_grid_cells = 128;
inline constexpr unsigned world_light_grid_width = world_light_grid_cells * 2;
inline constexpr unsigned world_light_grid_slots_per_cell = 8;
inline constexpr unsigned world_light_grid_rows = world_light_grid_cells + 1;
inline constexpr unsigned world_light_far_slots = 16;
inline constexpr unsigned world_light_far_slot_base =
    world_light_grid_cells * world_light_grid_cells * world_light_grid_slots_per_cell;
inline constexpr unsigned world_light_row_texels = 11;
inline constexpr unsigned world_light_row_floats = world_light_row_texels * 4;
inline constexpr unsigned world_light_max_rows = 1024;
inline constexpr unsigned world_light_max_bulbs = 4096;
inline constexpr unsigned world_light_bulb_texels = 3;
inline constexpr unsigned world_light_bulb_floats = world_light_bulb_texels * 4;
inline constexpr unsigned world_light_bulb_cells = 128;
inline constexpr unsigned world_light_bulb_slots = 128;
inline constexpr unsigned world_light_bulb_width = world_light_bulb_cells * world_light_bulb_slots / 4;

// The 512 m bulb grid moves independently of the ordinary lights and their shadow atlas.
struct WorldLightBulbLayout {
    std::vector<WorldLight> lights;  // Admitted rows in source order, also used to draw the bright spots.
    std::vector<float> rows;         // WLBulbTex: RGBA32_FLOAT, three texels per bulb.
    std::vector<std::uint16_t> grid; // WLBulbGridTex: RGBA16_UINT, 32 texels per cell.
    std::array<float, 4> grid_params{}; // WL_Bulb: origin X/Z, reciprocal cell size, grid cells or zero.
    unsigned overflow_cells{};
    bool has_always{}, truncated{};
};

struct WorldLightLayout {
    std::vector<WorldLightFace> faces; // Table order, with point faces in +X, -X, +Y, -Y, +Z, -Z order.
    std::vector<float> rows;           // WLLightTex: RGBA32_FLOAT, eleven texels per light.
    std::vector<std::uint16_t> grid;   // WLGridTex: RGBA16_UINT, two texels per cell, then the far list row.
    std::array<float, 4> grid_params; // WL_Grid: origin X/Z, reciprocal cell size, grid cells.
    unsigned count{};
    bool has_always{};
};

// Positions and axes are authored in world space. Validation throws std::invalid_argument.
[[nodiscard]] float world_light_srgb_to_linear(std::uint8_t channel);
void validate_world_light(const WorldLight& light);
[[nodiscard]] WorldLightLayout build_world_light_layout(std::span<const WorldLight> lights, float focus_x, float focus_z);
[[nodiscard]] float world_light_bulb_origin(float focus);
[[nodiscard]] WorldLightBulbLayout build_world_light_bulb_layout(std::span<const WorldLight> lights,
    float focus_x, float focus_z);

} // namespace native_viewer
