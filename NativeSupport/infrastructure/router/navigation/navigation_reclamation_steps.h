#pragma once

#include <memory>
#include <type_traits>
#include <utility>

namespace wo_infrastructure::builder::segment_ownership {
struct ManagedTrafficGraph;
struct ManagedJunction;
struct ManagedJunctionNetwork;
struct ManagedLane;
struct ManagedGraphJunction;
}
namespace wo_infrastructure::traffic {
struct Navigation;
struct NavigationShortcutIndex;
struct NavigationArcSpatialIndex;
struct NavigationEntranceIndex;
struct LaneProjectionIndex;
struct NavigationSection;
struct NavigationSectionDirectory;
struct RoutingInput;
struct RoutingResult;
namespace detail {
struct ReclamationBudget;
struct ReclamationCursor;

// Once allocating an empty Debug container fails, keep draining records but
// leave backing buffers for final destruction. The sticky per-cleanup-thread
// fallback prevents a nested child from retrying the same failed exchange on
// every slice when its parent has not yet advanced to the next stage.
inline thread_local bool reclaimWithoutCapacityExchange{};

// These declarations precede MakeNavigationOwned's template definition. The
// callback receives an object only after its final shared owner has retired it.
bool ReclaimNavigationObject(Navigation&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(builder::segment_ownership::ManagedTrafficGraph&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(NavigationShortcutIndex&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(NavigationArcSpatialIndex&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(NavigationEntranceIndex&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(RoutingInput&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(RoutingResult&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(builder::segment_ownership::ManagedJunctionNetwork&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(builder::segment_ownership::ManagedLane&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(builder::segment_ownership::ManagedJunction&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(builder::segment_ownership::ManagedGraphJunction&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(LaneProjectionIndex&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(NavigationSection&,ReclamationCursor&,ReclamationBudget&) noexcept;
bool ReclaimNavigationObject(NavigationSectionDirectory&,ReclamationCursor&,ReclamationBudget&) noexcept;

// The budget is a template parameter so this header also works with only its
// forward declaration visible. No helper mutates a shared child through an alias.
template<class T,class Budget>
bool ReleaseRetiredOwner(std::shared_ptr<T>& owner,Budget& budget) noexcept {
    if(!owner)return true;
    if(!budget.Take())return false;
    owner.reset();return true;
}

template<class Vector,class Budget>
bool ReleaseRetiredVectorStorage(Vector& values,Budget& budget) noexcept {
    if(!values.capacity())return true;
    if(reclaimWithoutCapacityExchange){values.clear();return true;}
    if(!budget.Take())return false;
    // Empty Debug containers can allocate an iterator proxy. On failure leave
    // this residual buffer for normal final destruction, never stall shutdown.
    try {Vector empty;empty.swap(values);}catch(...) {
        reclaimWithoutCapacityExchange=true;values.clear();
    }
    return true;
}

template<class Vector,class Budget,class Prepare>
bool DrainRetiredVector(Vector& values,Budget& budget,Prepare prepare) noexcept {
    if constexpr(requires {values.RetireOnePage();}) {
        // Never obtain a writable reference to shared payload while retiring
        // its directory. The last page owner schedules its own bounded cleanup.
        while(!values.empty()) {
            if(!budget.Take())return false;
            values.RetireOnePage();
        }
        return ReleaseRetiredVectorStorage(values,budget);
    }
    while(!values.empty()) {
        if(!prepare(values.back(),budget)||!budget.Take())return false;
        values.pop_back();
    }
    return ReleaseRetiredVectorStorage(values,budget);
}

template<class Vector,class Budget>
bool DrainRetiredVector(Vector& values,Budget& budget) noexcept {
    if constexpr(requires {values.RetireOnePage();}) {
        return DrainRetiredVector(values,budget,[](auto&,auto&) noexcept {return true;});
    } else if constexpr(std::is_trivially_destructible_v<typename Vector::value_type>) {
        // Scalar buffers have one allocation, not one destruction per element.
        return ReleaseRetiredVectorStorage(values,budget);
    } else {
        return DrainRetiredVector(values,budget,[](auto&,auto&) noexcept {return true;});
    }
}

template<class Map,class Budget,class Prepare>
bool DrainRetiredMap(Map& values,Budget& budget,Prepare prepare) noexcept {
    if constexpr(requires {values.RetireOneRecord();}) {
        while(!values.empty()) {
            if(!budget.Take())return false;
            values.RetireOneRecord();
        }
        return true;
    }
    while(!values.empty()) {
        const auto first=values.begin();
        if(!prepare(first->second,budget)||!budget.Take())return false;
        values.erase(first);
    }
    // Erasing nodes leaves the bucket array allocated. Release it as a separate
    // budgeted operation; the caller advances its stage immediately on success.
    if(reclaimWithoutCapacityExchange)return true;
    if(!budget.Take())return false;
    try {Map empty;empty.swap(values);}catch(...) {reclaimWithoutCapacityExchange=true;}
    return true;
}

template<class Map,class Budget>
bool DrainRetiredMap(Map& values,Budget& budget) noexcept {
    return DrainRetiredMap(values,budget,[](auto&,auto&) noexcept {return true;});
}

// Shared with routing-input cleanup. Nested ordinary vectors are drained before
// their containing lane/junction is erased, bounding unusually large records.
bool DrainRetiredLane(builder::segment_ownership::ManagedLane&,ReclamationBudget&) noexcept;
bool DrainRetiredJunction(builder::segment_ownership::ManagedJunction&,ReclamationBudget&) noexcept;
} // namespace detail
} // namespace wo_infrastructure::traffic
