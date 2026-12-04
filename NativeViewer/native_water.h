#pragma once
#include <cstdint>
#include <functional>
#include <optional>
#include <memory>
#include <string>

namespace native_viewer {
class EngineHost;

// Thin owner of C3D_WATER. EngineHost must outlive it, and a terrain which
// borrows object() must be destroyed before shutdown(). Render-thread only.
class NativeWater {
public:
    NativeWater();
    ~NativeWater();
    NativeWater(const NativeWater&) = delete;
    NativeWater& operator=(const NativeWater&) = delete;
    // Folder is relative to C3D's media prefix, normally "waterriver".
    void initialize(EngineHost& host, const std::string& water_asset_folder = "waterriver",
                    std::uint32_t bump_size = 512);
    void shutdown() noexcept;
    bool ready() const noexcept;
    void* object() const noexcept;
    float level() const noexcept;
    void set_level(float height);
    // The game water mesh is a square centred on the origin. With no override
    // use the extent authored in the water asset's script.
    void set_half_extent(std::optional<float> half_extent);
    bool uses_refraction() const noexcept;

    // Call after updating the active camera, before shadows/BeginNormal.
    // delta is C3D_TIMER::Power(1,false,false), not accumulated elapsed time.
    // Callbacks select native reflection/refraction shader techniques and use
    // RenderingSetNodeReflection; do not replace the active regular camera.
    // The supplied reflected camera is for terrain/object visibility tests.
    void render_prepasses(void* terrain, void* camera, float delta,
        const std::function<void(void* reflected_camera)>& draw_reflection,
        const std::function<void()>& draw_refraction);
    // Draw after opaque geometry, before the existing post-effect checkpoints.
    // Select the transition variant only when native secondary lighting is set.
    void draw_surface(bool lighting_transition = false, bool untiled = false);
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
