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

// Deterministic, offline scene-to-WAV mixer. Call append once for every video
// frame, in order, then call finish to write the final RIFF sizes.
class SceneAudio {
public:
    SceneAudio(const std::filesystem::path& media, const std::filesystem::path& output, int fps);
    ~SceneAudio();
    SceneAudio(const SceneAudio&) = delete;
    SceneAudio& operator=(const SceneAudio&) = delete;

    void append(float camera_x, float camera_y, float camera_z, float yaw,
                std::span<const FilmVoice> voices);
    void finish();

private:
    struct Impl;
    std::unique_ptr<Impl> impl_;
};

}
