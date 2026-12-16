#include "scene_routes.h"
#include "scene_file.h"

#include <algorithm>
#include <cmath>
#include <functional>
#include <limits>
#include <map>
#include <queue>
#include <stdexcept>
#include <string_view>

namespace native_viewer {
namespace {

using Point = std::array<float, 3>;
using Heading = std::array<float, 2>;
constexpr double join_gap = .25;
constexpr float join_alignment = .95f;
constexpr double point_epsilon = .00001;
constexpr double infinity = std::numeric_limits<double>::infinity();
enum class Arm { East, West, North, South };

double distance(const Point& a, const Point& b) {
    return std::hypot(double(a[0]) - b[0], double(a[1]) - b[1], double(a[2]) - b[2]);
}

double route_length(std::span<const Point> points) {
    double length = 0;
    for (std::size_t i = 1; i < points.size(); ++i) length += distance(points[i - 1], points[i]);
    return length;
}

Point interpolate(const Point& a, const Point& b, float t) {
    return {std::lerp(a[0], b[0], t), std::lerp(a[1], b[1], t), std::lerp(a[2], b[2], t)};
}

Heading outward(Arm arm) {
    constexpr std::array<Heading, 4> directions{{{1, 0}, {-1, 0}, {0, 1}, {0, -1}}};
    return directions[static_cast<std::size_t>(arm)];
}

float projection(const Point& point, Heading axis) {
    return point[0] * axis[0] + point[2] * axis[1];
}

bool main_arm(Arm arm) { return arm == Arm::North || arm == Arm::South; }

std::optional<Arm> endpoint_arm(const Point& point, float outer) {
    const bool main = std::abs(point[2]) > std::abs(point[0]);
    const float station = main ? point[2] : point[0];
    if (std::abs(std::abs(station) - outer) > .3f) return std::nullopt;
    if (main) return station > 0 ? Arm::North : Arm::South;
    return station > 0 ? Arm::East : Arm::West;
}

struct Leg {
    const PreviewRoute& route;
    Arm arm;
    std::vector<Point> points; // In travel order, from outer edge to junction or vice versa.
};

std::optional<Leg> extract_leg(const PreviewRoute& route, bool inbound, float outer, float mouth, bool tee) {
    if (route.points.size() < 2) return std::nullopt;
    const auto at = [&](std::size_t n) -> const Point& {
        return route.points[inbound ? n : route.points.size() - 1 - n];
    };
    const auto arm = endpoint_arm(at(0), outer);
    if (!arm || (tee && *arm == Arm::East)) return std::nullopt;
    const auto axis = outward(*arm);
    std::vector<Point> points{at(0)};
    for (std::size_t i = 1; i < route.points.size(); ++i) {
        const auto& next = at(i);
        const float station = projection(next, axis);
        const float previous = projection(points.back(), axis);
        if (station > previous + .01f) break;
        if (station <= mouth && previous > mouth) {
            points.push_back(interpolate(points.back(), next, (previous - mouth) / (previous - station)));
            break;
        }
        if (distance(points.back(), next) > point_epsilon) points.push_back(next);
    }
    // A cut lane can end a little farther out than the nominal mouth. Do not
    // manufacture connections from an isolated fragment farther up an arm.
    if (points.size() < 2 || projection(points.back(), axis) > mouth + 2.5f) return std::nullopt;
    if (!inbound) std::ranges::reverse(points);
    return Leg{route, *arm, std::move(points)};
}

double stop_distance(const Leg& in, float stop_station) {
    const auto axis = outward(in.arm);
    double length = 0;
    for (std::size_t i = 1; i < in.points.size(); ++i) {
        const auto& a = in.points[i - 1];
        const auto& b = in.points[i];
        const float near = projection(a, axis), far = projection(b, axis);
        const double step = distance(a, b);
        if (near <= stop_station) return length;
        if (far < stop_station) return length + step * ((near - stop_station) / (near - far));
        length += step;
    }
    return length;
}

std::optional<PreviewRoute> join_legs(const Leg& in, const Leg& out, bool straight,
    const SceneSegment& segment, float stop_station) {
    PreviewRoute result;
    if (straight && &in.route == &out.route) {
        result = in.route;
    } else {
        result.id = in.route.id + (straight ? "__through__" : "__turn__") + out.route.id;
        result.railway = in.route.railway;
        result.points = in.points;
        if (!straight) {
            const auto back = outward(in.arm), forward = outward(out.arm);
            const Point a = in.points.back(), d = out.points.front();
            const float lead = projection(a, back) - projection(d, back);
            const float exit = projection(d, forward) - projection(a, forward);
            if (lead <= .05f || exit <= .05f) return std::nullopt;
            // Cubic control points lie on the approach and departure tangents.
            // Use the quarter-circle handle ratio for a smooth 90-degree turn.
            constexpr float handle = .55228475f;
            const Point b{a[0] - back[0] * lead * handle, a[1], a[2] - back[1] * lead * handle};
            const Point c{d[0] - forward[0] * exit * handle, d[1], d[2] - forward[1] * exit * handle};
            const double start = route_length(result.points);
            double end = start;
            const int samples = std::clamp(static_cast<int>(std::ceil((lead + exit) * 2.f)), 12, 96);
            for (int i = 1; i < samples; ++i) {
                const float t = static_cast<float>(i) / samples;
                const auto ab = interpolate(a, b, t), bc = interpolate(b, c, t), cd = interpolate(c, d, t);
                const auto point = interpolate(interpolate(ab, bc, t), interpolate(bc, cd, t), t);
                end += distance(result.points.back(), point);
                result.points.push_back(point);
            }
            end += distance(result.points.back(), d);
            const bool left = back[0] * forward[1] - back[1] * forward[0] < 0.f;
            result.turns.push_back({start, end, left});
        }
        const auto first = distance(result.points.back(), out.points.front()) <= point_epsilon ? 1 : 0;
        result.points.insert(result.points.end(), out.points.begin() + first, out.points.end());
    }
    const bool green = segment.green == (main_arm(in.arm) ? "main" : "side");
    if (segment.traffic_lights && !green) result.stops.push_back({segment.id, stop_distance(in, stop_station)});
    return result;
}

std::string_view segment_of(std::string_view route) {
    const auto colon = route.find(':');
    return colon == route.npos ? std::string_view{} : route.substr(0, colon);
}

std::vector<std::size_t> select_routes(std::span<const PreviewRoute> routes, const std::string& selector) {
    std::vector<std::size_t> selected;
    for (std::size_t i = 0; i < routes.size(); ++i) {
        if (routes[i].id == selector) return {i};
        if (segment_of(routes[i].id) == selector) selected.push_back(i);
    }
    if (selected.empty()) throw std::invalid_argument("No vehicle route named '" + selector + "'.");
    return selected;
}

Heading endpoint_heading(const PreviewRoute& route, bool at_start) {
    if (route.points.size() < 2) return {};
    const auto& endpoint = at_start ? route.points.front() : route.points.back();
    for (std::size_t i = 1; i < route.points.size(); ++i) {
        const auto& other = route.points[at_start ? i : route.points.size() - 1 - i];
        const float sign = at_start ? 1.f : -1.f;
        const float dx = sign * (other[0] - endpoint[0]), dz = sign * (other[2] - endpoint[2]);
        const auto length = std::hypot(dx, dz);
        if (length > point_epsilon) return {dx / length, dz / length};
    }
    return {};
}

struct RouteEnds {
    double length{};
    Heading in{}, out{};
};

using Cell = std::array<double, 2>;
Cell cell_at(const Point& point) {
    return {std::floor(point[0] / join_gap), std::floor(point[2] / join_gap)};
}

} // namespace

void prepare_scene_routes(RoadPreviewData& data, const SceneSegment& segment) {
    const bool tee = segment.kind == SceneSegmentKind::Tee;
    if (!tee && segment.kind != SceneSegmentKind::Cross) return;
    const float outer = data.length * .5f;
    const float mouth = std::min(data.width * .5f + .5f, outer - .5f);
    const float stop_station = std::min(data.width * .5f + 1.f, outer - .1f);
    std::vector<Leg> inbound, outbound;
    for (const auto& route : data.motion_routes) {
        if (auto leg = extract_leg(route, true, outer, mouth, tee)) inbound.push_back(std::move(*leg));
        if (auto leg = extract_leg(route, false, outer, mouth, tee)) outbound.push_back(std::move(*leg));
    }
    std::vector<PreviewRoute> movements;
    for (const bool straight : {true, false}) {
        for (const auto& in : inbound) for (const auto& out : outbound) {
            if (in.arm == out.arm || straight != (main_arm(in.arm) == main_arm(out.arm))) continue;
            if (straight) {
                const auto lane_coordinate = main_arm(in.arm) ? 0u : 2u;
                if (std::abs(in.points.back()[lane_coordinate] - out.points.front()[lane_coordinate]) > join_gap)
                    continue;
            }
            if (auto movement = join_legs(in, out, straight, segment, stop_station)) movements.push_back(std::move(*movement));
        }
    }
    data.motion_routes = std::move(movements);
}

PreviewRoute find_scene_route(std::span<const PreviewRoute> routes, const std::string& from, const std::string& to) {
    if (from.empty()) throw std::invalid_argument("A vehicle route needs a source selector.");
    const auto sources = select_routes(routes, from);
    if (to.empty()) return routes[sources.front()];
    const auto targets = select_routes(routes, to);
    std::vector<bool> goal(routes.size());
    for (const auto target : targets) goal[target] = true;

    std::map<Cell, std::vector<std::size_t>> starts;
    std::vector<RouteEnds> ends(routes.size());
    for (std::size_t i = 0; i < routes.size(); ++i) {
        const auto& route = routes[i];
        const double length = route_length(route.points);
        if (!std::isfinite(length) || length <= point_epsilon) continue;
        ends[i] = {length, endpoint_heading(route, true), endpoint_heading(route, false)};
        starts[cell_at(route.points.front())].push_back(i);
    }

    using QueueItem = std::pair<double, std::size_t>;
    std::priority_queue<QueueItem, std::vector<QueueItem>, std::greater<>> queue;
    std::vector<double> cost(routes.size(), infinity);
    std::vector<std::size_t> predecessor(routes.size(), routes.size());
    for (const auto source : sources) {
        if (ends[source].length <= point_epsilon) continue;
        cost[source] = ends[source].length;
        queue.emplace(cost[source], source);
    }
    std::size_t selected = routes.size();
    while (!queue.empty()) {
        const auto [length, from_index] = queue.top();
        queue.pop();
        if (length > cost[from_index]) continue;
        if (goal[from_index]) { selected = from_index; break; }
        const auto& current = routes[from_index];
        const auto& finish = current.points.back();
        const auto cell = cell_at(finish);
        const auto heading = ends[from_index].out;
        const auto section = segment_of(current.id);
        for (const int dx : {-1, 0, 1}) for (const int dz : {-1, 0, 1}) {
            const auto bucket = starts.find({cell[0] + dx, cell[1] + dz});
            if (bucket == starts.end()) continue;
            for (const auto next_index : bucket->second) {
                const auto& next = routes[next_index];
                if (next_index == from_index || (!section.empty() && section == segment_of(next.id)) ||
                    current.railway.value_or(false) != next.railway.value_or(false)) continue;
                const auto next_heading = ends[next_index].in;
                if (heading[0] * next_heading[0] + heading[1] * next_heading[1] < join_alignment) continue;
                const auto& begin = next.points.front();
                const double gap = distance(finish, begin);
                if (gap > join_gap || projection({begin[0] - finish[0], 0.f, begin[2] - finish[2]}, heading) < -.025f)
                    continue;
                const double candidate = length + gap + ends[next_index].length;
                if (candidate >= cost[next_index]) continue;
                cost[next_index] = candidate;
                predecessor[next_index] = from_index;
                queue.emplace(candidate, next_index);
            }
        }
    }
    if (selected == routes.size())
        throw std::invalid_argument("No directed vehicle route from '" + from + "' to '" + to + "'.");

    std::vector<std::size_t> chain;
    for (std::size_t at = selected; at != routes.size(); at = predecessor[at]) chain.push_back(at);
    std::ranges::reverse(chain);
    if (chain.size() == 1) return routes[chain.front()];

    PreviewRoute result;
    result.id = routes[chain.front()].id + "->" + routes[chain.back()].id;
    result.railway = routes[chain.front()].railway;
    double offset = 0;
    for (const auto index : chain) {
        const auto& route = routes[index];
        std::size_t first = 0;
        if (!result.points.empty()) {
            const double gap = distance(result.points.back(), route.points.front());
            if (gap == 0) first = 1;
            offset += gap;
        }
        result.points.insert(result.points.end(), route.points.begin() + first, route.points.end());
        for (const auto& stop : route.stops) result.stops.push_back({stop.id, offset + stop.distance});
        for (const auto& turn : route.turns) result.turns.push_back({offset + turn.start, offset + turn.end, turn.left});
        offset += ends[index].length;
    }
    std::ranges::stable_sort(result.stops, {}, &PreviewStop::distance);
    std::ranges::stable_sort(result.turns, {}, &PreviewTurn::start);
    return result;
}

} // namespace native_viewer
