#pragma once

#include <filesystem>
#include <map>
#include <string>
#include <vector>

namespace native_viewer {

struct PreviewSoundProfile {
    std::map<std::string, std::string> events;
    std::map<std::string, float> parameters;
    std::vector<std::string> diagnostics;
};

// Apply each listed profile in script order. Missing keys retain prior values.
// Plain profiles are media-relative. WORKSHOP profiles are relative to the
// directory containing the vehicle script, including when outside media_root.
// Bank registration and event lookup belong to the audio player.
PreviewSoundProfile read_preview_sound_profile(
    const std::filesystem::path& vehicle_script, const std::filesystem::path& media_root);

}
