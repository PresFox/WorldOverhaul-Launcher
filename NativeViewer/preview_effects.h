#pragma once
#include "native_preview_animation.h"
#include "native_preview_audio.h"
#include "native_preview_particles.h"

namespace native_viewer {
struct PreviewClip {
    std::string model, material, animation;
    SceneVector position, rotation;
};
struct PreviewSound {
    std::string event;
    SceneVector position;
    float volume{};
    bool loop{true};
    float pitch{1};
};

// Keep editor selections across device recreation. Release all borrowed C3D
// objects before the engine DLL unloads, including on an unsuccessful resize.
class PreviewEffects {
public:
    using MeshLoader = std::function<void*(const PreviewClip&)>;
    void attach(EngineHost& host, MeshLoader loader);
    void detach() noexcept;
    // Channel zero remains the single-vehicle and standalone editor API.
    PreviewEffects& add_vehicle();
    PreviewEffects& vehicle(std::size_t index) { return index ? *vehicles_.at(index-1) : *this; }
    const PreviewEffects& vehicle(std::size_t index) const { return index ? *vehicles_.at(index-1) : *this; }
    ModelBounds load(PreviewClip clip);
    int animation_fps() const { return animation_ ? animation_->source_fps() : 0; }
    std::optional<std::array<float,16>> bone_matrix(const std::string& bone,const PreviewTime& time) const {
        return animation_?animation_->bone_matrix(bone,time):std::nullopt;
    }
    void move_animation(SceneVector position, SceneVector rotation, double source_frame);
    void particle_folders(std::vector<VehicleParticleFolder> folders, std::vector<std::string>& warnings);
    void particles(std::vector<PreviewEmitter> emitters, std::vector<std::string>* warnings = nullptr);
    void sound(PreviewSound value);
    void move_sound(SceneVector position, SceneVector velocity, float pitch, float gain, bool moving);
    void pause() noexcept;
    void clear() noexcept;
    updater::Json status(const PreviewTime& time) const;
    void update(const PreviewTime& time, CameraState camera, void* native_camera);
    void draw_model(void* shader, const PreviewTime& time) const;
    bool has_particles() const { return particle_pool_ && particle_pool_->simulated_ticks() > 0; }
    void draw_particles() const;
    void draw_heat_particles(void* camera, const ParticleDepth& depth) const;
private:
    void attach_channel(EngineHost& host, MeshLoader loader, NativePreviewParticles& pool);
    std::vector<std::unique_ptr<PreviewEffects>> vehicles_;
    EngineHost* host_{};
    MeshLoader loader_;
    PreviewClip clip_;
    PreviewSound sound_;
    std::vector<PreviewEmitter> emitters_;
    std::vector<VehicleParticleFolder> particle_folders_;
    std::unique_ptr<NativePreviewAnimation> animation_;
    std::unique_ptr<NativePreviewParticles> particle_pool_;
    NativePreviewParticles* particles_{};
    NativePreviewAudio audio_;
};
}
