#include "preview_sound_curves.h"

#include <cmath>
#include <filesystem>
#include <iostream>
#include <limits>
#include <stdexcept>
#include <string>

namespace fs = std::filesystem;
using native_viewer::PreviewSoundDrive;
using native_viewer::PreviewSoundProfile;
using native_viewer::preview_engine_sound;
using native_viewer::preview_underlay_sound;
using native_viewer::read_preview_sound_profile;

namespace {
void require_drive(PreviewSoundDrive actual, float pitch, float gain, const char* name) {
    constexpr float tolerance = 0.00001f;
    if (std::abs(actual.pitch - pitch) <= tolerance && std::abs(actual.gain - gain) <= tolerance) return;
    throw std::runtime_error(std::string(name) + ": expected pitch " + std::to_string(pitch) +
        " and gain " + std::to_string(gain) + ", got " + std::to_string(actual.pitch) +
        " and " + std::to_string(actual.gain));
}

void road_gears() {
    PreviewSoundProfile profile;
    profile.parameters = {
        {"gear1_maxspeed", 20}, {"gear1_frq_add", 0.7f}, {"gear1_frq_mul", 0.6f},
        {"gear1_vol_add", 0.5f}, {"gear1_vol_mul", 0.8f},
        {"gear2_maxspeed", 40}, {"gear2_frq_add", 0.9f}, {"gear2_frq_mul", 0.8f},
        {"gear2_vol_add", 0.6f}, {"gear2_vol_mul", 0.4f},
    };
    require_drive(preview_engine_sound(profile, false, 1, 100), 1, 0, "Road engine below movement threshold");
    require_drive(preview_engine_sound(profile, false, 10, 100), 0.91f, 0.78f, "Road engine in first gear");
    require_drive(preview_engine_sound(profile, false, 20, 100), 0.9f, 0.6f, "Road engine at second gear boundary");
    require_drive(preview_engine_sound(profile, false, 30, 100), 1.18f, 0.74f, "Road engine in second gear");
}

void rail_curves() {
    PreviewSoundProfile profile;
    profile.parameters = {
        {"engine_frq_add", 0.65f}, {"engine_frq_mul", 0.8f},
        {"engine_vol_add", 0.25f}, {"engine_vol_mul", 0.5f},
        {"underlay_rail_vol_fadein_start", 10}, {"underlay_rail_vol_fadein_end", 40},
        {"underlay_rail_frq_mul", 30}, {"underlay_rail_frq_min", 0.4f}, {"underlay_rail_frq_max", 1.4f},
    };
    require_drive(preview_engine_sound(profile, true, 0, 100), 1, 0, "Stopped rail engine");
    require_drive(preview_engine_sound(profile, true, 50, 100), 1.05f, 0.5f, "Rail engine at half preview speed");
    require_drive(preview_engine_sound(profile, true, 150, 100), 1.45f, 0.75f, "Rail engine load capped at preview top speed");
    require_drive(preview_engine_sound(profile, true, 10, 100, true), 0.6f, 0.25f, "Steam volume ramp");
    require_drive(preview_engine_sound(profile, true, 120, 130, true), 1.3f, 1, "Steam pitch and gain caps");
    require_drive(preview_underlay_sound(profile, "rail", 5), 0.4f, 0, "Rail rolling below fade start");
    require_drive(preview_underlay_sound(profile, "rail", 25), 25.0f / 30.0f, 0.5f, "Rail rolling half fade");
    require_drive(preview_underlay_sound(profile, "rail", 60), 1.4f, 1, "Rail rolling at full gain");
    require_drive(preview_underlay_sound(profile, "rail", std::numeric_limits<float>::quiet_NaN()),
                  1, 0, "Nonfinite speed suppresses rolling audio");
}

void installed_curves(const fs::path& media) {
    const auto truck = read_preview_sound_profile(media / "vehicles/covered_kmz_5320/script.ini", media);
    if (!truck.diagnostics.empty() || truck.events.at("sound_engine") != "engine_truck_newer_big_01_engine")
        throw std::runtime_error("Stock KmZ 5320 sound profiles did not resolve");
    require_drive(preview_engine_sound(truck, false, 0, 95), 1, 0, "KmZ 5320 stopped");
    require_drive(preview_engine_sound(truck, false, 10, 95), 1.175f, 1, "KmZ 5320 at 10 km/h");
    require_drive(preview_engine_sound(truck, false, 20, 95), 1, 0.9f, "KmZ 5320 upshifts at 20 km/h");
    require_drive(preview_engine_sound(truck, false, 95, 95), 1.0019388f, 0.9566327f, "KmZ 5320 at top speed");

    const auto steam = read_preview_sound_profile(media / "dlc3/vehicles/br80/script.ini", media);
    if (!steam.diagnostics.empty() || steam.events.at("sound_engine") != "steamlocos_engine_train_steam")
        throw std::runtime_error("Stock BR 80 sound profiles did not resolve");
    require_drive(preview_engine_sound(steam, true, 0, 45, true), 1, 0, "BR 80 stopped");
    require_drive(preview_engine_sound(steam, true, 6, 45, true), 0.6f, 1, "BR 80 steam gain saturates above 5 km/h");
    require_drive(preview_engine_sound(steam, true, 45, 45, true), 0.6f, 1, "BR 80 at top speed");
    require_drive(preview_underlay_sound(steam, "rail", 5), 0.5f, 0, "BR 80 rolling fade begins at 5 km/h");
    require_drive(preview_underlay_sound(steam, "rail", 12.5f), 0.5f, 0.5f, "BR 80 rolling at half gain");
    require_drive(preview_underlay_sound(steam, "rail", 45), 1.125f, 1, "BR 80 rolling at top speed");
}
}

int main(int argc, char** argv) {
    try {
        road_gears();
        rail_curves();
        if (argc > 1) installed_curves(fs::path(argv[1]) / "media_soviet");
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
