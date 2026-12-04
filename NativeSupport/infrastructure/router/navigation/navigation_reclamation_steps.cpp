#include "router/navigation/navigation_reclamation.h"
#include "router/navigation/traffic_navigation.h"
#include "router/navigation/traffic_navigation_compaction.h"
#include "router/navigation/traffic_navigation_sections.h"

namespace wo_infrastructure::traffic::detail {
using namespace builder::segment_ownership;

bool DrainRetiredLane(ManagedLane& lane,ReclamationBudget& budget) noexcept {
    return DrainRetiredVector(lane.supports,budget)&&
        DrainRetiredVector(lane.crossing,budget)&&
        DrainRetiredVector(lane.allowedLongitudinal,budget)&&
        DrainRetiredVector(lane.allowedCrossing,budget)&&
        DrainRetiredVector(lane.centerline,budget)&&
        DrainRetiredVector(lane.registryAllowedLongitudinal,budget)&&
        DrainRetiredVector(lane.registryAllowedCrossing,budget)&&
        DrainRetiredVector(lane.authoredSupports,budget)&&
        DrainRetiredVector(lane.authoredCrossing,budget)&&
        ReleaseRetiredOwner(lane.endpointA,budget)&&ReleaseRetiredOwner(lane.endpointB,budget);
}

bool DrainRetiredJunction(ManagedJunction& junction,ReclamationBudget& budget) noexcept {
    const auto port=[](ManagedJunctionPort& p,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(p.supports,b)&&DrainRetiredVector(p.allowedLongitudinal,b)&&
            DrainRetiredVector(p.crossing,b)&&DrainRetiredVector(p.allowedCrossing,b);
    };
    const auto divider=[](ManagedJunctionDivider& d,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(d.crossing,b)&&DrainRetiredVector(d.allowedCrossing,b);
    };
    const auto approach=[&](ManagedJunctionApproach& a,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(a.ports,b,port)&&DrainRetiredVector(a.dividers,b,divider);
    };
    const auto movement=[](ManagedJunctionMovement& m,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(m.supportedCategories,b)&&DrainRetiredVector(m.allowedCategories,b)&&
            DrainRetiredVector(m.centerline,b);
    };
    const auto phase=[](SignalPhase& p,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(p.greenGroups,b);
    };
    return DrainRetiredVector(junction.approaches,budget,approach)&&
        DrainRetiredVector(junction.bindings,budget)&&
        DrainRetiredVector(junction.movements,budget,movement)&&
        DrainRetiredVector(junction.terminalPorts,budget)&&
        DrainRetiredVector(junction.controls.incoming,budget)&&
        DrainRetiredVector(junction.controls.phases,budget,phase);
}

bool ReclaimNavigationObject(ManagedLane& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredLane(value,budget);
}
bool ReclaimNavigationObject(ManagedJunction& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredJunction(value,budget);
}
bool ReclaimNavigationObject(ManagedGraphJunction& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredVector(value.portNodeIndices,budget)&&DrainRetiredVector(value.movementIds,budget)&&
        DrainRetiredVector(value.movementEdgeIndices,budget)&&
        DrainRetiredVector(value.conflictZones,budget,[](auto& zone,auto& nested) noexcept {
            return DrainRetiredVector(zone.conflictingEdgeIndices,nested);
        });
}
bool ReclaimNavigationObject(LaneProjectionIndex& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredVector(value.stations,budget)&&DrainRetiredVector(value.bounds,budget);
}
bool ReclaimNavigationObject(NavigationSection& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredVector(value.graphNodeSlots,budget)&&DrainRetiredVector(value.nodeSlots,budget)&&
        DrainRetiredVector(value.arcSlots,budget)&&DrainRetiredVector(value.edgeSlots,budget)&&
        DrainRetiredVector(value.entranceSlots,budget)&&DrainRetiredVector(value.lanes,budget)&&
        DrainRetiredVector(value.junctions,budget)&&DrainRetiredVector(value.dependencies,budget)&&
        ReleaseRetiredOwner(value.shortcuts,budget);
}
bool ReclaimNavigationObject(NavigationSectionDirectory& value,ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredMap(value.bySegment,budget)&&DrainRetiredMap(value.graphJunctionSlots,budget)&&
        DrainRetiredVector(value.changedSegments,budget)&&ReleaseRetiredOwner(value.buildState,budget);
}

bool ReclaimNavigationObject(Navigation& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredVector(value.arcs,budget))return false;break;
        case 1: if(!DrainRetiredMap(value.lanes,budget,DrainRetiredLane))return false;break;
        case 2: if(!DrainRetiredMap(value.junctions,budget,DrainRetiredJunction))return false;break;
        case 3: if(!DrainRetiredMap(value.arcsByLane,budget,[](auto& v,auto& b) noexcept {return DrainRetiredVector(v,b);}))return false;break;
        case 4: if(!DrainRetiredMap(value.nodesByLane,budget,[](auto& v,auto& b) noexcept {return DrainRetiredVector(v,b);}))return false;break;
        case 5: if(!DrainRetiredMap(value.laneGeometry,budget,[](auto& v,auto& b) noexcept {
                    return DrainRetiredVector(v.stations,b)&&DrainRetiredVector(v.bounds,b);
                }))return false;break;
        case 6: if(!DrainRetiredVector(value.outgoing,budget,[](auto& v,auto& b) noexcept {return DrainRetiredVector(v,b);}))return false;break;
        case 7: if(!DrainRetiredVector(value.nodes,budget))return false;break;
        case 8: if(!DrainRetiredVector(value.outgoingOffsets,budget))return false;break;
        case 9: if(!DrainRetiredVector(value.outgoingArcs,budget))return false;break;
        case 10: if(!ReleaseRetiredOwner(value.shortcuts,budget))return false;break;
        case 11: if(!ReleaseRetiredOwner(value.spatial,budget))return false;break;
        case 12: if(!ReleaseRetiredOwner(value.entrances,budget))return false;break;
        case 13: if(!ReleaseRetiredOwner(value.source,budget))return false;break;
        case 14: if(!DrainRetiredVector(value.outgoingByNode,budget))return false;break;
        case 15: if(!DrainRetiredVector(value.nodeReferences,budget))return false;break;
        case 16: if(!DrainRetiredVector(value.arcReferences,budget))return false;break;
        case 17: if(!ReleaseRetiredOwner(value.sections,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(ManagedTrafficGraph& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    const auto junction=[](ManagedGraphJunction& j,ReclamationBudget& b) noexcept {
        return DrainRetiredVector(j.portNodeIndices,b)&&DrainRetiredVector(j.movementIds,b)&&
            DrainRetiredVector(j.movementEdgeIndices,b)&&
            DrainRetiredVector(j.conflictZones,b,[](auto& zone,auto& nested) noexcept {
                return DrainRetiredVector(zone.conflictingEdgeIndices,nested);
            });
    };
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredVector(value.edges,budget))return false;break;
        case 1: if(!DrainRetiredVector(value.junctions,budget,junction))return false;break;
        case 2: if(!DrainRetiredVector(value.nodes,budget))return false;break;
        case 3: if(!DrainRetiredVector(value.buildingEntrances,budget))return false;break;
        case 4: if(!DrainRetiredVector(value.outgoingOffsets,budget))return false;break;
        case 5: if(!DrainRetiredVector(value.outgoingEdges,budget))return false;break;
        case 6: if(!DrainRetiredVector(value.incomingOffsets,budget))return false;break;
        case 7: if(!DrainRetiredVector(value.incomingEdges,budget))return false;break;
        case 8: if(!DrainRetiredVector(value.outgoingByNode,budget))return false;break;
        case 9: if(!DrainRetiredVector(value.incomingByNode,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(NavigationShortcutIndex& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredVector(value.chains,budget,[](auto& chain,auto& b) noexcept {
                    return DrainRetiredVector(chain.arcs,b)&&DrainRetiredVector(chain.distance,b);
                }))return false;break;
        case 1: if(!DrainRetiredVector(value.arcs,budget))return false;break;
        case 2: if(!DrainRetiredVector(value.nodeOffsets,budget))return false;break;
        case 3: if(!DrainRetiredVector(value.nodeLocations,budget))return false;break;
        case 4: if(!DrainRetiredVector(value.arcIds,budget))return false;break;
        case 5: if(!DrainRetiredVector(value.nodeIds,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(NavigationArcSpatialIndex& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredMap(value.cells,budget,[](auto& v,auto& b) noexcept {return DrainRetiredVector(v,b);}))return false;break;
        case 1: if(!DrainRetiredVector(value.overflow,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(NavigationEntranceIndex& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    const auto entries=[](auto& v,auto& b) noexcept {return DrainRetiredVector(v,b);};
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredMap(value.pedestrian,budget,entries))return false;break;
        case 1: if(!DrainRetiredMap(value.roadInputs,budget,entries))return false;break;
        case 2: if(!DrainRetiredMap(value.roadOutputs,budget,entries))return false;break;
        case 3: if(!DrainRetiredMap(value.waypoints,budget,entries))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}
} // namespace wo_infrastructure::traffic::detail
