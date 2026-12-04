#include "capture_light.h"
#include "engine_host.h"
#include <array>
#include <cmath>
#include <cstring>
#include <optional>

namespace native_viewer {
namespace {
using updater::Json;

Json number(float value) {
    return std::isfinite(value) ? Json::Number(value) : Json::Null();
}

// C3D's x64 vector getters return through a destination supplied in RDX.
template<size_t N>
Json vector_value(const EngineHost& host, void* light, const char* getter) {
    std::array<float,N> value{};
    host.resolve<float*(*)(void*,float*)>(getter)(light,value.data());
    auto result=Json::Array();
    for (float component : value) result.push(number(component));
    return result;
}

Json text_value(const EngineHost& host, void* light, const char* getter) {
    const char* text=host.resolve<const char*(*)(void*)>(getter)(light);
    if (!text) return Json::Null();
    // The returned strings occupy fields inside the 0x270-byte light.
    const auto base=reinterpret_cast<std::uintptr_t>(light);
    const auto address=reinterpret_cast<std::uintptr_t>(text);
    if (address<base || address-base>=0x270) return Json::Null();
    const auto end=static_cast<const char*>(std::memchr(text,0,0x270-(address-base)));
    return end ? Json::String(std::string(text,end)) : Json::Null();
}

constexpr auto file_getter="?GetFileName@C3D_LIGHTING@@QEAAPEADXZ";
constexpr auto fog_color_getter="?GetFogColor@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ";

// GetFogColor and GetFogDensity return the volume-fog override when active.
// GetFogPow always reports the base power. Match the layout checks in Core's
// camera/shot_state.cpp before reading the two unexported fields.
bool known_volume_fog_layout(const EngineHost& host) {
    constexpr unsigned char flag_and_color[]={0x80,0x79,0x6c,0x00,0x48,0x8b,0xc2,0x74,0x08,0x0f,0x10,0x41,0x70};
    constexpr unsigned char store_power[]={0xf3,0x0f,0x11,0x93,0x84,0x00,0x00,0x00};
    const auto color=reinterpret_cast<const unsigned char*>(GetProcAddress(host.module(),fog_color_getter));
    const auto set=reinterpret_cast<const unsigned char*>(GetProcAddress(host.module(),
        "?FogOverrideWithVolumeFog@C3D_LIGHTING@@QEAAXVC3DVECTOR3@@MMVC3DVECTOR4@@MM@Z"));
    return color && set && std::memcmp(color,flag_and_color,sizeof(flag_and_color))==0 &&
           std::memcmp(set+0x100,store_power,sizeof(store_power))==0;
}
}

updater::Json capture_light(const EngineHost& host, void* lighting, bool is_weather,
                            const PreviewFogParameters& rendered_fog) {
    auto light=Json::Object();
    const auto scalar=[&](const char* getter) {
        return host.resolve<float(*)(void*)>(getter)(lighting);
    };
    light.set("file",text_value(host,lighting,file_getter));
    light.set("isWeather",Json::Bool(is_weather));
    light.set("sunDiffuse",vector_value<4>(host,lighting,"?GetSunDiffuse@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ"));
    light.set("sunSpecular",vector_value<4>(host,lighting,"?GetSunSpecular@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ"));
    light.set("sunAmbient",vector_value<4>(host,lighting,"?GetSunAmbient@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ"));
    light.set("sunDirection",vector_value<3>(host,lighting,"?GetSunDirection@C3D_LIGHTING@@QEAA?AVC3DVECTOR3@@XZ"));
    light.set("fogColor",vector_value<4>(host,lighting,fog_color_getter));

    const auto bytes=static_cast<const unsigned char*>(lighting);
    std::optional<bool> volume_override;
    if (known_volume_fog_layout(host)) volume_override=bytes[0x6c]!=0;
    float density=scalar("?GetFogDensity@C3D_LIGHTING@@QEAAMXZ");
    float power=scalar("?GetFogPow@C3D_LIGHTING@@QEAAMXZ");
    if (volume_override.value_or(false)) {
        std::memcpy(&power,bytes+0x84,sizeof(power));
    } else if (rendered_fog.enabled) {
        // The regular frame restores these native scalars immediately after composition.
        density=rendered_fog.density;
        power=rendered_fog.power;
    }
    const bool known_density=!rendered_fog.enabled || volume_override.has_value();
    light.set("fogDensity",known_density ? number(density) : Json::Null());
    light.set("fogPow",volume_override.has_value() ? number(power) : Json::Null());
    light.set("fogOverride",volume_override.has_value() ? Json::Bool(*volume_override) : Json::Null());
    light.set("previewFogOverride",Json::Bool(rendered_fog.enabled));
    light.set("particleFactor",vector_value<4>(host,lighting,"?GetParticleFactor@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ"));
    light.set("particleFireFactor",number(scalar("?GetParticleFireFactor@C3D_LIGHTING@@QEAAMXZ")));
    light.set("cloudsFactor",vector_value<4>(host,lighting,"?GetCloudsFactor@C3D_LIGHTING@@QEAA?AVC3DVECTOR4@@XZ"));
    light.set("fxEffect",text_value(host,lighting,"?GetFXEffect@C3D_LIGHTING@@QEAAPEADXZ"));
    light.set("fxEffectDistance",number(scalar("?GetFXEffectDistance@C3D_LIGHTING@@QEAAMXZ")));
    light.set("fxEffectMovementFactor",number(scalar("?GetFXEffectMovementFactor@C3D_LIGHTING@@QEAAMXZ")));
    light.set("sfx",text_value(host,lighting,"?GetSFX@C3D_LIGHTING@@QEAAPEADXZ"));
    return light;
}

updater::Json capture_weather_fade(const EngineHost& host) {
    auto middlepoint=host.middlepoint();
    using BoundLight=void*(*)(void*);
    auto target=host.resolve<BoundLight>("?RenderingGetLighting2@C3D_MIDDLEPOINT@@QEAAPEAVC3D_LIGHTING@@XZ")(middlepoint);
    if (!target) return Json::Null();
    auto fade=Json::Object();
    const auto factor=host.resolve<float(*)(void*)>("?RenderingGetLighting2TransitionFactor@C3D_MIDDLEPOINT@@QEAAMXZ")(middlepoint);
    fade.set("file",text_value(host,target,file_getter));
    fade.set("factor",number(factor));
    return fade;
}
}
