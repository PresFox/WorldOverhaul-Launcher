#pragma once
#include "frame_stream.h"
#include "preview_clock.h"
#include "recording_sink.h"
#include "scene_audio.h"
#include <vector>

namespace updater { class Json; }
namespace native_viewer {
class TerrainScene;

// The render thread owns the readback and the media writer for one take.
class SceneRecording {
public:
    SceneRecording(TerrainScene& scene, const std::filesystem::path& media,
                   const std::filesystem::path& output, unsigned width, unsigned height);
    ~SceneRecording();
    void capture();
    void wait_for_tick();
    void finish();

private:
    TerrainScene& scene_;
    const unsigned width_;
    FrameReadback readback_;
    std::vector<std::uint32_t> pixels_;
    SceneAudio audio_;
    RecordingSink sink_;
    PreviewClock::Point next_tick_;
    void* timer_{};
};

// Keep the result available to scripts after a timed take has finished.
class RecordingSession {
public:
    void start(TerrainScene& scene, const std::filesystem::path& media,
               const std::filesystem::path& output, unsigned width, unsigned height,
               std::int64_t limit=0);
    void stop();
    void capture();
    void wait_for_tick() { if(take_)take_->wait_for_tick(); }
    bool active() const { return bool(take_); }
    bool at_limit() const { return limit_ && frames_>=limit_; }
    std::int64_t frames() const { return frames_; }
    updater::Json status() const;

private:
    std::unique_ptr<SceneRecording> take_;
    std::filesystem::path path_;
    std::int64_t frames_{},limit_{};
    std::string error_;
};
}
