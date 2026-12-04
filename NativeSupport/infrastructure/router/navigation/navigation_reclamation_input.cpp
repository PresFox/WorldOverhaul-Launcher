#include "router/navigation/navigation_reclamation.h"
#include "router/navigation/navigation_worker.h"

namespace wo_infrastructure::traffic::detail {
bool ReclaimNavigationObject(RoutingInput& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!DrainRetiredVector(value.segments,budget))return false;break;
        case 1: if(!DrainRetiredVector(value.buildingEntrances,budget))return false;break;
        case 2: if(!ReleaseRetiredOwner(value.junctions,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(RoutingResult& value,ReclamationCursor& cursor,ReclamationBudget& budget) noexcept {
    for(;;) {
        switch(cursor.stage) {
        case 0: if(!ReleaseRetiredOwner(value.navigation,budget))return false;break;
        case 1: if(!ReleaseRetiredOwner(value.graph,budget))return false;break;
        case 2: if(!ReleaseRetiredOwner(value.input,budget))return false;break;
        default:return true;
        }
        ++cursor.stage;
    }
}

bool ReclaimNavigationObject(builder::segment_ownership::ManagedJunctionNetwork& value,
    ReclamationCursor&,ReclamationBudget& budget) noexcept {
    return DrainRetiredVector(value.junctions,budget,DrainRetiredJunction);
}
}
