#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <vector>

namespace native_viewer {
// Conservative ground footprints, shared by every seasonal look of one person.
// Tree canopies are intentionally excluded; the surround/trunk occupies ground.
struct RoadUserFootprint { float min_x{},max_x{},min_z{},max_z{}; };
inline bool road_user_overlaps(const RoadUserFootprint& a,const RoadUserFootprint& b,float clearance=.15f) noexcept {
    return a.min_x<b.max_x+clearance&&a.max_x+clearance>b.min_x&&
        a.min_z<b.max_z+clearance&&a.max_z+clearance>b.min_z;
}
inline RoadUserFootprint road_user_box(float x,float z,float half_x,float half_z) noexcept {
    return {x-half_x,x+half_x,z-half_z,z+half_z};
}
inline bool road_user_space_clear(const RoadUserFootprint& candidate,const std::vector<RoadUserFootprint>& occupied) noexcept {
    return std::none_of(occupied.begin(),occupied.end(),[&](const auto& obstacle){return road_user_overlaps(candidate,obstacle);});
}
inline std::uint64_t road_user_seed(std::size_t lane,std::size_t slot) noexcept {
    // Fixed across processes, seasons and viewing eras; no std::hash salt.
    std::uint64_t value=0x9e3779b97f4a7c15ull*(lane+1)+slot;
    value=(value^(value>>30))*0xbf58476d1ce4e5b9ull;
    value=(value^(value>>27))*0x94d049bb133111ebull;
    return value^(value>>31);
}
inline float road_user_jitter(std::uint64_t seed) noexcept {
    return static_cast<float>(seed%10001)/5000.f-1.f;
}
}
