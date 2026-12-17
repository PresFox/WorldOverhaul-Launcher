#include "traffic_flow.h"
#include "vehicle_motion_path.h"

#include <cmath>
#include <initializer_list>
#include <iostream>
#include <limits>
#include <stdexcept>

using namespace native_viewer;

namespace {
void require(bool condition, const char* message) {
    if (!condition) throw std::runtime_error(message);
}

void near(double actual, double expected, const char* message) {
    if (std::abs(actual - expected) <= 1e-4) return;
    throw std::runtime_error(std::string(message) + ": expected " + std::to_string(expected) +
                             ", got " + std::to_string(actual));
}

void rejects(const auto& operation, const char* message) {
    try { operation(); }
    catch (const std::invalid_argument&) { return; }
    throw std::runtime_error(message);
}

auto path(std::initializer_list<SceneVector> points) {
    return std::make_shared<VehicleMotionPath>(std::span<const SceneVector>(points.begin(), points.size()),
                                               VehicleMotionSettings{});
}

void stopped_queue() {
    const auto lane = path({{0,0,0},{0,0,250}});
    const auto other_definition = path({{0,0,0},{0,0,70},{0,0,130},{0,0,250}});
    TrafficFlow flow({{"truck",lane,2,2,15,3,4,0,false}, {"parked",other_definition,2,2,0,0,0,100,false}});
    near(flow.sample(0,0).distance, 2, "Traffic origin starts after the rear extent");
    near(flow.sample(1,0).distance, 102, "Traffic origin includes an additional offset");
    near(flow.sample(0,6).speed, 15, "Truck reaches its requested speed on the approach");
    const auto approaching = flow.sample(0,8);
    require(approaching.speed > 0 && approaching.speed < 15 && approaching.waiting_for == "parked",
            "Truck brakes before the queue reaches its nose");
    const auto stopped = flow.sample(0,30);
    near(stopped.distance, 96.5, "Truck stops behind the parked vehicle's rear with clearance");
    near(stopped.speed, 0, "Truck comes to rest");
    require(stopped.waiting_for == "parked", "Stopped truck identifies its blocker");
    require(flow.duration(0)>8 && flow.duration(0)<30 && flow.duration(1)==0,
            "Traffic duration includes braking and ends when the queue stops");
    near(flow.sample(0,flow.duration(0)).distance,stopped.distance,"Reported duration reaches final pose");
    near(flow.sample(0,8).distance, approaching.distance, "Backward seek samples the same position");
    near(flow.sample(0,8).speed, approaching.speed, "Backward seek samples the same speed");
}

void train_consists() {
    const auto track = path({{0,0,0},{0,0,110},{30,0,180},{30,0,260}});
    TrafficFlow flow({{"following",track,3,21,25,1.5,2.1,0,true}, {"leading",track,4,33,13,1.2,1.7,55,true}});
    for (double t = 0; t <= 50; t += 0.025) {
        const auto follower = flow.sample(0,t), leader = flow.sample(1,t);
        require(follower.distance + 3 <= leader.distance - 33 - 3.9999,
                "Following locomotive stays behind the whole leading consist");
    }
    near(flow.sample(1,100).distance + 4, track->length(), "Lead train nose stops at the shortened route endpoint");
    near(flow.sample(0,100).distance + 3, track->length() - 4 - 33 - 4, "Second train stops behind the last wagon");
    require(flow.sample(0,100).waiting_for == "leading", "Queue names the lead train");
}

void independent_lanes() {
    const auto road = path({{0,0,0},{0,0,150}});
    const auto parallel = path({{3.5f,0,150},{3.5f,0,0}});
    const auto bridge = path({{-80,6,75},{80,6,75}});
    TrafficFlow flow({{"north",road,3,3,10,2,3,0,false}, {"south",parallel,3,3,10,2,3,0,false},
                      {"bridge",bridge,3,3,10,2,3,0,false}});
    for (std::size_t index = 0; index < 3; ++index) {
        require(flow.sample(index,8).waiting_for.empty(), "Opposite lanes and an overpass stay independent");
        near(flow.sample(index,40).distance, index == 2 ? 157 : 147, "Independent vehicle reaches its endpoint");
    }
}

void independent_levels() {
    const auto ground_road = path({{0,0,-40},{0,0,40}});
    for (const auto& raised : {path({{0,8,-40},{0,8,40}}),path({{-40,8,0},{40,8,0}})}) {
        TrafficFlow flow({{"road",ground_road,2,2,10,2,3,0,false},
                          {"rail",raised,3,4,12,1.5,2,0,true}});
        for (double t = 0; t <= 20; t += 0.05)
            require(flow.sample(0,t).waiting_for.empty() && flow.sample(1,t).waiting_for.empty(),
                    "Vehicles on separated levels must not reserve or block each other");
        near(flow.sample(0,20).distance,78,"Road vehicle reaches its endpoint");
        near(flow.sample(1,20).distance,77,"Raised train reaches its endpoint");
    }

    // At-grade road/rail crossings still use the existing junction reservation.
    const auto ground_rail = path({{-40,0,0},{40,0,0}});
    TrafficFlow at_grade({{"road",ground_road,2,2,10,2,3,0,false},
                          {"rail",ground_rail,3,4,12,1.5,2,0,true}});
    bool yielded = false;
    for (double t = 0; t <= 20; t += 0.05)
        yielded |= !at_grade.sample(0,t).waiting_for.empty() || !at_grade.sample(1,t).waiting_for.empty();
    require(yielded, "At-grade road/rail crossings must continue to reserve the shared crossing");
}

void junction_order() {
    const auto north = path({{0,0,-40},{0,0,40}});
    const auto east = path({{-40,0,0},{40,0,0}});
    TrafficFlow flow({{"alpha",north,2,2,10,2,3,0,false}, {"bravo",east,2,2,10,2,3,0,false}});
    bool yielded = false;
    for (double t = 0; t <= 30; t += 0.025) {
        const auto first = flow.sample(0,t), second = flow.sample(1,t);
        require(std::abs(first.distance - 40) > 2 || std::abs(second.distance - 40) > 2,
                "Crossing path occupancy stays exclusive");
        yielded |= second.waiting_for == "alpha";
    }
    require(yielded, "Equal approaches use a stable priority and report yielding");
    near(flow.sample(0,30).distance, 78, "Priority vehicle reaches the end");
    near(flow.sample(1,30).distance, 78, "Yielding vehicle resumes after the crossing clears");
}

void merge_and_opposed_paths() {
    const auto diagonal = path({{-20,0,-20},{0,0,0},{0,0,110}});
    const auto straight = path({{0,0,-30},{0,0,25},{0,0,110}});
    const double join = std::hypot(20.,20.);
    TrafficFlow merged({{"diagonal",diagonal,2,2,10,2,3,0,false}, {"straight",straight,2,2,10,2,3,0,false}});
    for (double t = 0; t <= 30; t += 0.025) {
        const double a = merged.sample(0,t).distance - join;
        const double b = merged.sample(1,t).distance - 30;
        if (a > -2 && b > -2) require(std::abs(a-b) >= 3.9999, "Merging vehicles leave room on the shared lane");
    }
    near(merged.sample(0,30).distance, diagonal->length() - 2, "First merging vehicle traverses the common lane");
    require(merged.sample(1,30).waiting_for == "diagonal", "Second vehicle continues onto the shared lane and queues");

    const auto opposing = path({{0,0,110},{0,0,0}});
    const auto forward = path({{0,0,0},{0,0,110}});
    TrafficFlow head_on({{"forward",forward,3,4,30,4,4,0,true}, {"opposed",opposing,3,4,30,4,4,0,true}});
    for (double t = 0; t <= 30; t += 0.025)
        require(head_on.sample(0,t).distance + head_on.sample(1,t).distance + 6 <= 106.0001,
                "Two opposing trains brake before their noses meet on one track");
    require(head_on.sample(0,30).waiting_for == "opposed" && head_on.sample(1,30).waiting_for == "forward",
            "Two opposing trains remain stopped on the occupied track");
}

void input_and_horizon() {
    const auto road = path({{0,0,0},{0,0,10000}});
    const TrafficLaneUser truck{"truck",road,2,2,6,3,4,0,false};
    rejects([&] { TrafficFlow flow({truck,{"overlap",road,2,2,5,3,4,1,false}}); }, "Reject initial overlap");
    rejects([&] { TrafficFlow flow({truck,{"truck",road,2,2,5,3,4,5,false}}); }, "Reject duplicate IDs");
    rejects([&] { TrafficFlow flow({{"outside",road,2,2,5,3,4,10000,false}}); }, "Reject an offset outside the path");
    rejects([&] { TrafficFlow flow(std::vector<TrafficLaneUser>(25,truck)); }, "Reject more than 24 users");
    TrafficFlow flow({truck});
    near(flow.sample(0,300).distance, 1796, "A five minute sample keeps moving without wrapping");
    near(flow.sample(0,300).speed, 6, "A five minute sample carries running speed");
    near(flow.sample(0,-1).distance, 2, "Times before the start return the initial origin");
    near(flow.sample(0,1200).distance, flow.sample(0,600).distance, "Samples beyond the horizon hold the last origin");
    near(flow.sample(0,1200).speed, 0, "Samples beyond the horizon report zero speed");
    rejects([&] { flow.sample(1,0); }, "Reject invalid vehicle index");
    rejects([&] { flow.sample(0,std::numeric_limits<double>::quiet_NaN()); }, "Reject nonfinite time");
}
}

int main() {
    try {
        stopped_queue();
        train_consists();
        independent_lanes();
        independent_levels();
        junction_order();
        merge_and_opposed_paths();
        input_and_horizon();
    } catch (const std::exception& error) {
        std::cerr << error.what() << '\n';
        return 1;
    }
}
