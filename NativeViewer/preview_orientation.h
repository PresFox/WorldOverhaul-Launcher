#pragma once
#include <cmath>
#include <numbers>

namespace native_viewer::orientation {
inline constexpr float radians=std::numbers::pi_v<float>/180.f;
template<class Point> Point rotate_yaw(Point p,float yaw) {
    const float c=std::cos(yaw),s=std::sin(yaw);
    return {c*p.x+s*p.z,p.y,-s*p.x+c*p.z};
}
template<class Point> Point rotate_xyz(Point p,Point degrees) {
    const float cx=std::cos(degrees.x*radians),sx=std::sin(degrees.x*radians);
    const float cy=std::cos(degrees.y*radians),sy=std::sin(degrees.y*radians);
    const float cz=std::cos(degrees.z*radians),sz=std::sin(degrees.z*radians);
    p={p.x,p.y*cx-p.z*sx,p.y*sx+p.z*cx};
    p={p.x*cy+p.z*sy,p.y,-p.x*sy+p.z*cy};
    return {p.x*cz-p.y*sz,p.x*sz+p.y*cz,p.z};
}
// Compose an authored local rotation with the approach yaw without treating
// local roll/pitch as world axes. Extract the viewer's Rz * Ry * Rx order.
template<class Point> Point world_rotation(Point authored,float yaw) {
    const auto x=rotate_yaw(rotate_xyz({1,0,0},authored),yaw);
    const auto y=rotate_yaw(rotate_xyz({0,1,0},authored),yaw);
    const auto z=rotate_yaw(rotate_xyz({0,0,1},authored),yaw);
    const float pitch=std::atan2(-x.z,std::hypot(x.x,x.y));
    if(std::abs(std::cos(pitch))>1e-5f)
        return {std::atan2(y.z,z.z)/radians,pitch/radians,std::atan2(x.y,x.x)/radians};
    return {0,pitch/radians,std::atan2(-y.x,y.y)/radians};
}
}
