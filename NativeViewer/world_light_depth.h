#pragma once

#include <array>
#include <cstdint>
#include <memory>
#include <span>

struct ID3D11Device;
struct ID3D11DeviceContext;
struct ID3D11Texture2D;

namespace native_viewer {

class EngineHost;
struct WorldLightLayout;

struct WorldLightCaster {
    void* mesh{};
    void* material{};
    std::array<float, 16> matrix{};
    bool mirrored{};
    int mesh_part{-1};
    std::array<float, 3> center{}, extent{}; // World-space axis-aligned bounds
    float tree_clip{-1.f}; // Nonnegative for trees, using the native type's alpha cut-out.
    std::uint64_t fixture_part{}; // Same resolved identity as the lamp bound to this part.
};

// Used on the viewer's render thread before BeginNormal. The engine must outlive the pass.
class WorldLightDepth {
public:
    WorldLightDepth();
    ~WorldLightDepth();
    WorldLightDepth(const WorldLightDepth&) = delete;
    WorldLightDepth& operator=(const WorldLightDepth&) = delete;

    void initialize(EngineHost& host, ID3D11Device* device);
    void draw(ID3D11DeviceContext* context, ID3D11Texture2D* atlas, void* building_effect, void* tree_effect,
              const WorldLightLayout& layout, std::span<const WorldLightCaster> casters);

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

} // namespace native_viewer
