#pragma once
#include "builder/network/managed_endpoint_tail.h"
#include <cwctype>
#include <string_view>
#include <algorithm>
#include <vector>

namespace wo_infrastructure::traffic {
// Shared registry/actor identity; FNV-1a over uppercase UTF-16 code units.
inline builder::segment_ownership::TrafficCategoryId MakeTrafficCategoryId(std::wstring_view text) noexcept {
    std::uint32_t hash=2166136261u;
    for(auto character:text) {
        const auto folded=static_cast<std::uint16_t>(std::towupper(character));
        hash^=folded&0xffu;hash*=16777619u;
        hash^=folded>>8u;hash*=16777619u;
    }
    return hash?hash:1u;
}
inline void ExpandRoadCategoryGroups(std::vector<builder::segment_ownership::TrafficCategoryId>& ids) {
    if(std::find(ids.begin(),ids.end(),MakeTrafficCategoryId(L"ROAD_VEHICLES"))!=ids.end())
        for(auto name:{L"BUSES",L"PRIVATE_CARS",L"SERVICE_VEHICLES",L"EMERGENCY_VEHICLES",L"TROLLEYBUSES"})
            ids.push_back(MakeTrafficCategoryId(name));
    std::sort(ids.begin(),ids.end());ids.erase(std::unique(ids.begin(),ids.end()),ids.end());
}
}
