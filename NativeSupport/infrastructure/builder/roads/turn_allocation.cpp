#include "builder/roads/turn_allocation.h"

#include "router/traffic/traffic_category_id.h"

#include <algorithm>
#include <map>
#include <set>
#include <utility>

// JUNCTION_ROUND.md C1.6. See the header.

namespace wo_infrastructure::builder::road_builder::turn_allocation {
namespace {

using Target = std::pair<Way, std::uint64_t>;

struct Ids final {
    CategoryId all{};
    CategoryId tram{};
    CategoryId pedestrian{};
    CategoryId pedestrians{};
    CategoryId trolley{};
};
[[nodiscard]] const Ids& IdsOf() noexcept {
    static const Ids ids{NamedCategory(L"ALL"), NamedCategory(L"TRAMS"), NamedCategory(L"PEDESTRIAN"),
        NamedCategory(L"PEDESTRIANS"), NamedCategory(L"TROLLEYBUSES")};
    return ids;
}

// Both lists are plain vectors; ALL is the unbounded shared-mode policy (HasAllTrafficCategories).
[[nodiscard]] bool HasAll(const std::vector<CategoryId>& categories) noexcept {
    return std::find(categories.begin(), categories.end(), IdsOf().all) != categories.end();
}
[[nodiscard]] bool Contains(const std::vector<CategoryId>& categories, const CategoryId category) noexcept {
    return HasAll(categories) || std::find(categories.begin(), categories.end(), category) != categories.end();
}

}  // namespace

CategoryId NamedCategory(const std::wstring_view name) noexcept { return traffic::MakeTrafficCategoryId(name); }

void Allocate(const std::span<const Port> ports, const std::span<Row> rows) {
    const Ids& ids = IdsOf();

    // Blocks: runs of consecutive lane indices that are arriving road-vehicle lanes. A non-vehicle lane, a departing
    // lane or an index gap (a divider) breaks a run (:479-488).
    std::vector<const Port*> ordered;
    ordered.reserve(ports.size());
    for (const Port& port : ports) ordered.push_back(&port);
    std::sort(ordered.begin(), ordered.end(), [](const Port* a, const Port* b) { return a->laneIndex < b->laneIndex; });
    std::vector<std::vector<const Port*>> blocks;
    bool connected = false;
    for (const Port* port : ordered) {
        if (!port->roadVehicles || !port->arriving) {
            connected = false;
            continue;
        }
        if (!connected || blocks.back().back()->laneIndex + 1 != port->laneIndex) blocks.emplace_back();
        blocks.back().push_back(port);
        connected = true;
    }

    for (const auto& block : blocks) {
        if (block.size() < 2) continue;
        std::map<std::uint32_t, const Port*> byLane;
        for (const Port* port : block) byLane.emplace(port->laneIndex, port);

        std::vector<Row*> blockRows;
        std::set<CategoryId> categories;
        for (Row& row : rows) {
            if (!row.roadVehicles || !row.targetDeparting || !row.supported || !row.allowed) continue;
            if (!byLane.contains(row.fromLane)) continue;
            // ALL is an unbounded shared-mode policy, not a concrete road category. Keep it intact (:501-503).
            if (HasAll(*row.allowed)) continue;
            blockRows.push_back(&row);
            for (const CategoryId category : *row.allowed)
                if (Contains(*row.supported, category) && category != ids.tram && category != ids.pedestrian &&
                    category != ids.pedestrians)
                    categories.insert(category);
        }

        for (const CategoryId category : categories) {
            std::map<Target, std::vector<Row*>> turns;
            std::set<std::uint32_t> through;
            std::set<std::uint32_t> usable;
            std::map<std::uint64_t, std::set<std::uint32_t>> throughTargets;
            const bool wired = category == ids.trolley &&
                std::any_of(blockRows.begin(), blockRows.end(),
                    [&](const Row* r) { return Contains(*r->allowed, category) && r->trolley; });
            if (wired)
                for (Row* r : blockRows)
                    if (!r->trolley) std::erase(*r->allowed, category);
            for (Row* r : blockRows) {
                if (!Contains(*r->allowed, category) || !Contains(*r->supported, category) || (wired && !r->trolley)) continue;
                usable.insert(r->fromLane);
                if (r->way == Way::Straight) {
                    through.insert(r->fromLane);
                    throughTargets[r->target].insert(r->fromLane);
                } else {
                    turns[Target{r->way, r->target}].push_back(r);
                }
            }
            if (turns.empty()) continue;
            std::set<Way> directions;
            for (const auto& [target, list] : turns) directions.insert(target.first);
            // A road with only a left (or right) exit can turn in parallel on all lanes. A T stem with both exits
            // divides its lanes (:560-562).
            if (through.empty() && directions.size() == 1) continue;

            std::vector<const Port*> physical;
            for (const Port* port : block)
                if (usable.contains(port->laneIndex)) physical.push_back(port);
            std::sort(physical.begin(), physical.end(), [](const Port* a, const Port* b) {
                return a->lateral != b->lateral ? a->lateral > b->lateral : a->laneIndex < b->laneIndex;
            });

            std::map<Target, std::set<std::uint32_t>> selected;
            for (auto& [target, list] : turns) {
                const bool left = target.first == Way::Left;
                std::sort(list.begin(), list.end(), [&](const Row* a, const Row* b) {
                    const float x = byLane.at(a->fromLane)->lateral;
                    const float y = byLane.at(b->fromLane)->lateral;
                    return x != y ? (left ? x > y : x < y) : a->fromLane < b->fromLane;
                });
                selected[target].insert(list.front()->fromLane);
                if (through.empty()) {
                    for (const Row* row : list) {
                        const auto pos = static_cast<std::size_t>(
                            std::find(physical.begin(), physical.end(), byLane.at(row->fromLane)) - physical.begin());
                        if (left ? pos < (physical.size() + 1) / 2 : pos >= physical.size() / 2)
                            selected[target].insert(row->fromLane);
                    }
                }
            }
            // An unmatched merge lane must still have an exit. Keep its nearest available turn in addition to the
            // ordinary outer lane (:583-595).
            if (!through.empty()) {
                for (std::size_t pos = 0; pos < physical.size(); ++pos) {
                    const std::uint32_t index = physical[pos]->laneIndex;
                    if (through.contains(index)) continue;
                    auto choice = turns.end();
                    for (auto it = turns.begin(); it != turns.end(); ++it) {
                        if (std::none_of(it->second.begin(), it->second.end(),
                                [&](const Row* r) { return r->fromLane == index; }))
                            continue;
                        if (choice == turns.end()) choice = it;
                        if ((pos * 2 < physical.size()) == (it->first.first == Way::Left)) {
                            choice = it;
                            break;
                        }
                    }
                    if (choice != turns.end()) selected[choice->first].insert(index);
                }
            }
            std::set<std::uint32_t> turnLanes;
            for (const auto& [target, lanes] : selected) turnLanes.insert(lanes.begin(), lanes.end());

            for (Row* r : blockRows) {
                if (!Contains(*r->allowed, category)) continue;
                bool keep = true;
                if (wired && !r->trolley) {
                    keep = false;
                } else if (r->way == Way::Straight) {
                    const auto& candidates = throughTargets[r->target];
                    const bool dedicated = std::any_of(candidates.begin(), candidates.end(),
                        [&](const std::uint32_t index) { return !turnLanes.contains(index); });
                    keep = r->exempt || !dedicated || !turnLanes.contains(r->fromLane);
                } else {
                    const auto choice = selected.find(Target{r->way, r->target});
                    keep = choice != selected.end() && choice->second.contains(r->fromLane);
                }
                if (!keep) std::erase(*r->allowed, category);
            }
        }
    }
}

}  // namespace wo_infrastructure::builder::road_builder::turn_allocation
