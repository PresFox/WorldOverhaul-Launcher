#include "router/navigation/traffic_navigation_sections.h"
#include "router/navigation/navigation_reclamation.h"
#include <set>

namespace wo_infrastructure::traffic {
NavigationReference Navigation::NodeReference(std::uint32_t index) const noexcept {
    return nodeReferences.Live(index) ? nodeReferences[index] : NavigationReference{};
}
NavigationReference Navigation::ArcReference(std::uint32_t index) const noexcept {
    return arcReferences.Live(index) ? arcReferences[index] : NavigationReference{};
}
namespace {
std::uint32_t Resolve(const Navigation& n,const NavigationReference& ref,bool arc) noexcept {
    if(!ref || !n.sections || n.sections->generation!=ref.generation)return NoGraphIndex;
    const auto found=n.sections->bySegment.find(ref.section);
    if(found==n.sections->bySegment.end() || found->second->version!=ref.version)return NoGraphIndex;
    const auto& slots=arc?found->second->arcSlots:found->second->nodeSlots;
    if(ref.local>=slots.size())return NoGraphIndex;
    const auto index=slots[ref.local];
    return (arc?n.OwnsArc(index):n.OwnsNode(index))?index:NoGraphIndex;
}
template<class T> void ShareSlots(const SectionedVector<T>& source,
    SectionedVector<T>& target,std::span<const std::uint32_t> slots) {
    for(const auto index:slots) {
        if(!source.Live(index))continue;
        if(target.size()<=index)target.ResizeSparse(std::min(source.size(),
            (std::size_t(index)/SectionedVector<T>::page_size+1)*SectionedVector<T>::page_size));
        const auto page=index/SectionedVector<T>::page_size;
        if(target.GetPage(page)!=source.GetPage(page))target.SetPage(page,source.GetPage(page));
    }
}
}
std::uint32_t Navigation::ResolvesNode(const NavigationReference& ref) const noexcept {return Resolve(*this,ref,false);}
std::uint32_t Navigation::ResolvesArc(const NavigationReference& ref) const noexcept {return Resolve(*this,ref,true);}

std::shared_ptr<const Navigation> LeaseNavigation(std::shared_ptr<const Navigation> source,
    std::span<const WorldSegmentId> required) {
    if(!source || !source->sections)return source;
    std::set<WorldSegmentId> ids(required.begin(),required.end());
    // One boundary layer supplies target ports and adjacent weaving lanes. Do
    // not recursively retain unrelated roads through their outgoing links.
    for(const auto id:required) {
        const auto at=source->sections->bySegment.find(id);
        if(at!=source->sections->bySegment.end())ids.insert(at->second->dependencies.begin(),at->second->dependencies.end());
    }
    auto n=MakeNavigationOwned<Navigation>();
    auto graph=MakeNavigationOwned<ManagedTrafficGraph>();
    auto directory=MakeNavigationOwned<NavigationSectionDirectory>();
    // A short route near the end of the global slot space must not allocate a
    // world-sized directory of empty page owners for every vehicle.
    n->nodes.EnableSparseDirectory();n->arcs.EnableSparseDirectory();
    n->nodeReferences.EnableSparseDirectory();n->arcReferences.EnableSparseDirectory();
    n->outgoingByNode.EnableSparseDirectory();
    graph->nodes.EnableSparseDirectory();graph->edges.EnableSparseDirectory();
    graph->buildingEntrances.EnableSparseDirectory();graph->junctions.EnableSparseDirectory();
    graph->outgoingByNode.EnableSparseDirectory();graph->incomingByNode.EnableSparseDirectory();
    directory->generation=source->sections->generation;
    directory->revision=source->sections->revision;
    directory->baseRevision=source->sections->baseRevision;
    graph->revision=source->source->revision;
    graph->registryGeneration=source->source->registryGeneration;
    graph->junctionRevision=source->source->junctionRevision;
    graph->sectioned=true;
    for(const auto id:ids) {
        const auto at=source->sections->bySegment.find(id);
        if(at==source->sections->bySegment.end())continue;
        const auto& section=*at->second;
        directory->bySegment.emplace(id,at->second);
        ShareSlots(source->nodes,n->nodes,section.nodeSlots);
        ShareSlots(source->arcs,n->arcs,section.arcSlots);
        ShareSlots(source->nodeReferences,n->nodeReferences,section.nodeSlots);
        ShareSlots(source->arcReferences,n->arcReferences,section.arcSlots);
        ShareSlots(source->outgoingByNode,n->outgoingByNode,section.nodeSlots);
        ShareSlots(source->source->nodes,graph->nodes,section.graphNodeSlots);
        ShareSlots(source->source->edges,graph->edges,section.edgeSlots);
        ShareSlots(source->source->buildingEntrances,graph->buildingEntrances,section.entranceSlots);
        ShareSlots(source->source->outgoingByNode,graph->outgoingByNode,section.graphNodeSlots);
        ShareSlots(source->source->incomingByNode,graph->incomingByNode,section.graphNodeSlots);
        for(const auto lane:section.lanes) {
            n->lanes.ShareRecordFrom(source->lanes,lane);
            n->laneGeometry.ShareRecordFrom(source->laneGeometry,lane);
            n->arcsByLane.ShareRecordFrom(source->arcsByLane,lane);
            n->nodesByLane.ShareRecordFrom(source->nodesByLane,lane);
        }
        for(const auto junction:section.junctions) {
            n->junctions.ShareRecordFrom(source->junctions,junction);
            const auto j=source->sections->graphJunctionSlots.find(junction);
            if(j!=source->sections->graphJunctionSlots.end()) {
                directory->graphJunctionSlots.emplace(*j);
                const std::array<std::uint32_t,1> slot{j->second};
                ShareSlots(source->source->junctions,graph->junctions,slot);
            }
        }
    }
    n->source=std::move(graph);n->sections=std::move(directory);n->indexed=true;
    // Motion uses only its leased corridor. Search/resume uses the current
    // complete view; do not copy global spatial/entrance indices into a lease.
    return n;
}
}
