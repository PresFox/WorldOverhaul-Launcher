#pragma once
#include <cstdint>
#include <memory>

namespace native_viewer {
class EngineHost;
struct SceneVector;

// The terrain culler and cascades use the same extra visibility behind the camera.
inline float sun_frustum_extension(float sun_y) noexcept {
    if (sun_y < .15f) return -180.f;
    if (sun_y < .25f) return -120.f;
    if (sun_y < .35f) return -45.f;
    return -35.f;
}

// Owns the native cascaded shadow object and its managed render targets. The
// engine must outlive this object. All operations run on the rendering thread.
class NativeShadow {
public:
    NativeShadow();
    ~NativeShadow();
    NativeShadow(const NativeShadow&) = delete;
    NativeShadow& operator=(const NativeShadow&) = delete;
    void initialize(EngineHost& host, int detail);
    void shutdown() noexcept;
    void update(void* camera, const SceneVector& sun_direction);
    // Run before BeginNormal. For each cascade, select the caster shader and
    // render existing model/forest geometry after begin_cascade(index).
    void begin();
    void begin_cascade(unsigned index);
    const float* cascade_matrix(unsigned index) const;
    void set_caster_node(void* node);
    void end() noexcept;
    // Select the receiving shader first. Terrain/roads use slot3 and bias .1;
    // model BumpWShadow/BumpMirrorWShadow use slot6 and bias .15.
    void bind_receiver(void* shader, unsigned texture_slot, float native_bias);
    bool ready() const noexcept;
    void* native_shadow() const noexcept;
    void* texture() const noexcept;
    std::uint32_t atlas_size() const noexcept;
    float far_distance() const noexcept;
private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};
}
