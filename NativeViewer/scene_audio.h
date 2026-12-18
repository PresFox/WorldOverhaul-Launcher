#pragma once

#include <filesystem>
#include <memory>
#include <span>
#include <string>

namespace native_viewer {

struct FilmVoice {
    std::string id;
    std::string event;
    float x{}, y{}, z{}, pitch{1}, volume{};
    bool loop{true};
};

// Each mix or append advances the same deterministic mixer by one video frame.
class SceneAudio {
public:
    SceneAudio(const std::filesystem::path& media, int fps);
    SceneAudio(const std::filesystem::path& media, const std::filesystem::path& output, int fps);
    ~SceneAudio();
    SceneAudio(const SceneAudio&) = delete;
    SceneAudio& operator=(const SceneAudio&) = delete;

    // Interleaved 48 kHz stereo PCM16 LE, valid until the next mix or append.
    std::span<const char> mix(float camera_x, float camera_y, float camera_z, float yaw,
                              std::span<const FilmVoice> voices);
    // WAV output only. Call finish after the final append to patch RIFF sizes.
    void append(float camera_x, float camera_y, float camera_z, float yaw,
                std::span<const FilmVoice> voices);
    void finish();

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}
