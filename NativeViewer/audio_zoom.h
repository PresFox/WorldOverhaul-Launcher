#pragma once
#include "terrain_scene.h"
#include <algorithm>
#include <cmath>

namespace native_viewer {
// A source on the optical axis sounds as close as it looks through the
// lens. Fade the effect out across the sides so a pan has no hard cut.
inline double audio_distance_scale(const CameraState& camera,double x,double y,double z) {
    constexpr double normal_fov=CameraState{}.fov;
    if(camera.fov>=normal_fov)return 1.;
    const double length=std::sqrt(x*x+y*y+z*z);
    if(length<1.e-6)return 1.;
    const double forward=((x*std::sin(camera.yaw)+z*std::cos(camera.yaw))*std::cos(camera.pitch)
                          +y*std::sin(camera.pitch))/length;
    const double fov=std::max(camera_min_fov_degrees,camera.fov);
    constexpr double radians=camera_fov_radians(1.f);
    const double edge=std::cos(std::max(15.,1.5*fov)*radians);
    if(forward<=edge)return 1.;
    const double half_angle=.5*fov*radians;
    const double t=std::min(1.,(forward-edge)/(std::cos(half_angle)-edge));
    const double weight=t*t*(3.-2.*t);
    const double magnification=std::tan(.5*normal_fov*radians)/std::tan(half_angle);
    return 1./(1.+weight*(magnification-1.));
}
}
