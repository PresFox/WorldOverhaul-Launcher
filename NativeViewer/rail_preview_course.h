#pragma once
#include "scene_curve.h"
#include <algorithm>
#include <cmath>
#include <iterator>
#include <vector>

namespace native_viewer {
// Extra straight track at each end of the paired rail class preview, outside
// the section framed on opening and Reset view.
inline constexpr float rail_class_tail_extension_meters = 100.f;

// One sampled centreline for the rail ribbons, rigid accessories and production
// structure planner. Station is the original along-track distance, not world Z.
struct RailPreviewCourse {
    struct Frame { float station{},x{},z{},yaw{}; };
    std::vector<Frame> samples;
    bool curved{};
    float scene_length{}, scene_curve{};
    RailPreviewCourse(const std::vector<float>& stations,float length,float sweep)
        :curved(sweep!=0),scene_length(length),scene_curve(sweep) {
        samples.reserve(stations.size());
        for(float station:stations)samples.push_back(scene_at(station));
    }
    RailPreviewCourse(const std::vector<float>& stations,float radius):curved(radius>0) {
        samples.reserve(stations.size());
        for(float station:stations) {
            const float angle=curved?station/radius:0.f;
            samples.push_back({station,curved?radius*(1.f-std::cos(angle)):0.f,
                curved?radius*std::sin(angle):station,angle});
        }
    }
    Frame at(float station)const {
        if(scene_curve!=0)return scene_at(station);
        auto next=std::upper_bound(samples.begin(),samples.end(),station,
            [](float value,const Frame& frame){return value<frame.station;});
        if(next==samples.begin())next=std::next(samples.begin());
        if(next==samples.end())next=std::prev(samples.end());
        const auto& a=*std::prev(next);const auto& b=*next;
        const float t=(station-a.station)/(b.station-a.station);
        return {station,std::lerp(a.x,b.x,t),std::lerp(a.z,b.z,t),std::lerp(a.yaw,b.yaw,t)};
    }
private:
    Frame scene_at(float station)const {
        const auto frame=scene_curve_frame(scene_length,scene_curve,station);
        return {station,frame.x,frame.z,frame.yaw};
    }
};
}
