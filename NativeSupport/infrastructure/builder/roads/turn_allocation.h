#pragma once

// Managed road builder: turn-lane allocation on plain values (JUNCTION_ROUND.md C1.6, J1 = B).
//
// The port of AssignRoadTurnLanes (managed_junction.cpp:459-617) for the derivation: it narrows the `allowed` list
// of the Side and Intersection movements so that each arriving lane of a block takes the turns its position implies.
// Pure C++20: no Windows, native, registry or logging code. The caller (junction_derivation.cpp) builds the ports and
// rows from the derived junction; nothing here is stored.

#include "builder/roads/network_model.h"

#include <cstdint>
#include <span>
#include <string_view>
#include <vector>

namespace wo_infrastructure::builder::road_builder::turn_allocation {

// traffic::MakeTrafficCategoryId (FNV-1a over the upper-cased UTF-16 name), so a derived category list and the
// registry's agree.
[[nodiscard]] CategoryId NamedCategory(std::wstring_view name) noexcept;

enum class Way : std::uint8_t { Straight, Left, Right };   // Left < Right, as ManagedEndpointMovement (map key order)
struct Port final {                    // every port of one approach, any order
    std::uint32_t laneIndex{};         // definition lane index
    float lateral{};                   // TurnLateral(arm, port, true): larger = further to the driver's left
    bool roadVehicles{};               // Capability::Road in CapsOf(categories)
    bool arriving{};                   // CanArrive(travel)
};
struct Row final {                     // one movement leaving this approach with a Straight/Left/Right label
    std::uint32_t fromLane{};
    Way way{};
    std::uint64_t target{};            // destination approach id; (way, target) is the old Target key (:468)
    bool targetDeparting{};            // CanDepart of the destination port (:500)
    bool roadVehicles{};               // the movement's final bits include Road (:494)
    bool trolley{};                    // ... include Trolley (:541-549)
    bool exempt{};                     // boundEndpointContinuation || hostRoadThrough (:512-533)
    const std::vector<CategoryId>* supported{};
    std::vector<CategoryId>* allowed{};   // narrowed in place: categories erased, the row stays
};
// Exactly managed_junction.cpp:478-616 for one approach. Ports and rows of other approaches are not passed.
void Allocate(std::span<const Port> ports, std::span<Row> rows);

}  // namespace wo_infrastructure::builder::road_builder::turn_allocation
