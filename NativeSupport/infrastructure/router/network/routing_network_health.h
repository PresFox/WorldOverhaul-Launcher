#pragma once
#include <cstddef>
#include <cstdint>
namespace wo_infrastructure::traffic {
// Whole-network census of one published revision (P2). Status counts cover
// junctions the published graph was built from; excluded ones count only below.
struct RoutingNetworkHealth {
    std::uint64_t revision{};
    std::size_t roads{}, droppedRoads{};
    std::size_t junctions{}, junctionsOk{}, junctionsDegraded{}, junctionsReusedLastGood{}, junctionsDeadEnded{};
    std::size_t unattachedEnds{};
    std::size_t excludedSegments{}, excludedJunctions{}, excludedEntrances{};
    std::size_t skippedNavigationArcs{};
    std::size_t laneEndViolations{};   // I1 on this revision's local graph
};
}
