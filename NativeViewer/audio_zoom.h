#pragma once
#include "terrain_scene.h"
#include <algorithm>
#include <cmath>

namespace native_viewer {
struct AudioZoom {
    double distance_scale{1.};
    double gain{1.};
};

// Equal ratios of optical zoom add equal dB. Fade both the gain and the
// apparent distance change towards the sides, leaving rear sources alone.
inline AudioZoom audio_zoom_for_source(const CameraState& camera,double x,double y,double z) {
    constexpr double normal_fov=CameraState{}.fov;
    if(camera.fov>=normal_fov)return {};
    const double length=std::sqrt(x*x+y*y+z*z);
    if(length<1.e-6)return {};
    const double forward=((x*std::sin(camera.yaw)+z*std::cos(camera.yaw))*std::cos(camera.pitch)
                          +y*std::sin(camera.pitch))/length;
    const double fov=std::max(camera_min_fov_degrees,camera.fov);
    constexpr double radians=camera_fov_radians(1.f);
    const double edge=std::cos(std::max(15.,1.5*fov)*radians);
    if(forward<=edge)return {};
    const double half_angle=.5*fov*radians;
    const double t=std::min(1.,(forward-edge)/(std::cos(half_angle)-edge));
    const double weight=t*t*(3.-2.*t);
    const double magnification=std::min(camera_max_magnification,
        std::tan(.5*normal_fov*radians)/std::tan(half_angle));
    const double boost_db=12.*weight*std::log(magnification)/std::log(camera_max_magnification);
    return {1./(1.+weight*(magnification-1.)),std::pow(10.,boost_db/20.)};
}
}
