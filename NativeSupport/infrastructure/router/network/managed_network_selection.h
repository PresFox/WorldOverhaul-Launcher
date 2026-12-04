#pragma once
#include "builder/junctions/managed_junction.h"
#include <set>
#include <unordered_map>

namespace wo_infrastructure::builder::segment_ownership {
// Shared for one immutable publication/retry batch. Local render work copies
// only its selected geometry and cut neighbours, preserving source order.
// laneMergeChains (chain index only): lane merges and their through nodes
// whose contact may reach a selected road across through nodes (bridge_B
// section 0), minus the junctions already in cuts. Render cut emission only.
struct ManagedNetworkSelection {
    std::vector<ManagedJunctionPolicySegment> segments;
    ManagedJunctionNetwork geometry, cuts, laneMergeChains;
};
struct ManagedNetworkSelectionIndex {
    std::vector<ManagedJunctionPolicySegment> segments;
    const ManagedJunctionNetwork& network;
    std::unordered_map<WorldSegmentId,std::size_t> roads;
    std::unordered_map<ManagedJunctionId,std::size_t> junctions;
    std::unordered_map<WorldSegmentId,std::vector<std::size_t>> incident;
    // Step road -> the lane merge and the through nodes on its path (topology
    // walk, CollectManagedLaneMergeChains). Empty without withLaneMergeChains.
    std::unordered_map<WorldSegmentId,std::vector<std::size_t>> chainIncident;

    template<class Sources>
    ManagedNetworkSelectionIndex(const Sources& source,
        const ManagedJunctionNetwork& junctionNetwork,bool withLaneMergeChains=false) : network(junctionNetwork) {
        roads.reserve(source.size());junctions.reserve(network.junctions.size());
        segments.reserve(source.size());
        for(std::size_t i=0;i<source.size();++i) {
            roads.emplace(source[i].id,i);segments.push_back({source[i].id,source[i].content});
        }
        for(std::size_t i=0;i<network.junctions.size();++i) {
            const auto& j=network.junctions[i];junctions.emplace(j.id,i);
            for(const auto& a:j.approaches)incident[a.segmentId].push_back(i);
        }
        if(!withLaneMergeChains)return;
        // Topology mode: a superset of the geometric walk, so a just-placed
        // merge (no measured contact yet) still selects its chain roads.
        std::vector<ManagedLaneMergeChainStep> steps;
        for(std::size_t i=0;i<network.junctions.size();++i) {
            if(!CollectManagedLaneMergeChains(network,network.junctions[i],false,steps,&incident))continue;
            for(const auto& step:steps) {
                auto& list=chainIncident[step.segmentId];
                list.push_back(i);
                for(const auto id:step.path)if(const auto node=junctions.find(id);node!=junctions.end())
                    list.push_back(node->second);
            }
        }
    }

    // Construct the index after expanding source dependencies. Policy views
    // retain its owned content, never pointers into the caller's source vector.
    std::vector<ManagedJunctionPolicySegment> PolicySegmentsFor(
        const ManagedJunction& junction) const {
        std::vector<ManagedJunctionPolicySegment> result;
        result.reserve(junction.approaches.size());
        std::set<WorldSegmentId> seen;
        for(const auto& approach:junction.approaches)
            if(seen.insert(approach.segmentId).second)
                if(const auto road=roads.find(approach.segmentId);road!=roads.end())
                    result.push_back(segments[road->second]);
        return result;
    }

    ManagedNetworkSelection Select(const std::vector<ManagedJunctionId>* selected,
        const std::vector<WorldSegmentId>* selectedRoads) const {
        ManagedNetworkSelection result;
        result.geometry.revision=result.cuts.revision=network.revision;
        result.geometry.registryGeneration=result.cuts.registryGeneration=network.registryGeneration;
        std::set<std::size_t> geometryIndices,cutIndices,roadIndices,chainIndices;
        const auto addRoad=[&](WorldSegmentId id) {
            if(const auto r=roads.find(id);r!=roads.end())roadIndices.insert(r->second);
        };
        if(selected) {
            for(const auto id:*selected)if(const auto j=junctions.find(id);j!=junctions.end())
                geometryIndices.insert(j->second);
        } else for(std::size_t i=0;i<network.junctions.size();++i)geometryIndices.insert(i);
        for(const auto i:geometryIndices)if(!network.junctions[i].runtimeUnavailable) {
            result.geometry.junctions.push_back(network.junctions[i]);
            for(const auto& a:network.junctions[i].approaches)addRoad(a.segmentId);
        }
        const auto addCuts=[&](WorldSegmentId id) {
            addRoad(id);
            if(const auto found=incident.find(id);found!=incident.end())
                cutIndices.insert(found->second.begin(),found->second.end());
            if(const auto found=chainIncident.find(id);found!=chainIncident.end())
                chainIndices.insert(found->second.begin(),found->second.end());
        };
        if(selectedRoads)for(const auto id:*selectedRoads)addCuts(id);
        else for(const auto& segment:segments)addCuts(segment.id);
        for(const auto i:cutIndices)if(!network.junctions[i].runtimeUnavailable)
            result.cuts.junctions.push_back(network.junctions[i]);
        if(!chainIndices.empty()) {
            result.laneMergeChains.revision=network.revision;
            result.laneMergeChains.registryGeneration=network.registryGeneration;
            for(const auto i:chainIndices)if(!cutIndices.contains(i)&&!network.junctions[i].runtimeUnavailable)
                result.laneMergeChains.junctions.push_back(network.junctions[i]);
        }
        for(const auto i:roadIndices)result.segments.push_back(segments[i]);
        return result;
    }
};
}
