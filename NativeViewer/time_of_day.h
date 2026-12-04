#pragma once
#include "terrain_scene.h"
#include <algorithm>
#include <array>
#include <charconv>
#include <cmath>
#include <numbers>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
enum class GamePhase { Day, Dusk, Night, Dawn };

inline float normalize_time_of_day(float hour) {
    if(!std::isfinite(hour)||hour<0||hour>24)
        throw std::invalid_argument("Time must be within 0..24 hours");
    return hour==24?0.f:hour;
}

namespace clock_detail {
struct PhaseSample { GamePhase phase; const char* name; float date; };
// Named comparisons seek these moments on the same orbit as the preview clock.
inline constexpr std::array<PhaseSample,4> phase_samples{{
    {GamePhase::Day,   "day",   1.75f},
    {GamePhase::Dusk,  "dusk",  6.5f},
    {GamePhase::Night, "night", 8.25f},
    {GamePhase::Dawn,  "dawn",  9.5f}
}};

inline constexpr const PhaseSample& phase_sample(GamePhase phase) {
    for (const auto& sample : phase_samples)
        if (sample.phase == phase) return sample;
    throw std::invalid_argument("Unknown game phase");
}

inline float normalized_cycle_date(float date) {
    if (!std::isfinite(date) || date < 0 || date > 13)
        throw std::invalid_argument("Native visual date must be within 0..13");
    return date == 13.f ? 0.f : date;
}

// The game has 13 visual dates, 60 scaled seconds each, and no wall-clock hour.
// These preview anchors put midnight/noon at the moon/sun apex and 06:00/18:00
// at the completed dawn/dusk preset. The native cycle is independent of season.
inline constexpr std::array<double,5> dates_at_six_hour_intervals{8.25,9.25,14.75,19.25,21.25};

// SOVIET64 140008F50.c:228-254. The moving directional source follows the
// long sun arc and short, returning moon arc; both stay above the horizon.
inline float moving_light_position(float cycle_date) {
    const int day = static_cast<int>(cycle_date);
    return (day + 17) % 13 + (cycle_date - day);
}
inline constexpr float moon_arc_start = 11.5f;
inline float light_angle(float cycle_date) {
    const float t = moving_light_position(cycle_date);
    const float phase = t < moon_arc_start ? (t * 0.5f) / 11.5f : ((t - moon_arc_start) * 0.5f) / 1.5f + 0.5f;
    const float arc = std::clamp(std::min(phase,1.f - phase),0.03f,0.47f);
    return arc * (2.f * std::numbers::pi_v<float>);
}
inline SceneVector moving_light_direction(float date) {
    const float angle = light_angle(date);
    float x = std::cos(angle), y = std::sin(angle);
    // The game normalizes the orbital XY vector, translates it by +1 on Z,
    // then normalizes the resulting 3-D direction passed to C3D_LIGHTING.
    const float planar_length = std::sqrt(x*x + y*y);
    x /= planar_length;
    y /= planar_length;
    const float length = std::sqrt(x*x + y*y + 1.f);
    return {x / length, y / length, 1.f / length};
}
}

inline constexpr const char* game_phase_name(GamePhase phase) {
    return clock_detail::phase_sample(phase).name;
}
inline constexpr float game_phase_date(GamePhase phase) {
    return clock_detail::phase_sample(phase).date;
}
inline GamePhase parse_game_phase(std::string_view name) {
    for (const auto& sample : clock_detail::phase_samples)
        if (name == sample.name) return sample.phase;
    throw std::invalid_argument("Game phase must be day, dusk, night or dawn");
}

inline float native_cycle_date(float hour) {
    const double h = normalize_time_of_day(hour);
    const auto interval = static_cast<std::size_t>(h / 6.0);
    const auto& dates = clock_detail::dates_at_six_hour_intervals;
    const float date = static_cast<float>(std::lerp(dates[interval],dates[interval+1],
                                                   (h - 6.0 * interval) / 6.0));
    return date >= 13.f ? date - 13.f : date;
}

inline float native_cycle_hour(float cycle_date) {
    cycle_date = clock_detail::normalized_cycle_date(cycle_date);
    const auto& dates = clock_detail::dates_at_six_hour_intervals;
    const double date = cycle_date < dates.front() ? cycle_date + 13.0 : cycle_date;
    for (std::size_t i = 0; i+1 < dates.size(); ++i) {
        if (date <= dates[i+1]) {
            const double fraction = (date - dates[i]) / (dates[i+1] - dates[i]);
            return normalize_time_of_day(static_cast<float>(6.0 * (i + fraction)));
        }
    }
    throw std::logic_error("Invalid native clock anchors");
}

enum class ClockPreset { Day, Sunset, Night };
inline const char* clock_preset_name(ClockPreset preset) {
    switch (preset) {
        case ClockPreset::Day: return "day";
        case ClockPreset::Sunset: return "sunset";
        case ClockPreset::Night: return "night";
    }
    throw std::logic_error("Unknown clock preset");
}
struct NativeClockLighting {
    ClockPreset source, destination;
    float factor, darkness;
    SceneVector direction;
    float cycle_date;
};

// Clear-weather progression from 140333BD0.c:35-55,124-142,154-175.
inline NativeClockLighting native_cycle_lighting(float cycle_date) {
    const float date = clock_detail::normalized_cycle_date(cycle_date);
    const int day = static_cast<int>(date);
    const auto preset = [](int d) {
        if (d == 6 || d == 9) return ClockPreset::Sunset;
        if (d == 7 || d == 8) return ClockPreset::Night;
        return ClockPreset::Day;
    };
    auto source = preset((day + 12) % 13);
    auto destination = preset(day);
    float factor = (date - day) * 4.f; // A change takes 15 of a date's 60 seconds.
    if (source == destination || factor >= 1.f) {
        source = destination;
        factor = 0;
    } else if (factor == 0.f) {
        destination = source;
    }
    const float darkness = std::lerp(float(source == ClockPreset::Night),
                                     float(destination == ClockPreset::Night),factor);
    return {source,destination,factor,darkness,clock_detail::moving_light_direction(date),date};
}
inline NativeClockLighting game_phase_lighting(GamePhase phase) {
    return native_cycle_lighting(game_phase_date(phase));
}
inline NativeClockLighting native_clock_lighting(float hour) {
    return native_cycle_lighting(native_cycle_date(hour));
}

inline double sun_angle(float hour) {
    return clock_detail::light_angle(native_cycle_date(hour));
}
inline SceneVector time_sun_direction(float hour) {
    return native_clock_lighting(hour).direction;
}
// Existing daylight API uses 0=day, .5=sunset, 1=night. At dawn the ordered
// pair runs backwards, so source/destination carry information this scalar loses.
inline float clock_daylight(const NativeClockLighting& light) {
    return 0.5f * std::lerp(static_cast<float>(light.source),static_cast<float>(light.destination),light.factor);
}
inline float time_daylight(float hour) { return clock_daylight(native_clock_lighting(hour)); }
inline float daylight_time(float value) {
    if(!std::isfinite(value)||value<0||value>1)
        throw std::invalid_argument("Daylight must be within 0..1");
    if (value == 0.f) return 12.f;
    if (value == .5f) return 18.f;
    if (value == 1.f) return 0.f;
    // Select the evening transition for intermediate legacy values.
    return native_cycle_hour(value < .5f ? 6.f + .5f * value : 7.f + .5f * (value - .5f));
}
inline float parse_time_of_day(std::string_view value) {
    const auto colon=value.find(':');
    if(colon!=std::string_view::npos) {
        // HH:mm is strict, including 24:00 as the midnight alias.
        if(colon!=2||value.size()!=5||value[0]<'0'||value[0]>'9'||value[1]<'0'||value[1]>'9'||
           value[3]<'0'||value[3]>'9'||value[4]<'0'||value[4]>'9')
            throw std::invalid_argument("Time must be decimal hours or HH:mm");
        const unsigned hour=(value[0]-'0')*10+value[1]-'0',minute=(value[3]-'0')*10+value[4]-'0';
        if(minute>=60||hour>24||(hour==24&&minute!=0))
            throw std::invalid_argument("Time must be within 00:00..24:00");
        return normalize_time_of_day(static_cast<float>(hour)+static_cast<float>(minute)/60.f);
    }
    if(value.empty())throw std::invalid_argument("Time must be decimal hours or HH:mm");
    double hour{};
    const auto result=std::from_chars(value.data(),value.data()+value.size(),hour);
    if(result.ec!=std::errc{}||result.ptr!=value.data()+value.size())
        throw std::invalid_argument("Time must be decimal hours or HH:mm");
    if(!std::isfinite(hour)||hour<0||hour>24)throw std::invalid_argument("Time must be within 0..24 hours");
    return normalize_time_of_day(static_cast<float>(hour));
}
}
