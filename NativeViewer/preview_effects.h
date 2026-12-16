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
    ModelBounds load(PreviewClip clip);
    int animation_fps() const { return animation_ ? animation_->source_fps() : 0; }
    std::optional<std::array<float,16>> bone_matrix(const std::string& bone,const PreviewTime& time) const {
        return animation_?animation_->bone_matrix(bone,time):std::nullopt;
    }
    void move_animation(SceneVector position, SceneVector rotation, double source_frame);
    void particles(std::vector<PreviewEmitter> emitters);
    void sound(PreviewSound value);
    void move_sound(SceneVector position, SceneVector velocity, float pitch, float gain, bool moving);
    void pause() noexcept { audio_.pause(); }
    void clear() noexcept;
    updater::Json status(const PreviewTime& time) const;
    void update(const PreviewTime& time, CameraState camera, void* native_camera);
    void draw_model(void* shader, const PreviewTime& time) const;
    void draw_particles() const;
private:
    EngineHost* host_{};
    MeshLoader loader_;
    PreviewClip clip_;
    PreviewSound sound_;
    std::vector<PreviewEmitter> emitters_;
    std::unique_ptr<NativePreviewAnimation> animation_;
    std::unique_ptr<NativePreviewParticles> particles_;
    NativePreviewAudio audio_;
};
}
