#pragma once
#include "builder/junctions/managed_junction.h"
#include <algorithm>
#include <cmath>
#include <set>

namespace wo_infrastructure::traffic {
inline bool ValidControls(const builder::segment_ownership::ManagedJunction& junction) {
    const auto& controls=junction.controls;
    if(controls.incoming.size()>65536||controls.phases.size()>1024||
        (controls.signalsEnabled&&controls.phases.empty()))return false;
    std::set<std::pair<std::uint64_t,std::uint32_t>> seen;
    std::set<std::uint32_t> groups;
    for(const auto& c:controls.incoming) {
        if(static_cast<unsigned>(c.priority)>static_cast<unsigned>(PriorityRule::Stop)||
            !seen.emplace(c.approach,c.laneIndex).second)return false;
        auto a=std::find_if(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a){return a.id==c.approach;});
        if(a==junction.approaches.end()||(c.laneIndex!=UINT32_MAX&&
            std::none_of(a->ports.begin(),a->ports.end(),[&](const auto& p){return p.definitionLaneIndex==c.laneIndex;})))return false;
        if(c.signalGroup)groups.insert(c.signalGroup);
    }
    for(const auto& p:controls.phases) {
        if(!std::isfinite(p.greenSeconds)||!std::isfinite(p.amberSeconds)||!std::isfinite(p.clearanceSeconds)||
            p.greenSeconds<=0||p.amberSeconds<0||p.clearanceSeconds<=0||p.greenGroups.size()>65536)return false;
        std::set<std::uint32_t> phase;
        for(auto group:p.greenGroups)if(!groups.contains(group)||!phase.insert(group).second)return false;
    }
    return true;
}
}
