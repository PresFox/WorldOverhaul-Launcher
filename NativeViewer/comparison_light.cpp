#include "comparison_light.h"
#include "surface_sheet_capture.h"
#include <array>
#include <cmath>
#include <initializer_list>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {
using updater::Json;

Json fields(const Json& source, std::initializer_list<const char*> keys) {
    auto result=Json::Object();
    for (const auto key : keys) result.set(key,source.at(key));
    return result;
}

Json world_values(const Json& frame) {
    // Core's world.dayTime is the timer within a 60-second visual date. The
    // viewer knows date modulo 13, which cannot determine a calendar year/day.
    const auto date=clock_detail::normalized_cycle_date(static_cast<float>(frame.at("cycleDate").as_number()));
    const auto day=std::floor(date);
    // The world adopts the new date's target even before its lighting fade
    // completes. Sample the settled preset on the same date for that target.
    const auto preset=native_cycle_lighting(day+.5f).destination;
    const auto season=frame.string_at("season");
    auto world=Json::Object();
    world.set("year",Json::Null());
    world.set("dayOfYear",Json::Null());
    world.set("dayTime",Json::Number((date-day)*60.f));
    // WoCoreWorldInfo weather: DAY=0, SUNSET=1, NIGHT=2. Its seasons are one-based.
    world.set("weatherPreset",Json::Integer(preset==ClockPreset::Day ? 0 : preset==ClockPreset::Sunset ? 1 : 2));
    world.set("darkness",frame.at("darkness"));
    for (const auto key : {"groundDryness","temperature","windSpeed","snowing"})
        world.set(key,Json::Null());
    const int season_id=season=="grow" ? 1 : season=="harvest" ? 2 : season=="winter" ? 3 : 0;
    world.set("season",season_id ? Json::Integer(season_id) : Json::Null());
    world.set("seasonProgress",Json::Number(0)); // Fixed season, no active transition.
    return world;
}

Json light_state(const Json& frame, unsigned width, unsigned height) {
    const auto& light=frame.at("light");
    const auto& post=frame.at("post");
    const auto& measured=post.at("measuredLuminance");
    const auto& adapted=post.at("adaptedLuminance");
    const bool hdr_available=measured.is_number() && adapted.is_number();
    const bool custom_complete=frame.at("shaderFloats").is_object() &&
        frame.at("shaderVectors").is_object() && frame.at("shaderDisabled").is_array();
    const auto fade=frame.find("fade");

    // Match Core's capability flags: the viewer has no game world/icon lists.
    // Its partial world group below exposes the actual preview clock and season.
    auto flags=Json::Array();
    flags.push(Json::String("LIGHTING"));
    if (light.at("isWeather").as_bool()) flags.push(Json::String("LIGHTING_IS_WEATHER"));
    if (fade && fade->is_object()) flags.push(Json::String("FADING"));
    const auto& fog=light.at("fogOverride");
    if (fog.is_bool() && fog.as_bool()) flags.push(Json::String("FOG_OVERRIDE"));
    if (custom_complete) flags.push(Json::String("CUSTOM_VALUES"));
    flags.push(Json::String("POST_EFFECT"));
    if (hdr_available) flags.push(Json::String("HDR"));

    auto state=Json::Object();
    state.set("flags",std::move(flags));
    state.set("width",Json::Integer(width));
    state.set("height",Json::Integer(height));
    state.set("world",world_values(frame));
    state.set("light",fields(light,{"file","isWeather","sunDiffuse","sunSpecular","sunAmbient","sunDirection",
        "fogColor","fogDensity","fogPow","fogOverride","particleFactor","particleFireFactor","cloudsFactor",
        "fxEffect","fxEffectDistance","fxEffectMovementFactor","sfx"}));
    if (fade && fade->is_object()) state.set("fade",fields(*fade,{"file","factor"}));
    state.set("post",fields(post,{"middleGray","bloomScale","brightThreshold","brightOffset",
                                  "volumeFog","smoothParticles","heatParticles"}));
    if (hdr_available) {
        auto hdr=fields(post,{"measuredLuminance","adaptedLuminance"});
        // Core takeComparisonShot uses native float arithmetic and leaves the
        // zero-initialized exposure when the measured luminance is zero.
        const float luminance=static_cast<float>(measured.as_number());
        const auto& gray=post.at("middleGray");
        if (gray.is_number()) {
            const float exposure=luminance>0.f ? static_cast<float>(gray.as_number())/luminance : 0.f;
            hdr.set("exposure",std::isfinite(exposure) ? Json::Number(exposure) : Json::Null());
        } else {
            hdr.set("exposure",Json::Null());
        }
        state.set("hdr",std::move(hdr));
    }
    for (const auto key : {"shaderFloats","shaderVectors","shaderDisabled"})
        state.set(key,frame.at(key));
    return state;
}
}

updater::Json comparison_light(const updater::Json& frames, unsigned width, unsigned height) {
    constexpr std::array poses{"plan","three_quarter","grazing"};
    std::array<std::array<const Json*,poses.size()>,surface_sheet_phases.size()> grid{};
    if (!width || !height) throw std::invalid_argument("Capture dimensions must be positive");
    for (const auto& frame : frames.items()) {
        const auto row=frame.at("sheetRow").as_int64();
        const auto col=frame.at("sheetColumn").as_int64();
        if (row<1 || row>static_cast<int>(grid.size()) || col<0 || col>=static_cast<int>(poses.size()))
            throw std::invalid_argument("Invalid lighting comparison coordinates");
        const auto phase=surface_sheet_phases[static_cast<size_t>(row-1)].phase;
        if (frame.string_at("phase")!=game_phase_name(phase))
            throw std::invalid_argument("Lighting comparison phase does not match its sheet row");
        auto& cell=grid[static_cast<size_t>(row-1)][static_cast<size_t>(col)];
        if (cell) throw std::invalid_argument("Duplicate lighting comparison pose");
        cell=&frame;
    }
    auto result=Json::Object();
    for (size_t row=0;row<grid.size();++row) {
        auto level=Json::Object();
        for (size_t col=0;col<poses.size();++col) {
            if (!grid[row][col]) throw std::invalid_argument("Lighting comparison is missing a pose");
            level.set(poses[col],light_state(*grid[row][col],width,height));
        }
        result.set(game_phase_name(surface_sheet_phases[row].phase),std::move(level));
    }
    return result;
}
}
