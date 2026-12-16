#pragma once

#include "preview_sound_profile.h"

#include <algorithm>
#include <array>
#include <cmath>
#include <string_view>

namespace native_viewer {
struct PreviewSoundDrive {
    float pitch{1.0f};
    float gain{};
};

namespace preview_sound_curve_detail {
inline double parameter(const PreviewSoundProfile& profile, const std::string& name, double fallback) {
    const auto value = profile.parameters.find(name);
    return value != profile.parameters.end() && std::isfinite(value->second) ? value->second : fallback;
}

inline PreviewSoundDrive drive(double pitch, double gain) {
    return {static_cast<float>(std::clamp(pitch, 1.0 / 1024.0, 2.0)),
            static_cast<float>(std::clamp(gain, 0.0, 1.0))};
}
}

inline PreviewSoundDrive preview_engine_sound(const PreviewSoundProfile& profile, bool rail, float speed_kmh,
                                              float max_speed_kmh, bool steam = false) {
    using preview_sound_curve_detail::drive;
    using preview_sound_curve_detail::parameter;
    if (!std::isfinite(speed_kmh) || speed_kmh <= 1.0f) return {};
    const double speed = speed_kmh;

    if (rail || (!profile.parameters.contains("gear1_maxspeed") &&
                 (profile.parameters.contains("engine_frq_add") || profile.parameters.contains("engine_frq_mul")))) {
        // The game uses simulated traction demand; the preview has only a
        // scripted speed. Use the fraction of top speed as its load estimate.
        const double maximum = std::isfinite(max_speed_kmh) && max_speed_kmh > 0 ? max_speed_kmh : 100.0;
        const double load = std::clamp(speed / maximum, 0.0, 1.0);
        double pitch = parameter(profile, "engine_frq_add", 0.75) + load * parameter(profile, "engine_frq_mul", 0.5);
        double gain = parameter(profile, "engine_vol_add", 0.5) + load * parameter(profile, "engine_vol_mul", 0.5);
        if (rail && steam) {
            pitch = std::clamp(speed / 80.0, 0.6, 1.3);
            const double span = parameter(profile, "underlay_rail_vol_fadein_end", 50) - 20;
            // Stock BR 80 uses a zero span. Native gain saturates as soon
            // as the moving numerator is positive.
            if (speed > 5) gain = span == 0 ? 1.0 : (speed - 5) / span;
        }
        return drive(pitch, gain);
    }

    // Keep an engine-only profile usable with ordinary road bands. Authored
    // maxima and coefficient values replace each corresponding fallback.
    constexpr std::array<double, 5> fallback_maxima{20, 40, 70, 95, 150};
    constexpr std::array<std::string_view, 5> gear_names{"gear1_", "gear2_", "gear3_", "gear4_", "gear5_"};
    PreviewSoundDrive last_band;
    double lower = 0;
    for (std::size_t gear = 0; gear < gear_names.size(); ++gear) {
        const std::string prefix(gear_names[gear]);
        const double upper = parameter(profile, prefix + "maxspeed", fallback_maxima[gear]);
        if (upper <= lower) continue;
        const double fraction = std::clamp((speed - lower) / (upper - lower), 0.0, 1.0);
        const double curve = 0.6 * fraction * fraction + 0.4 * fraction;
        last_band = drive(parameter(profile, prefix + "frq_add", 0.7) + curve * parameter(profile, prefix + "frq_mul", 0.6),
                          parameter(profile, prefix + "vol_add", 0.65) + curve * parameter(profile, prefix + "vol_mul", 0.35));
        if (speed < upper) break;
        lower = upper;
    }
    return last_band;
}

inline PreviewSoundDrive preview_underlay_sound(const PreviewSoundProfile& profile, std::string_view surface,
                                                float speed_kmh) {
    using preview_sound_curve_detail::drive;
    using preview_sound_curve_detail::parameter;
    if (!std::isfinite(speed_kmh) || speed_kmh <= 0.0f) return {};
    const std::string prefix = "underlay_" + std::string(surface) + '_';
    const double start = parameter(profile, prefix + "vol_fadein_start", 10);
    const double end = parameter(profile, prefix + "vol_fadein_end", 50);
    const double divisor = parameter(profile, prefix + "frq_mul", surface == "rail" ? 70 : 50);
    const double minimum = parameter(profile, prefix + "frq_min", 0.2);
    const double maximum = std::max(minimum, parameter(profile, prefix + "frq_max", 1.6));
    const double pitch = divisor > 0 ? std::clamp(speed_kmh / divisor, minimum, maximum) : 1;
    const double gain = end > start ? (speed_kmh - start) / (end - start) : double(speed_kmh > start);
    return drive(pitch, gain);
}
}
