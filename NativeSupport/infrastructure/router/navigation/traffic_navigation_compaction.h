#pragma once
#include "router/navigation/traffic_navigation.h"
#include <algorithm>

namespace wo_infrastructure::traffic {
struct NavigationShortcutIndex {
    struct Chain {
        std::vector<std::uint32_t> arcs;
        std::vector<double> distance; // prefix distances, arcs.size()+1
        std::uint32_t toNode{NoGraphIndex};
        double minimumArcMeters{};
        bool ordinaryOnly{};
    };
    struct Location {std::uint32_t chain{NoGraphIndex},position{};};
    std::vector<Chain> chains;
    // Sorted live slot IDs; lookup vectors below use compact local positions.
    // They never grow to the global sparse slot high-water.
    std::vector<std::uint32_t> arcIds,nodeIds;
    std::vector<Location> arcs;
    // A sample can belong to different capability/direction chains. Compressed
    // membership avoids one heap allocation per sample and preserves interior goals.
    std::vector<std::uint32_t> nodeOffsets;
    std::vector<Location> nodeLocations;
    std::size_t nodeExtent{},arcExtent{},liveNodes{},liveArcs{};
    Location AtArc(std::uint32_t arc) const noexcept;
    std::span<const Location> AtNode(std::uint32_t node) const noexcept {
        const auto found=std::lower_bound(nodeIds.begin(),nodeIds.end(),node);
        if(found==nodeIds.end()||*found!=node)return {};
        const auto local=static_cast<std::size_t>(found-nodeIds.begin());
        return std::span<const Location>(nodeLocations).subspan(nodeOffsets[local],
            nodeOffsets[local+1]-nodeOffsets[local]);
    }
    std::size_t bypassableSamples{};
};
struct NavigationShortcut {
    std::uint32_t toNode{NoGraphIndex};
    double distance{};
    std::uint32_t arcCount{1};
};
// Routing-only index: the Navigation's dense arcs/nodes/curve points and actor
// completion checkpoints remain unchanged. Each chain is stored once.
[[nodiscard]] bool BuildNavigationShortcuts(const Navigation&,NavigationShortcutIndex&) noexcept;
// Rebase once per local build. Context-only unmapped arcs and cross-section
// transitions are excluded; unchanged sections keep their previous index owner.
[[nodiscard]] std::unordered_map<WorldSegmentId,std::shared_ptr<const NavigationShortcutIndex>>
RebaseNavigationShortcuts(const Navigation& local,std::span<const std::uint32_t> globalNodes,
    std::span<const std::uint32_t> globalArcs);
[[nodiscard]] const NavigationShortcutIndex* NavigationShortcutsForArc(const Navigation&,std::uint32_t) noexcept;
[[nodiscard]] const NavigationShortcutIndex* NavigationShortcutsForNode(const Navigation&,std::uint32_t) noexcept;
[[nodiscard]] NavigationShortcut SelectNavigationShortcut(const Navigation&,
    std::uint32_t firstArc,std::uint32_t destination,double minimumArcMeters = 0,
    bool allowDirectionalShortcuts = true,bool allowBypass = true) noexcept;
// Route reconstruction walks shortcut arcs in reverse, before FindRoute's
// final reversal. The resulting RouteStep IDs refer to the original dense arcs.
void AppendShortcutReverse(const Navigation&,std::uint32_t firstArc,
    std::uint32_t reachedNode,std::vector<RouteStep>&,bool allowBypass = true);
}
