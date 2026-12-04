#include "builder/junctions/managed_junction_priority.h"
#include "router/traffic/traffic_control_validation.h"
#include "builder/core/registry.h"

#include <algorithm>
#include <limits>
#include <map>
#include <set>

namespace wo_infrastructure::builder::junction_priority {
using namespace segment_ownership;
namespace {
bool Vehicle(ManagedLaneCapability capabilities) noexcept {
    return HasCapability(capabilities,ManagedLaneCapability::RoadVehicles) ||
        HasCapability(capabilities,ManagedLaneCapability::Tram) ||
        HasCapability(capabilities,ManagedLaneCapability::Trolley);
}
bool EditableRule(traffic::PriorityRule rule) noexcept {
    return rule==traffic::PriorityRule::Uncontrolled || rule==traffic::PriorityRule::Priority ||
        rule==traffic::PriorityRule::Yield;
}
const ManagedJunctionPort* Port(const ManagedJunction& junction,const ManagedJunctionPortRef& ref) noexcept {
    for (const auto& a:junction.approaches) if (a.id==ref.approachId)
        for (const auto& p:a.ports) if (p.definitionLaneIndex==ref.definitionLaneIndex) return &p;
    return nullptr;
}
bool Permitted(const ManagedJunction& junction,const ManagedJunctionMovement& movement) noexcept {
    if (!Vehicle(movement.capabilities) || movement.supportedCategories.empty() ||
        movement.allowedCategories.empty() || movement.from.approachId==movement.to.approachId) return false;
    if (!HasAllTrafficCategories(movement.supportedCategories) &&
        !HasAllTrafficCategories(movement.allowedCategories) &&
        std::none_of(movement.supportedCategories.begin(),movement.supportedCategories.end(),[&](auto category) {
            return std::find(movement.allowedCategories.begin(),movement.allowedCategories.end(),category)!=movement.allowedCategories.end();
        })) return false;
    const auto* from=Port(junction,movement.from);
    const auto* to=Port(junction,movement.to);
    return from && to && Vehicle(from->capabilities) && Vehicle(to->capabilities) &&
        (from->travel==ManagedEndpointTravel::None || HasTravel(from->travel,ManagedEndpointTravel::Enter)) &&
        (to->travel==ManagedEndpointTravel::None || HasTravel(to->travel,ManagedEndpointTravel::Exit));
}
bool Incoming(const ManagedJunction& junction,ManagedJunctionApproachId approach,std::uint32_t lane) noexcept {
    return std::any_of(junction.movements.begin(),junction.movements.end(),[&](const auto& m) {
        return m.from.approachId==approach && m.from.definitionLaneIndex==lane && Permitted(junction,m);
    });
}
const ManagedJunction* Find(const ManagedJunctionNetwork& network,ManagedJunctionId id) noexcept {
    const ManagedJunction* found{};
    for (const auto& junction:network.junctions) if (junction.id==id) {
        if (found) return nullptr;
        found=&junction;
    }
    return found;
}
traffic::PriorityRule Rule(const traffic::JunctionControls& controls,
    ManagedJunctionApproachId approach,std::uint32_t lane) noexcept {
    auto result=traffic::PriorityRule::Uncontrolled;
    for (const auto& control:controls.incoming) if (control.approach==approach) {
        if (control.laneIndex==lane) return control.priority;
        if (control.laneIndex==NoLaneIndex) result=control.priority;
    }
    return result;
}
}

bool IsPriorityEditableJunction(const ManagedJunction& junction) noexcept {
    if (!junction.id || IsManagedRoadConnection(junction)) return false;
    // A stored lane merge/split is a taper, not a junction: no dot, no editor.
    if (segment_ownership::IsManagedLaneMergeJunction(junction)) return false;
    // A lane merge/split branch is not an approach to order.
    const auto approaches=std::count_if(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a) {
        return a.segmentId && !segment_ownership::IsManagedParallelBranch(junction,a) &&
            std::any_of(a.ports.begin(),a.ports.end(),[](const auto& p) {return Vehicle(p.capabilities);});
    });
    if (approaches<3) return false;
    // Priority and signals order traffic arriving from different approaches.
    // With every permitted movement leaving one approach (a roundabout exit
    // onto a one-way road, a one-way split) there is nothing to set up, so the
    // junction gets no dot (user report 2026-10-07).
    std::vector<decltype(junction.movements.front().from.approachId)> sources;
    for (const auto& movement : junction.movements)
        if (Permitted(junction,movement) &&
            std::find(sources.begin(),sources.end(),movement.from.approachId)==sources.end())
            sources.push_back(movement.from.approachId);
    return sources.size()>=2;
}

bool BuildNativeHubAliases(const ManagedJunctionNetwork& network,
    std::span<const ManagedSegmentSnapshot> sources,
    std::span<const ManagedEndpointSnapshot> endpoints,
    std::vector<NativeHubAlias>& output) noexcept try {
    if(!network.registryGeneration)return false;
    std::map<WorldSegmentId,const ManagedSegmentSnapshot*> segments;
    for(const auto& source:sources) {
        const auto [it,inserted]=segments.emplace(source.id,&source);
        if(!inserted)it->second=nullptr;
    }
    std::map<WorldEndpointId,const ManagedEndpointSnapshot*> hubs;
    for(const auto& endpoint:endpoints) {
        const auto [it,inserted]=hubs.emplace(endpoint.id,&endpoint);
        if(!inserted)it->second=nullptr;
    }
    std::map<WorldEndpointId,ManagedJunctionId> aliases;
    const auto claim=[&](WorldEndpointId endpoint,ManagedJunctionId junction) {
        const auto [it,inserted]=aliases.emplace(endpoint,junction);
        if(!inserted&&it->second!=junction)it->second=0;
    };
    for(const auto& junction:network.junctions) {
        if(junction.runtimeUnavailable||junction.registryGeneration!=network.registryGeneration||
            !IsPriorityEditableJunction(junction))continue;
        if(junction.compatibilityEndpointId) {
            claim(junction.compatibilityEndpointId,junction.id);
            continue;
        }
        std::map<WorldEndpointId,std::vector<const ManagedJunctionApproach*>> groups;
        for(const auto& approach:junction.approaches) {
            if((approach.kind!=ManagedJunctionApproachKind::SegmentEnd&&
                approach.kind!=ManagedJunctionApproachKind::ReceivingRoadEnd)||
                (approach.segmentSide!=ManagedEndpointSide::A&&approach.segmentSide!=ManagedEndpointSide::B))continue;
            const auto found=segments.find(approach.segmentId);
            if(found==segments.end()||!found->second||!found->second->content||
                found->second->content->registryGeneration!=network.registryGeneration||
                found->second->content->definitionIdentity.manager!=0||approach.definitionIdentity.manager!=0)continue;
            const auto& source=*found->second;
            const auto endpoint=approach.segmentSide==ManagedEndpointSide::A?source.endpointAId:source.endpointBId;
            if(endpoint)groups[endpoint].push_back(&approach);
        }
        for(const auto& [id,approaches]:groups) {
            const auto found=hubs.find(id);
            if(approaches.size()<2||found==hubs.end()||!found->second||!found->second->native||
                !found->second->content||found->second->content->registryGeneration!=network.registryGeneration)continue;
            const auto& endpoint=*found->second;
            if(endpoint.content->attachments.size()!=approaches.size())continue;
            const bool exact=std::all_of(endpoint.content->attachments.begin(),endpoint.content->attachments.end(),
                [&](const auto& attachment) {
                    if(!attachment.segmentId||
                        (attachment.domain!=ManagedInfrastructureDomain::Roads&&
                         attachment.domain!=ManagedInfrastructureDomain::RoadBridges))return false;
                    if(std::count_if(endpoint.content->attachments.begin(),endpoint.content->attachments.end(),[&](const auto& other){
                        return other.segmentId==attachment.segmentId&&other.side==attachment.side;
                    })!=1)return false;
                    if(std::count_if(approaches.begin(),approaches.end(),[&](const auto* approach){
                        return approach->segmentId==attachment.segmentId&&approach->segmentSide==attachment.side;
                    })!=1)return false;
                    const auto& source=*segments.at(attachment.segmentId);
                    const auto native=attachment.side==ManagedEndpointSide::A?source.endpointANative:source.endpointBNative;
                    return native==endpoint.native;
                });
            if(exact)claim(id,junction.id);
        }
    }
    std::vector<NativeHubAlias> result;result.reserve(aliases.size());
    for(const auto& [endpoint,junction]:aliases)if(endpoint&&junction)result.push_back({endpoint,junction});
    output=std::move(result);return true;
}catch(...) {return false;}

bool BuildPriorityEditDraft(const ManagedJunctionNetwork& network,
    const ManagedJunctionId junctionId,PriorityEditDraft& output) noexcept {
    try {
        const auto* junction=Find(network,junctionId);
        if (!junction || !IsPriorityEditableJunction(*junction) ||
            junction->registryGeneration!=network.registryGeneration ||
            !ValidateManagedJunction(*junction) || !traffic::ValidControls(*junction)) return false;
        PriorityEditDraft next;
        next.junctionId=junctionId;next.networkRevision=network.revision;
        next.junctionRevision=junction->revision;next.controlsRevision=junction->controls.revision;
        next.registryGeneration=network.registryGeneration;
        for (const auto& a:junction->approaches) {
            PriorityChoice row;row.approachId=a.id;
            bool found{};
            for (const auto& port:a.ports) {
                if (!Incoming(*junction,a.id,port.definitionLaneIndex)) continue;
                const auto rule=Rule(junction->controls,a.id,port.definitionLaneIndex);
                if (!EditableRule(rule) || (found && row.priority!=rule)) row.mixed=true;
                if (!found) row.priority=rule;
                found=true;
            }
            if (!found) continue;
            if (row.mixed) row.priority=traffic::PriorityRule::Uncontrolled;
            next.choices.push_back(row);
        }
        std::sort(next.choices.begin(),next.choices.end(),[](const auto& a,const auto& b) {return a.approachId<b.approachId;});
        output=std::move(next);
        return true;
    } catch (...) { return false; }
}

bool PreparePriorityEdit(const ManagedJunctionNetwork& network,
    const PriorityEditDraft& draft,const std::span<const PriorityChoice> edits,
    traffic::JunctionControls& output,const bool resetAll) noexcept {
    try {
        const auto* junction=Find(network,draft.junctionId);
        if (!junction || draft.networkRevision!=network.revision ||
            draft.registryGeneration!=network.registryGeneration || draft.junctionRevision!=junction->revision ||
            draft.controlsRevision!=junction->controls.revision || (resetAll && !edits.empty()) ||
            junction->controls.revision==std::numeric_limits<std::uint64_t>::max()) return false;
        PriorityEditDraft current;
        if (!BuildPriorityEditDraft(network,draft.junctionId,current) || current.choices.size()!=draft.choices.size()) return false;
        std::set<ManagedJunctionApproachId> seen;
        for (const auto& choice:draft.choices) {
            if (!seen.insert(choice.approachId).second ||
                std::none_of(current.choices.begin(),current.choices.end(),[&](const auto& row) {
                    return row.approachId==choice.approachId;
                })) return false;
        }
        seen.clear();
        for (const auto& choice:edits) {
            if (!EditableRule(choice.priority) || choice.mixed || !seen.insert(choice.approachId).second ||
                std::none_of(current.choices.begin(),current.choices.end(),[&](const auto& row) {
                    return row.approachId==choice.approachId;
                })) return false;
        }
        auto next=junction->controls;
        const auto setApproach=[&](ManagedJunctionApproachId id,traffic::PriorityRule rule) {
            bool defaultPresent{};
            for (auto& control:next.incoming) if (control.approach==id) {
                control.priority=rule;
                defaultPresent|=control.laneIndex==NoLaneIndex;
            }
            if (!defaultPresent) next.incoming.push_back({id,NoLaneIndex,rule,0});
        };
        if (resetAll) {
            for (auto& control:next.incoming) control.priority=traffic::PriorityRule::Uncontrolled;
            for (const auto& choice:current.choices) setApproach(choice.approachId,traffic::PriorityRule::Uncontrolled);
        } else for (const auto& choice:edits) setApproach(choice.approachId,choice.priority);
        next.signalsEnabled=false;
        ++next.revision;
        auto validated=*junction;validated.controls=next;
        if (!traffic::ValidControls(validated)) return false;
        output=std::move(next);
        return true;
    } catch (...) { return false; }
}

bool PrepareAutomaticSignals(const ManagedJunctionNetwork& network,
    const PriorityEditDraft& draft, traffic::JunctionControls& output) noexcept {
    try {
        // Reuse the editor's complete stale-snapshot validation. Preparation is
        // private until the runtime publishes controls, graph and visuals together.
        traffic::JunctionControls next;
        if (!PreparePriorityEdit(network,draft,{},next)) return false;
        const auto* junction=Find(network,draft.junctionId);
        PriorityEditDraft current;
        if (!junction || !BuildPriorityEditDraft(network,draft.junctionId,current) ||
            current.choices.empty() || current.choices.size()>1024) return false;
        next.phases.clear();
        for (auto& control:next.incoming) control.signalGroup=0;
        std::uint32_t group=0;
        for (const auto& choice:current.choices) {
            ++group;
            bool defaultPresent=false;
            for (auto& control:next.incoming) if (control.approach==choice.approachId) {
                // Replace lane overrides too: a zero or old group must not let
                // a lane bypass the red light on its approach.
                control.signalGroup=group;
                defaultPresent|=control.laneIndex==NoLaneIndex;
            }
            if (!defaultPresent) next.incoming.push_back(
                {choice.approachId,NoLaneIndex,choice.priority,group});
            next.phases.push_back({{group},20,3,2});
        }
        next.signalsEnabled=true;
        auto validated=*junction;validated.controls=next;
        if (!traffic::ValidControls(validated)) return false;
        output=std::move(next);
        return true;
    } catch (...) { return false; }
}

bool ApplyRoundaboutDefaults(ManagedJunctionNetwork& next,
    std::span<const ManagedJunctionPolicySegment> segments) noexcept try {
    const auto flagged=[&](WorldSegmentId id) {
        const auto s=std::find_if(segments.begin(),segments.end(),[&](const auto& v){return v.id==id;});
        return s!=segments.end() && s->content && s->content->isRoundabout;
    };
    for(auto& junction:next.junctions) {
        if(!IsPriorityEditableJunction(junction) || junction.controls.signalsEnabled)continue;
        if(std::none_of(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a){return flagged(a.segmentId);}) ||
           std::none_of(junction.approaches.begin(),junction.approaches.end(),[&](const auto& a){return !flagged(a.segmentId);}))continue;
        PriorityEditDraft draft;
        if(!BuildPriorityEditDraft(next,junction.id,draft))return false;
        std::vector<PriorityChoice> edits;
        for(const auto& row:draft.choices) {
            // A stored control row (Uncontrolled included) is authoritative; every other editable approach (a new
            // arm too) gets the default. The caller stores the result as decisions (managed_network_runtime
            // InitializeJunctionControls), so the next derivation finds a row for each arm.
            if(std::any_of(junction.controls.incoming.begin(),junction.controls.incoming.end(),
                [&](const auto& control){return control.approach==row.approachId;}))continue;
            const auto a=std::find_if(junction.approaches.begin(),junction.approaches.end(),[&](const auto& v){return v.id==row.approachId;});
            if(a==junction.approaches.end())return false;
            edits.push_back({row.approachId,flagged(a->segmentId)?traffic::PriorityRule::Priority:traffic::PriorityRule::Yield,false});
        }
        if(edits.empty())continue;
        traffic::JunctionControls controls;
        if(!PreparePriorityEdit(next,draft,edits,controls))return false;
        junction.controls=std::move(controls);
    }
    return true;
} catch(...) {return false;}

} // namespace wo_infrastructure::builder::junction_priority
