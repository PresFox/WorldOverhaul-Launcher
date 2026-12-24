#pragma once

#include "preview_clock.h"
#include "terrain_scene.h"
#include "vehicle_motion_script.h"
#include <functional>
#include <memory>
#include <optional>
#include <string>
#include <vector>

namespace native_viewer {
class EngineHost;

struct PreviewEmitter {
    // The outlet can turn around the body. Core measures travel at the body
    // origin and applies that displacement to the current outlet.
    struct Sample { SceneVector outlet, body; bool active; };
    using PositionAt = std::function<Sample(SceneVector local, double seconds)>;
    std::string effect;
    SceneVector position;
    float duration{}; // Seconds from preview time zero. Zero emits continuously.
    PositionAt position_at{};
    float alpha{1}, size{1}, per_m{};
    bool core_moving{};
    std::vector<std::string> prefixes;
};

// Standalone preview of the installed C3D library's billboard effects.
class NativePreviewParticles {
public:
    explicit NativePreviewParticles(EngineHost& host);
    ~NativePreviewParticles();

    // Load the C3D library once per scene. Each vehicle appends its own set
    // during binding and keeps a separate spawn schedule per emitter.
    void load_folders(const std::vector<VehicleParticleFolder>& folders, std::vector<std::string>& warnings);
    void set_emitters(std::vector<PreviewEmitter>& emitters, bool append = false,
                      std::vector<std::string>* warnings = nullptr);
    void clear() noexcept;
    void update(const PreviewTime& time, void* native_camera);
    void draw(bool heat = false, void* camera = nullptr, const ParticleDepth& depth = {}) const;
    std::int64_t simulated_ticks() const noexcept;

private:
    struct Impl;
    EngineHost& host_;
    std::unique_ptr<Impl> impl_;
};
}
