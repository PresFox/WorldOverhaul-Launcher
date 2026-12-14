#pragma once

#include "core_settings.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>

struct ID3D11Device;
struct ID3D11Resource;
struct ID3D11ShaderResourceView;

namespace native_viewer {

class EngineHost;

struct WorldLightHeightMap {
    std::array<float, 3> offset{};           // Native minimum X/Z and base height Y, in world metres.
    std::array<float, 2> size{};             // Native X/Z world size in metres.
    float height_scale{};                   // Height at texel value 1, before the Y offset.
    std::array<std::uint32_t, 2> texels{};   // D3D texture width and height.
    std::array<std::int32_t, 2> api_texels{}; // Dimensions reported by C3D_TERRAIN.
};

struct WorldLightHeightConstants {
    std::array<float, 4> height{}, height2{}, height3{};
    bool operator==(const WorldLightHeightConstants&) const = default;
};

inline constexpr int world_light_default_height_taps = 8;

[[nodiscard]] inline constexpr int clamp_world_light_height_taps(std::int64_t taps) noexcept {
    return static_cast<int>(std::clamp<std::int64_t>(taps, 2, 16));
}

struct WorldLightHeightSettings {
    int mode{1};
    int taps{world_light_default_height_taps};

    explicit WorldLightHeightSettings(const std::filesystem::path& mod) {
        const auto block = core_settings::integer(core_settings::read(mod, "worldlightterrainblock"));
        if (block && *block >= 0 && *block <= 2) mode = static_cast<int>(*block);
        const auto count = core_settings::integer(core_settings::read(mod, "worldlightterraintaps"));
        if (count) taps = clamp_world_light_height_taps(*count);
    }
};

// Core's height-map sampling coordinates and ray tolerances, expressed in world metres.
[[nodiscard]] inline bool make_world_light_height_constants(
    const WorldLightHeightMap& map, int taps, WorldLightHeightConstants& out) noexcept {
    out = {};
    if (!std::ranges::all_of(map.offset, [](float value) { return std::isfinite(value); }) ||
        !std::isfinite(map.height_scale) || map.height_scale <= 0.0f) return false;
    for (unsigned axis = 0; axis < 2; ++axis) {
        if (!(map.size[axis] > 0.0f && map.size[axis] <= 1.0e6f) ||
            map.texels[axis] < 16 || map.texels[axis] > 16384 ||
            map.api_texels[axis] != static_cast<std::int32_t>(map.texels[axis]))
            return false;
    }

    const float nx = static_cast<float>(map.texels[0]);
    const float nz = static_cast<float>(map.texels[1]);
    const float tau = std::min(map.size[0] / nx, map.size[1] / nz);
    if (!(tau > 0.0f) || !std::isfinite(1.0f / tau)) return false;
    out.height = {map.offset[0], map.offset[2], 1.0f / map.size[0], 1.0f / map.size[1]};
    out.height2 = {map.height_scale, map.offset[1], 0.5f / nx, 0.5f / nz};
    out.height3 = {1.0f / tau, static_cast<float>(clamp_world_light_height_taps(taps)),
        std::clamp(0.036f * tau, 0.20f, 0.60f), std::clamp(0.025f * tau, 0.12f, 0.40f)};
    return true;
}

// Render thread only. Call for a live terrain on the verified C3D 1.2.0.9 engine.
class WorldLightHeight {
public:
    WorldLightHeight() = default;
    ~WorldLightHeight();
    WorldLightHeight(const WorldLightHeight&) = delete;
    WorldLightHeight& operator=(const WorldLightHeight&) = delete;

    // Checks the native terrain's current resource. A failed update clears the view and constants.
    [[nodiscard]] bool update(EngineHost& host, void* terrain, ID3D11Device* device, int taps) noexcept;
    void reset() noexcept;
    [[nodiscard]] ID3D11ShaderResourceView* view() const noexcept { return view_; }
    [[nodiscard]] const WorldLightHeightConstants& constants() const noexcept { return constants_; }

private:
    ID3D11ShaderResourceView* view_{}; // Owned. It keeps both the texture and its device alive.
    ID3D11Resource* resource_key_{};
    ID3D11Device* device_key_{};
    std::array<std::uint32_t, 2> texels_{};
    WorldLightHeightConstants constants_{};
};

} // namespace native_viewer
