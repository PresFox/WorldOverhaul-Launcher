#pragma once
#include <algorithm>
#include <cmath>
#include <initializer_list>
#include <stdexcept>

namespace native_viewer {
// A preview may opt into a shorter native depth-fog envelope. The protected
// rectangle is in world space; length follows Z, width follows X.
struct PreviewFogState {
    bool enabled{false};
    float length{200}, width{20};
    float center_x{}, center_y{10}, center_z{};
};
struct PreviewFogParameters {
    bool enabled{};
    float density{}, power{}, clear_depth{};
};
inline void validate_preview_fog(const PreviewFogState& state) {
    for(float value:{state.length,state.width,state.center_x,state.center_y,state.center_z})
        if(!std::isfinite(value))throw std::invalid_argument("Preview fog bounds must be finite");
    if(state.length<=0||state.length>10000||state.width<=0||state.width>10000||
       std::abs(state.center_x)>1000000||std::abs(state.center_y)>1000000||std::abs(state.center_z)>1000000)
        throw std::invalid_argument("Preview fog requires positive bounds within 10000 metres and a valid scene centre");
}
inline PreviewFogParameters preview_fog_parameters(const PreviewFogState& state,
    float camera_x,float camera_y,float camera_z,float yaw,float pitch) {
    validate_preview_fog(state);
    for(float value:{camera_x,camera_y,camera_z,yaw,pitch})
        if(!std::isfinite(value))throw std::invalid_argument("Preview fog camera must be finite");
    if(!state.enabled)return {};
    // Camera-depth fog cannot draw a boundary on a horizontal plane viewed
    // straight down. Retain native fog there instead of tinting the whole road.
    if(std::abs(pitch)>=1.3962634f)return {}; // 80 degrees
    const float cp=std::cos(pitch),fx=std::sin(yaw)*cp,fy=std::sin(pitch),fz=std::cos(yaw)*cp;
    const float center_depth=(state.center_x-camera_x)*fx+(state.center_y-camera_y)*fy+(state.center_z-camera_z)*fz;
    // Include the surrounding strip and the height of nearby lamp/tree models.
    // Project its furthest corner onto the view axis: a low orbit along the
    // road must leave its far end clear, while a side view can fade much sooner.
    const float extent=std::abs(fx)*(state.width*.5f+20.f)+
        std::abs(fz)*(state.length*.5f+10.f)+std::abs(fy)*20.f;
    const float clear_depth=std::max(25.f,center_depth+extent);
    constexpr float power=6.f;
    // Native shaders use 1-exp(-pow(depth*density,power)). Keep no more than
    // 1.5% fog at the protected boundary, then reach ~97% by 2.5 times its depth.
    const float density=std::pow(-std::log(1.f-.015f),1.f/power)/clear_depth;
    return {true,density,power,clear_depth};
}
}
