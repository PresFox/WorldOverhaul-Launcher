#pragma once

#include "preview_clock.h"
#include "terrain_scene.h"
#include <functional>
#include <memory>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {
class EngineHost;

struct PreviewEmitter {
    using PositionAt = std::function<std::optional<SceneVector>(SceneVector local, double seconds)>;
    std::string effect;
    SceneVector position;
    float duration{}; // Seconds from preview time zero. Zero emits continuously.
    // Sampled at each simulation substep. Return no position to skip new spawns.
    PositionAt position_at{};
};

// Standalone preview of the installed C3D library's billboard effects.
class NativePreviewParticles {
public:
    explicit NativePreviewParticles(EngineHost& host);
    ~NativePreviewParticles();

    void set_emitters(const std::vector<PreviewEmitter>& emitters);
    void clear() noexcept;
    void update(const PreviewTime& time, void* native_camera);
    void draw() const;
    std::int64_t simulated_ticks() const noexcept;

private:
    struct Impl;
    EngineHost& host_;
    std::unique_ptr<Impl> impl_;
};
}
