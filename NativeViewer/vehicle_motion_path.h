#pragma once

#include "terrain_scene.h"
#include <algorithm>
#include <cmath>
#include <limits>
#include <stdexcept>

namespace native_viewer {

enum class VehicleMotionPhase { Accelerating, Cruising, Braking, Stopped };

struct VehicleMotionSettings {
    double speed_kmh{}, acceleration_mps2{}, braking_mps2{};
    double front_allowance{}, rear_allowance{};
    bool reverse{}, repeat{};
};

struct VehicleMotionPose {
    SceneVector position{}, rotation{}, velocity{};
    // Arc distance from the active traversal start to this member's origin.
    double distance{}, speed_kmh{};
    VehicleMotionPhase phase{VehicleMotionPhase::Stopped};
};

class VehicleMotionPath {
public:
    VehicleMotionPath(std::span<const SceneVector> points, const VehicleMotionSettings& settings)
        : settings_(settings) {
        const auto nonnegative=[](double value) { return std::isfinite(value) && value>=0; };
        if(!nonnegative(settings_.speed_kmh) || !nonnegative(settings_.acceleration_mps2) ||
           !nonnegative(settings_.braking_mps2) || !nonnegative(settings_.front_allowance) ||
           !nonnegative(settings_.rear_allowance) || settings_.speed_kmh/3.6>std::numeric_limits<float>::max())
            throw std::invalid_argument("Invalid vehicle motion settings");

        for(const auto point : points) {
            if(!std::isfinite(point.x) || !std::isfinite(point.y) || !std::isfinite(point.z))
                throw std::invalid_argument("Vehicle motion points must be finite");
        }
        if(points.size()<2)throw std::invalid_argument("Vehicle motion requires two distinct points");

        const auto traversal_point=[&](std::size_t index) {
            return points[settings_.reverse ? points.size()-1-index : index];
        };
        segments_.reserve(points.size()-1);
        for(std::size_t i=1;i<points.size();++i) {
            const auto start=traversal_point(i-1), end=traversal_point(i);
            const double x=double(end.x)-start.x, y=double(end.y)-start.y, z=double(end.z)-start.z;
            const double segment_length=std::hypot(x,y,z);
            if(segment_length==0)continue;
            const double next=length_+segment_length;
            if(next<=length_)throw std::invalid_argument("Vehicle motion segment is too short for the path scale");
            const double horizontal=std::hypot(x,z);
            const auto yaw=horizontal>0 ? static_cast<float>(std::atan2(x,z)) : 0.f;
            segments_.push_back({start,end,
                {float(x/segment_length),float(y/segment_length),float(z/segment_length)},
                {-float(std::atan2(y,horizontal)),yaw,0},
                length_,next});
            length_=next;
        }
        if(segments_.empty())throw std::invalid_argument("Vehicle motion requires two distinct points");

        travel_=length_-settings_.front_allowance-settings_.rear_allowance;
        if(travel_<0 || (travel_==0 && settings_.speed_kmh>0))
            throw std::invalid_argument("Vehicle motion path is too short for its front and rear allowances");
        if(settings_.speed_kmh>0)build_timing();
    }

    double length() const noexcept { return length_; }
    double duration() const noexcept { return duration_; }

    // Clamp independently of the vehicle allowances for wheel and bogie probes.
    SceneVector point_at(double distance) const {
        if(!std::isfinite(distance))throw std::invalid_argument("Vehicle motion distance must be finite");
        distance=std::clamp(distance,0.,length_);
        return position_at(segment_at(distance),distance);
    }

    VehicleMotionPose sample(const PreviewTime& time, double behind=0) const {
        return sample(time.seconds(),behind);
    }

    // rear_allowance includes the last member's offset and its own rear extent.
    VehicleMotionPose sample(double seconds, double behind=0) const {
        if(!std::isfinite(seconds) || !std::isfinite(behind) || behind<0 || behind>settings_.rear_allowance)
            throw std::invalid_argument("Invalid vehicle motion time or member offset");
        const auto timing=sample_timing(seconds);
        return pose_at(settings_.rear_allowance-behind+timing.distance,timing.speed,timing.phase);
    }

    VehicleMotionPose pose_at(double distance,double speed,VehicleMotionPhase phase) const {
        distance=std::clamp(distance,0.,length_);
        const auto& segment=segment_at(distance);
        return {
            position_at(segment,distance),
            segment.rotation,
            {float(speed*segment.forward.x),float(speed*segment.forward.y),
             float(speed*segment.forward.z)},
            distance,speed*3.6,phase
        };
    }

    struct Segment {
        SceneVector start,end,forward,rotation;
        double start_distance,end_distance;
    };

    std::span<const Segment> segments() const noexcept { return segments_; }
private:
    struct Timing {
        double distance{}, speed{};
        VehicleMotionPhase phase{VehicleMotionPhase::Stopped};
    };

    const Segment& segment_at(double distance) const {
        const auto segment=std::upper_bound(segments_.begin(),segments_.end(),distance,
            [](double s,const Segment& candidate) { return s<candidate.end_distance; });
        return segment==segments_.end() ? segments_.back() : *segment;
    }

    static SceneVector position_at(const Segment& segment,double distance) {
        const double t=(distance-segment.start_distance)/(segment.end_distance-segment.start_distance);
        const auto interpolate=[&](float start,float end) {
            return static_cast<float>(std::lerp(double(start),double(end),t));
        };
        return {interpolate(segment.start.x,segment.end.x),interpolate(segment.start.y,segment.end.y),
            interpolate(segment.start.z,segment.end.z)};
    }

    void build_timing() {
        const double acceleration=settings_.acceleration_mps2;
        const double braking=settings_.braking_mps2;
        peak_speed_=settings_.speed_kmh/3.6;
        const auto ramp_time=[](double speed,double rate) { return rate>0 ? speed/rate : 0.; };
        double acceleration_time=ramp_time(peak_speed_,acceleration);
        double braking_time=ramp_time(peak_speed_,braking);
        const double ramp_distance=(peak_speed_*0.5)*(acceleration_time+braking_time);
        double cruise_distance=0;
        if(ramp_distance>travel_) {
            // Both ramps cover the available distance if the speed cap is unreachable.
            const double smaller=std::min(acceleration,braking), larger=std::max(acceleration,braking);
            const double combined=smaller>0 ? smaller/(1+smaller/larger) : larger;
            peak_speed_=std::sqrt(2*travel_)*std::sqrt(combined);
            acceleration_time=ramp_time(peak_speed_,acceleration);
            braking_time=ramp_time(peak_speed_,braking);
        }else{
            cruise_distance=travel_-ramp_distance;
        }
        acceleration_time_=acceleration_time;
        braking_time_=braking_time;
        braking_start_=acceleration_time_+cruise_distance/peak_speed_;
        duration_=braking_start_+braking_time_;
        if(!std::isfinite(duration_) || duration_<=0)
            throw std::invalid_argument("Vehicle motion duration is outside the supported range");
    }

    Timing sample_timing(double seconds) const {
        if(seconds<0 || duration_==0)return {};
        if(settings_.repeat)seconds=std::fmod(seconds,duration_);
        if(seconds>=duration_)return {travel_};

        if(seconds<acceleration_time_) {
            const double speed=std::min(peak_speed_,settings_.acceleration_mps2*seconds);
            return {std::clamp(speed*0.5*seconds,0.,travel_),speed,VehicleMotionPhase::Accelerating};
        }
        if(seconds<braking_start_) {
            const double distance=peak_speed_*(seconds-0.5*acceleration_time_);
            return {std::clamp(distance,0.,travel_),peak_speed_,VehicleMotionPhase::Cruising};
        }
        const double remaining=std::min(braking_time_,duration_-seconds);
        const double speed=std::min(peak_speed_,settings_.braking_mps2*remaining);
        const double distance=travel_-speed*0.5*remaining;
        return {std::clamp(distance,0.,travel_),speed,VehicleMotionPhase::Braking};
    }

    VehicleMotionSettings settings_;
    std::vector<Segment> segments_;
    double length_{}, travel_{}, peak_speed_{};
    double acceleration_time_{}, braking_time_{}, braking_start_{}, duration_{};
};

}
