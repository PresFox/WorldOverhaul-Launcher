#include "vehicle_motion_path.h"
#include <array>
#include <iostream>
#include <numbers>
#include <string>

using namespace native_viewer;

namespace {
void require(bool condition,const char* message) {
    if(!condition)throw std::runtime_error(message);
}

void near(double actual,double expected,const char* message) {
    if(!std::isfinite(actual) || std::abs(actual-expected)>1e-5)
        throw std::runtime_error(std::string(message)+" (expected "+std::to_string(expected)+
            ", got "+std::to_string(actual)+")");
}

void near(SceneVector actual,SceneVector expected,const char* message) {
    near(actual.x,expected.x,message);
    near(actual.y,expected.y,message);
    near(actual.z,expected.z,message);
}

void rejects(auto operation,const char* message) {
    try { operation(); }
    catch(const std::invalid_argument&) { return; }
    throw std::runtime_error(message);
}

void check_polyline() {
    const std::array points{SceneVector{0,10,0},SceneVector{0,10,30},
        SceneVector{0,10,30},SceneVector{40,40,30}};
    VehicleMotionSettings settings{.speed_kmh=36,.front_allowance=8,.rear_allowance=12};
    VehicleMotionPath path(points,settings);
    near(path.length(),80,"3D arc length includes rise and skips duplicate points");
    near(path.duration(),6,"endpoint allowances reduce the available run");
    const auto start=path.sample(0);
    near(start.distance,12,"rear allowance sets lead origin");
    near(start.position,{0,10,12},"lead starts inside the path");
    near(start.speed_kmh,36,"instant constant speed");
    near(path.sample(0,12).position,points.front(),"last origin fits at the start");

    PreviewClock clock;
    clock.configure(10,28);
    const auto lead=path.sample(clock.sample());
    near(lead.distance,40,"frame clock samples by elapsed seconds");
    near(lead.position,{8,16,30},"lead follows the sloped leg by arc length");
    near(lead.velocity,{8,6,0},"world velocity follows the slope");
    near(lead.rotation,{-float(std::atan2(3.,4.)),float(std::numbers::pi/2),0},"native Y-up pitch and yaw");
    const auto wagon=path.sample(2.8,12);
    near(wagon.distance,28,"wagon follows at its own arc offset");
    near(wagon.position,{0,10,28},"wagon still occupies the first leg");
    near(wagon.velocity,{0,0,10},"wagon uses the local world tangent");
    near(path.sample(1.8).velocity,{8,6,0},"exact vertex selects the outgoing leg");

    const auto finish=path.sample(100);
    near(finish.distance,72,"front allowance caps the lead origin");
    near(finish.position,{33.6f,35.2f,30},"terminal position");
    near(finish.velocity,{},"terminal velocity is zero");
    require(finish.phase==VehicleMotionPhase::Stopped,"clamped motion stops");
    require(path.sample(-1).phase==VehicleMotionPhase::Stopped,"motion has not started before time zero");

    settings.reverse=true;
    VehicleMotionPath reverse(points,settings);
    const auto back=reverse.sample(2);
    near(back.distance,32,"reverse distances are measured from the other endpoint");
    near(back.position,{14.4f,20.8f,30},"reversed traversal descends the slope");
    near(back.velocity,{-8,-6,0},"reversed world velocity");
    near(back.rotation,{float(std::atan2(3.,4.)),-float(std::numbers::pi/2),0},"reverse pitch and yaw");
    near(reverse.sample(0,12).position,points.back(),"the rear fits at reverse start");
    near(reverse.sample(100).position,{0,10,8},"front allowance works at the reverse end");
    near(path.point_at(lead.distance),lead.position,"bogie probe uses pose arc distance");
    near(reverse.point_at(back.distance),back.position,"reverse bogie probe uses active traversal");
    near(reverse.point_at(-1),points.back(),"reverse probe clamps at the start");
    near(path.point_at(100),points.back(),"probe clamps at the physical endpoint");
}

void check_timing() {
    const std::array points{SceneVector{},SceneVector{0,0,100}};
    VehicleMotionSettings settings{.speed_kmh=36,.acceleration_mps2=2,.braking_mps2=5};
    VehicleMotionPath path(points,settings);
    near(path.duration(),13.5,"acceleration, cruise and braking duration");
    const auto start=path.sample(0);
    require(start.phase==VehicleMotionPhase::Accelerating,"start from rest");
    near(start.speed_kmh,0,"start speed");
    const auto acceleration=path.sample(3);
    near(acceleration.distance,9,"distance under acceleration");
    near(acceleration.speed_kmh,21.6,"acceleration increases speed");
    const auto cruise=path.sample(7);
    require(cruise.phase==VehicleMotionPhase::Cruising,"cruise at speed cap");
    near(cruise.distance,45,"distance during cruise");
    near(cruise.speed_kmh,36,"cruise speed");
    const auto braking=path.sample(12.5);
    require(braking.phase==VehicleMotionPhase::Braking,"braking at end");
    near(braking.distance,97.5,"distance during braking");
    near(braking.speed_kmh,18,"speed during braking");
    near(path.sample(path.duration()).speed_kmh,0,"braking reaches rest");

    settings.repeat=true;
    VehicleMotionPath repeating(points,settings);
    near(repeating.sample(repeating.duration()).distance,0,"repeat restarts at the cycle boundary");
    near(repeating.sample(2*repeating.duration()+3).distance,acceleration.distance,"repeat preserves trip timing");
    near(repeating.sample(2*repeating.duration()+3).speed_kmh,acceleration.speed_kmh,"repeat preserves speed");

    const std::array short_points{SceneVector{},SceneVector{0,0,12}};
    VehicleMotionPath short_run(short_points,{.speed_kmh=36,.acceleration_mps2=2,.braking_mps2=1});
    near(short_run.duration(),6,"short route chooses a triangular speed profile");
    near(short_run.sample(2).distance,4,"short route transitions continuously into braking");
    near(short_run.sample(2).speed_kmh,14.4,"short route peaks below the speed cap");
    near(short_run.sample(3).distance,7.5,"short route deceleration");
    near(short_run.sample(6).distance,12,"short route arrives at the end");

    VehicleMotionPath brake_only(points,{.speed_kmh=36,.braking_mps2=5});
    near(brake_only.duration(),11,"zero acceleration permits an immediate start");
    near(brake_only.sample(0).speed_kmh,36,"instant speed with braking enabled");
    VehicleMotionPath accelerate_only(points,{.speed_kmh=36,.acceleration_mps2=2});
    near(accelerate_only.duration(),12.5,"zero braking permits an immediate stop");
    near(accelerate_only.sample(accelerate_only.duration()).speed_kmh,0,"instant stop at the clamped end");
}

void check_invalid_inputs() {
    const std::array points{SceneVector{},SceneVector{0,0,10}};
    const std::array duplicates{SceneVector{},SceneVector{}};
    const auto infinity=std::numeric_limits<float>::infinity();
    const std::array nonfinite{SceneVector{},SceneVector{0,infinity,10}};
    const VehicleMotionSettings moving{.speed_kmh=36};
    rejects([&] { VehicleMotionPath path({},moving); },"reject empty route");
    rejects([&] { VehicleMotionPath path(duplicates,moving); },"reject zero-length route");
    rejects([&] { VehicleMotionPath path(nonfinite,moving); },"reject nonfinite coordinate");
    rejects([&] { VehicleMotionPath path(points,{.speed_kmh=-1}); },"reject negative speed");
    rejects([&] { VehicleMotionPath path(points,{.speed_kmh=36,.front_allowance=3,.rear_allowance=8}); },
        "reject a consist that cannot fit");
    VehicleMotionPath stationary(points,{.front_allowance=2,.rear_allowance=8,.repeat=true});
    near(stationary.sample(100).distance,8,"zero-speed consist can fill the route");
    near(stationary.sample(100).speed_kmh,0,"zero-speed repeat holds position");
    rejects([&] { stationary.sample(infinity); },"reject nonfinite time");
    rejects([&] { stationary.sample(1,9); },"reject offset beyond the reserved rear distance");
}
}

int main() {
    try {
        check_polyline();
        check_timing();
        check_invalid_inputs();
        std::cout<<"Vehicle motion path checks passed\n";
        return 0;
    }catch(const std::exception& error) {
        std::cerr<<error.what()<<'\n';
        return 1;
    }
}
