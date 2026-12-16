#pragma once

#include <memory>
#include <string>

namespace native_viewer {
class EngineHost;
struct CameraState;
struct PreviewTime;
struct SceneVector;

struct NativePreviewAudioStatus {
    std::string event;
    bool muted{true};
    bool playing{};
    // Pausing preserves the native source buffer.
    bool queued{};
};

// One optional sound context on the render thread. Stop it before unloading
// the EngineHost. Playback follows the real-time preview clock.
class NativePreviewAudio {
public:
    NativePreviewAudio();
    ~NativePreviewAudio();
    NativePreviewAudio(const NativePreviewAudio&) = delete;
    NativePreviewAudio& operator=(const NativePreviewAudio&) = delete;

    void set_loop(EngineHost& host, std::string event, SceneVector position, float volume = 0.0f,
                  bool loop = true, float pitch = 1.0f);
    // Update the selected source. Velocity is in world units per second and
    // gain scales the source independently of the selected master volume.
    void set_motion(SceneVector position, SceneVector velocity, float pitch, float gain, bool moving);
    void tick(const CameraState& camera, const PreviewTime& time);
    void pause() noexcept;
    // Release the selected sound and preserve the mixer and last event bank.
    void clear() noexcept;
    void stop() noexcept;
    NativePreviewAudioStatus status() const;

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
    bool queued_after_stop_{};
};
}
